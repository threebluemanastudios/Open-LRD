using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.ModelFormats;
using OPEN_LRD.ModelFormats.Gguf;

// Converts a BF16 GGUF (Phi-4-mini-reasoning, phi3 architecture) to the A1.2 runtime format.
// Usage: ModelConverter <source.gguf> <output.a12>
// Quantization: per row, groups of QMat.GroupSize columns (32, chosen by C5/D22), scale = max|w| / 127, int8 rounded to nearest.
// Fused tensors are split: attn_qkv rows = Q | K | V; ffn_up rows = gate | up (HF Phi3 chunk order).

return Run(args);

static int Run(string[] args)
{
    if (args.Length != 2)
    {
        Console.Error.WriteLine("Usage: ModelConverter <source.gguf> <output.a12>");
        return 2;
    }
    string src = args[0], dst = args[1];
    try
    {
        ConvertModel(src, dst);
        return 0;
    }
    catch (ModelFormatException e)
    {
        Console.Error.WriteLine("error: " + e.Message);
        return 1;
    }
    catch (InvalidDataException e)
    {
        Console.Error.WriteLine("error: " + e.Message);
        return 1;
    }
}

static void ConvertModel(string src, string dst)
{
    GgufHeader h = GgufReader.Read(src, keepStringArrays: true);
    string arch = Str(h, "general.architecture");
    if (arch != "phi3") throw new InvalidDataException($"Architecture '{arch}' is not supported (only phi3).");

    string sha = Sha256Hex(src);
    int hidden = Int(h, "phi3.embedding_length");
    int layers = Int(h, "phi3.block_count");
    int heads = Int(h, "phi3.attention.head_count");
    int kvHeads = Int(h, "phi3.attention.head_count_kv");
    int ffn = Int(h, "phi3.feed_forward_length");
    int rotary = Int(h, "phi3.rope.dimension_count");
    int fileCtx = Int(h, "phi3.context_length");
    double attnFactor = Float(h, "phi3.rope.scaling.attn_factor");
    float eps = (float)Float(h, "phi3.attention.layer_norm_rms_epsilon");
    string[] tokens = StringArray(h, "tokenizer.ggml.tokens");
    string[] merges = StringArray(h, "tokenizer.ggml.merges");
    int vocab = tokens.Length;
    int maxSeq = Math.Min(fileCtx, 16384);   // D13: 16384 positions

    var cfg = new ModelConfig(hidden, layers, heads, kvHeads, hidden / heads, ffn, vocab, maxSeq, rotary);
    cfg.Validate();

    using var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
    var tensors = h.Tensors.ToDictionary(t => t.Name, StringComparer.Ordinal);
    TensorInfoRef T(string name) => new TensorInfoRef(fs, h.DataStart, tensors.TryGetValue(name, out GgufTensor? t)
        ? t : throw new InvalidDataException($"Missing tensor '{name}'."));

    // LongRoPE long factors (F32, one per rotated pair).
    float[] longFactors = T("rope_factors_long.weight").ReadF32(cfg.EffectiveRotaryDims / 2);
    var rope = new RopeSpec(longFactors, attnFactor);

    var wq = new QMat[layers]; var wk = new QMat[layers]; var wv = new QMat[layers]; var wo = new QMat[layers];
    var w1 = new QMat[layers]; var w3 = new QMat[layers]; var w2 = new QMat[layers];
    var n1 = new float[layers][]; var n2 = new float[layers][];
    int qkvRows = cfg.Hidden + 2 * cfg.KvDim;
    for (int l = 0; l < layers; l++)
    {
        TensorInfoRef qkv = T($"blk.{l}.attn_qkv.weight");
        CheckDims(qkv.Tensor, cfg.Hidden, qkvRows, $"blk.{l}.attn_qkv.weight");
        wq[l] = Quantize(qkv, 0, cfg.Hidden, cfg.Hidden);
        wk[l] = Quantize(qkv, cfg.Hidden, cfg.KvDim, cfg.Hidden);
        wv[l] = Quantize(qkv, cfg.Hidden + cfg.KvDim, cfg.KvDim, cfg.Hidden);

        TensorInfoRef o = T($"blk.{l}.attn_output.weight");
        CheckDims(o.Tensor, cfg.Hidden, cfg.Hidden, $"blk.{l}.attn_output.weight");
        wo[l] = Quantize(o, 0, cfg.Hidden, cfg.Hidden);

        TensorInfoRef up = T($"blk.{l}.ffn_up.weight");
        CheckDims(up.Tensor, cfg.Hidden, 2 * cfg.Ffn, $"blk.{l}.ffn_up.weight");
        w1[l] = Quantize(up, 0, cfg.Ffn, cfg.Hidden);
        w3[l] = Quantize(up, cfg.Ffn, cfg.Ffn, cfg.Hidden);

        TensorInfoRef down = T($"blk.{l}.ffn_down.weight");
        CheckDims(down.Tensor, cfg.Ffn, cfg.Hidden, $"blk.{l}.ffn_down.weight");
        w2[l] = Quantize(down, 0, cfg.Hidden, cfg.Ffn);

        n1[l] = T($"blk.{l}.attn_norm.weight").ReadF32(cfg.Hidden);
        n2[l] = T($"blk.{l}.ffn_norm.weight").ReadF32(cfg.Hidden);
        Console.WriteLine($"layer {l + 1}/{layers} converted");
    }
    TensorInfoRef emb = T("token_embd.weight");
    CheckDims(emb.Tensor, cfg.Hidden, cfg.Vocab, "token_embd.weight");
    QMat embedding = Quantize(emb, 0, cfg.Vocab, cfg.Hidden);
    float[] normF = T("output_norm.weight").ReadF32(cfg.Hidden);

    var weights = new DecoderWeights(cfg, wq, wk, wv, wo, w1, w3, w2, embedding, n1, n2, normF)
    {
        Rope = rope,
        RmsEpsilon = eps,
    };

    int bos = Int(h, "tokenizer.ggml.bos_token_id"), eos = Int(h, "tokenizer.ggml.eos_token_id");
    int pad = Int(h, "tokenizer.ggml.padding_token_id"), unk = Int(h, "tokenizer.ggml.unknown_token_id");
    var mergePairs = merges.Select(SplitMerge).ToList();
    var vocabData = new VocabData(tokens, mergePairs, bos, eos, pad, unk);

    string attribution = $"{Str(h, "general.base_model.0.name")} by {Str(h, "general.base_model.0.organization")} " +
        $"({Str(h, "general.license")} license, see {Str(h, "general.license.link")}); " +
        $"BF16 GGUF from {Str(h, "general.quantized_by")}, {Str(h, "general.base_model.0.repo_url")}.";
    var source = new WeightSource(Path.GetFileName(src), sha, Str(h, "general.license").ToUpperInvariant(), attribution);

    Console.WriteLine($"writing {dst}");
    WeightFile.Write(dst, weights, vocabData, source);
    Console.WriteLine("reading back to verify");
    VerifyRoundTrip(dst, src, fs, h, weights);
    Console.WriteLine($"done: {new FileInfo(dst).Length:N0} bytes, source sha256 {sha}");
}

// Reads a few rows from the source and compares them with the converted weights. Quantization error per element
// must be at most half a step (scale / 2) plus float rounding.
static void VerifyRoundTrip(string dst, string src, FileStream fs, GgufHeader h, DecoderWeights expected)
{
    WeightModel model = WeightFile.Read(dst);
    if (model.Weights.Config.Layers != expected.Config.Layers) throw new InvalidDataException("layer count changed on read");
    var t = h.Tensors.First(x => x.Name == "blk.0.attn_output.weight");
    var src0 = new TensorInfoRef(fs, h.DataStart, t);
    int cols = (int)t.Dims[0];
    float[] row = new float[cols];
    double worst = 0;
    for (int r = 0; r < 4; r++)
    {
        int rowIndex = r * 701 % (int)t.Dims[1];
        src0.ReadBf16Row(rowIndex, cols, row);
        QMat back = model.Weights.Wo[0];
        for (int g = 0; g < cols / QMat.GroupSize; g++)
        {
            float scale = back.RowScales(rowIndex)[g];
            for (int c = g * QMat.GroupSize; c < (g + 1) * QMat.GroupSize; c++)
            {
                double dq = back.Row(rowIndex)[c] * (double)scale;
                double err = Math.Abs(dq - row[c]);
                if (scale > 0) worst = Math.Max(worst, err / scale);
            }
        }
    }
    Console.WriteLine($"verify: worst quantization error {worst:F3} of one step (must be at most 0.5 plus rounding)");
    if (worst > 0.5001) throw new InvalidDataException("round-trip quantization error exceeds half a step.");
    Console.WriteLine($"verify: {model.Weights.Config.Vocab} tokens, {model.Vocab.Merges.Count} merges, source sha {model.Source.Sha256}");
}

static (string, string) SplitMerge(string m)
{
    int sp = m.IndexOf(' ');
    if (sp <= 0 || sp != m.LastIndexOf(' ') || sp == m.Length - 1) throw new InvalidDataException($"Merge '{m}' is not two tokens.");
    return (m.Substring(0, sp), m.Substring(sp + 1));
}

static void CheckDims(GgufTensor t, int cols, int rows, string name)
{
    if (t.Dims.Length != 2 || (int)t.Dims[0] != cols || (int)t.Dims[1] != rows)
        throw new InvalidDataException($"'{name}' has dims [{string.Join(", ", t.Dims)}], expected [{cols}, {rows}] (GGUF order).");
    if (t.GgmlType != 30) throw new InvalidDataException($"'{name}' is type {t.GgmlType}; BF16 (30) is required.");
}

// Quantizes rows [rowStart, rowStart + rows) of a BF16 matrix (GGUF: dims [cols, rowCount], rows contiguous).
static QMat Quantize(TensorInfoRef tensor, int rowStart, int rows, int cols)
{
    int groups = cols / QMat.GroupSize;
    var w = new sbyte[(long)rows * cols];
    var s = new float[(long)rows * groups];
    float[] buf = new float[cols];
    for (int r = 0; r < rows; r++)
    {
        tensor.ReadBf16Row(rowStart + r, cols, buf);
        for (int g = 0; g < groups; g++)
        {
            float max = 0;
            for (int c = g * QMat.GroupSize; c < (g + 1) * QMat.GroupSize; c++) max = Math.Max(max, Math.Abs(buf[c]));
            float scale = max / 127f;
            s[(long)r * groups + g] = scale;
            for (int c = g * QMat.GroupSize; c < (g + 1) * QMat.GroupSize; c++)
            {
                int q = scale > 0 ? (int)Math.Round(buf[c] / scale, MidpointRounding.ToEven) : 0;
                w[(long)r * cols + c] = (sbyte)Math.Clamp(q, -127, 127);
            }
        }
    }
    return new QMat(rows, cols, w, s);
}

static string Sha256Hex(string path)
{
    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
    return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
}

static GgufValue Need(GgufHeader h, string key) =>
    h.Metadata.TryGetValue(key, out GgufValue? v) ? v : throw new InvalidDataException($"Missing metadata '{key}'.");

static string Str(GgufHeader h, string key) => Need(h, key).Scalar as string ?? throw new InvalidDataException($"'{key}' is not a string.");

static int Int(GgufHeader h, string key)
{
    if (!GgufReader.TryUnsigned(Need(h, key).Scalar, out ulong u) || u > int.MaxValue) throw new InvalidDataException($"'{key}' is not an unsigned integer.");
    return (int)u;
}

static double Float(GgufHeader h, string key) => Need(h, key).Scalar switch
{
    float f => f,
    double d => d,
    _ => throw new InvalidDataException($"'{key}' is not a float."),
};

static string[] StringArray(GgufHeader h, string key)
{
    GgufValue v = Need(h, key);
    if (v.Elements is null) throw new InvalidDataException($"'{key}' was not kept in full.");
    return v.Elements.Select(e => e as string ?? throw new InvalidDataException($"'{key}' has a non-string entry.")).ToArray();
}

