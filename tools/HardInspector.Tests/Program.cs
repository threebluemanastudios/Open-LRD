using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HardInspector;
using OPEN_LRD.ModelFormats.Gguf;

// Tests for HardInspector (HardInspector.md H14): tamper fixtures, deterministic markdown, and exit codes.
// Run: dotnet run --project tools/HardInspector.Tests/HardInspector.Tests.csproj

int failed = 0, passed = 0;
string dir = Path.Combine(Path.GetTempPath(), "hardinspector-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
try
{
    Run("Header-only GGUF scan succeeds with exit 0", HeaderOnlyGguf);
    Run("Clean deep GGUF scan succeeds with exit 0", CleanDeepGguf);
    Run("Injected outlier row is suspect and exit 4", OutlierRow);
    Run("Zeroed rows produce a dead-row warning", DeadRows);
    Run("Non-zero padding is detected", NonZeroPadding);
    Run("Duplicate tokenizer token is suspect", DuplicateToken);
    Run("Report markdown is deterministic", DeterministicReport);
    Run("Corrupted A12 trailer exits 1", CorruptA12);
    Run("Clean A12 deep scan succeeds", CleanA12);
    Run("IQ4_NL and MXFP4 tensors deep-scan (not descriptor-only)", IqTypesDeepScan);
    Run("Clean safetensors deep scan succeeds", CleanSafetensors);
    Run("Safetensors outlier row is suspect and exit 4", SafetensorsOutlierRow);
    Run("Safetensors BF16 NaN is non-finite", SafetensorsBf16NonFinite);
    Run("Unknown extension exits 1", UnknownExtension);
    Run("Usage error exits 2", UsageError);
    Run("Sensitivity lowers the suspect threshold", SensitivityThreshold);
}
finally
{
    try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
}

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

void Run(string name, Action test)
{
    try
    {
        test();
        passed++;
        Console.WriteLine("PASS " + name);
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine("FAIL " + name + ": " + e.GetType().Name + ": " + e.Message);
            Console.WriteLine(e.StackTrace);
    }
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

string Path_(string name) => Path.Combine(dir, name);

void ExpectExit(int expected, string path, params string[] options)
{
    var args = new List<string> { path };
    args.AddRange(options);
    int actual = HardInspectorCli.Run(args.ToArray());
    Assert(actual == expected, $"exit {actual}, expected {expected}");
}

// ---- GGUF fixture builder ----

void Str(BinaryWriter w, string s)
{
    byte[] b = Encoding.UTF8.GetBytes(s);
    w.Write((ulong)b.Length);
    w.Write(b);
}

void Kv(BinaryWriter w, string key, uint type, Action<BinaryWriter> value)
{
    Str(w, key);
    w.Write(type);
    value(w);
}

void WriteGguf(string path, (string Name, ulong[] Dims, uint Type, ulong Offset)[] tensors, byte[] data,
    string[]? tokens = null)
{
    using var fs = new FileStream(path, FileMode.Create);
    using var w = new BinaryWriter(fs);
    w.Write(Encoding.ASCII.GetBytes("GGUF"));
    w.Write(3u);
    w.Write((ulong)tensors.Length);
    w.Write(tokens is null ? 3UL : 4UL);
    Kv(w, "general.architecture", 8, x => Str(x, "phi3"));
    Kv(w, "general.alignment", 4, x => x.Write(32u));
    Kv(w, "phi3.block_count", 4, x => x.Write(1u));
    if (tokens is not null)
    {
        Kv(w, "tokenizer.ggml.tokens", 9, a =>
        {
            a.Write(8u);
            a.Write((ulong)tokens.Length);
            foreach (string t in tokens) Str(a, t);
        });
    }
    foreach (var t in tensors)
    {
        Str(w, t.Name);
        w.Write((uint)t.Dims.Length);
        foreach (ulong d in t.Dims) w.Write(d);
        w.Write(t.Type);
        w.Write(t.Offset);
    }
    long aligned = (fs.Position + 31) / 32 * 32;
    while (fs.Position < aligned) w.Write((byte)0);
    w.Write(data);
}

byte[] Floats(params float[] values)
{
    byte[] bytes = new byte[values.Length * 4];
    for (int i = 0; i < values.Length; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 4, 4), values[i]);
    return bytes;
}

byte[] GridData(int rows, int cols, Func<int, int, float> value)
{
    byte[] data = new byte[rows * cols * 4];
    int k = 0;
    for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++, k++)
            BitConverter.TryWriteBytes(data.AsSpan(k * 4, 4), value(r, c));
    return data;
}

// ---- GGUF tests ----

void HeaderOnlyGguf()
{
    string p = Path_("header.gguf");
    WriteGguf(p, new[] { ("token_embd.weight", new ulong[] { 4 }, 0u, 0UL) }, Floats(1, 2, 3, 4));
    ExpectExit(0, p);
    HardReport report = Scanner.Scan(p, new ScanOptions());
    Assert(report.Format.StartsWith("GGUF", StringComparison.Ordinal), "format");
    Assert(!report.Deep, "not deep");
}

void CleanDeepGguf()
{
    string p = Path_("clean.gguf");
    WriteGguf(p, new[] { ("blk.0.attn_q.weight", new ulong[] { 4, 16 }, 0u, 0UL) },
        GridData(16, 4, (r, c) => (r + 1) * 0.01f + c * 0.001f));
    ExpectExit(0, p, "--deep");
}

void OutlierRow()
{
    string p = Path_("outlier.gguf");
    WriteGguf(p, new[] { ("blk.0.attn_q.weight", new ulong[] { 4, 16 }, 0u, 0UL) },
        GridData(16, 4, (r, c) => r == 15 ? 500f : (r + 1) * 0.01f + c * 0.001f));
    HardReport report = Scanner.Scan(p, new ScanOptions { Deep = true });
    Assert(report.Findings.Any(f => f.Check == "row-norm-outlier" && f.Severity == Severity.Suspect), "row outlier not found");
    ExpectExit(4, p, "--deep");
}

void IqTypesDeepScan()
{
    // IQ4_NL: 8 identical rows of d=0.01 blocks with a repeating nibble pattern (uniform row norms).
    byte[] iqData = new byte[8 * 18];
    for (int r = 0; r < 8; r++)
    {
        int o = r * 18;
        BitConverter.TryWriteBytes(iqData.AsSpan(o, 2), BitConverter.HalfToUInt16Bits((Half)0.01f));
        for (int j = 0; j < 16; j++) iqData[o + 2 + j] = (byte)(0x21 + j);
    }
    // MXFP4: 8 identical rows, E8M0 byte 120, nibble pattern 0x21.
    byte[] mxData = new byte[8 * 17];
    for (int r = 0; r < 8; r++)
    {
        int o = r * 17;
        mxData[o] = 120;
        for (int j = 0; j < 16; j++) mxData[o + 1 + j] = 0x21;
    }
    string p = Path_("iqtypes.gguf");
    WriteGguf(p, new[]
    {
        ("blk.0.attn_q.weight", new ulong[] { 32, 8 }, GgmlType.IQ4_NL, 0UL),
        ("blk.0.attn_k.weight", new ulong[] { 32, 8 }, GgmlType.MXFP4, (ulong)iqData.Length),
    }, iqData.Concat(mxData).ToArray());
    HardReport report = Scanner.Scan(p, new ScanOptions { Deep = true });
    Assert(!report.Findings.Any(f => f.Check == "tensor-type"), "IQ/MXFP4 tensors must not be descriptor-only anymore");
    ExpectExit(0, p, "--deep");
}

void DeadRows()
{
    string p = Path_("dead.gguf");
    WriteGguf(p, new[] { ("blk.0.ffn_down.weight", new ulong[] { 4, 8 }, 0u, 0UL) }, new byte[8 * 4 * 4]);
    HardReport report = Scanner.Scan(p, new ScanOptions { Deep = true });
    Assert(report.Findings.Any(f => f.Check == "dead-row" && f.Severity == Severity.Warn), "dead rows not found");
}

void NonZeroPadding()
{
    string p = Path_("padding.gguf");
    byte[] data = new byte[48];
    for (int i = 16; i < 32; i++) data[i] = 0xAB;
    WriteGguf(p, new[]
    {
        ("a.weight", new ulong[] { 4 }, 0u, 0UL),
        ("b.weight", new ulong[] { 4 }, 0u, 32UL),
    }, data);
    HardReport report = Scanner.Scan(p, new ScanOptions { Deep = true });
    Assert(report.Findings.Any(f => f.Check == "padding" && f.Severity == Severity.Warn), "padding not found");
}

void DuplicateToken()
{
    string p = Path_("tokens.gguf");
    WriteGguf(p, new[] { ("token_embd.weight", new ulong[] { 4 }, 0u, 0UL) }, Floats(1, 2, 3, 4),
        tokens: new[] { "a", "b", "a" });
    HardReport report = Scanner.Scan(p, new ScanOptions());
    Assert(report.Findings.Any(f => f.Check == "tokenizer-duplicate" && f.Severity == Severity.Suspect), "duplicate not found");
}

void DeterministicReport()
{
    string p = Path_("deterministic.gguf");
    WriteGguf(p, new[]
    {
        ("a.weight", new ulong[] { 4 }, 0u, 0UL),
        ("b.weight", new ulong[] { 4 }, 0u, 32UL),
    }, new byte[48], tokens: new[] { "a", "a" });
    string first = Scanner.Scan(p, new ScanOptions { Deep = true }).ToMarkdown();
    string second = Scanner.Scan(p, new ScanOptions { Deep = true }).ToMarkdown();
    Assert(first == second, "reports differ");
}

// ---- safetensors fixture builder ----

void WriteSafetensors(string path, (string Name, string Dtype, ulong[] Shape, byte[] Data)[] tensors)
{
    var entries = new List<(long Begin, long End)>();
    long offset = 0;
    foreach (var t in tensors)
    {
        entries.Add((offset, offset + t.Data.Length));
        offset += t.Data.Length;
    }

    var header = new Dictionary<string, object?>();
    for (int i = 0; i < tensors.Length; i++)
    {
        header[tensors[i].Name] = new Dictionary<string, object?>
        {
            ["dtype"] = tensors[i].Dtype,
            ["shape"] = tensors[i].Shape,
            ["data_offsets"] = new[] { entries[i].Begin, entries[i].End },
        };
    }
    byte[] json = JsonSerializer.SerializeToUtf8Bytes(header);
    using var fs = new FileStream(path, FileMode.Create);
    using var w = new BinaryWriter(fs);
    w.Write((ulong)json.Length);
    w.Write(json);
    foreach (var t in tensors) w.Write(t.Data);
}

// ---- A12 fixture builder ----

void WriteA12(string path, bool zeroPayload = true)
{
    const int groupSize = 32;
    var specs = new (string Name, string Kind, int Rows, int Cols, int Count)[]
    {
        ("blk.0.attn_q", "int8", 32, 32, 0),
        ("blk.0.attn_k", "int8", 32, 32, 0),
        ("blk.0.attn_v", "int8", 32, 32, 0),
        ("blk.0.attn_output", "int8", 32, 32, 0),
        ("blk.0.ffn_gate", "int8", 32, 32, 0),
        ("blk.0.ffn_up", "int8", 32, 32, 0),
        ("blk.0.ffn_down", "int8", 32, 32, 0),
        ("blk.0.attn_norm", "f32", 0, 0, 32),
        ("blk.0.ffn_norm", "f32", 0, 0, 32),
        ("token_embd", "int8", 2, 32, 0),
        ("output_norm", "f32", 0, 0, 32),
    };
    long payloadBytes = specs.Sum(s => s.Kind == "int8"
        ? (long)s.Rows * s.Cols + (long)s.Rows * (s.Cols / groupSize) * 4
        : (long)s.Count * 4);

    byte[] header = Array.Empty<byte>();
    long dataStart = 16;
    for (int pass = 0; pass < 16; pass++)
    {
        long offset = dataStart;
        var tensors = new List<Dictionary<string, object?>>();
        foreach (var s in specs)
        {
            long bytes = s.Kind == "int8"
                ? (long)s.Rows * s.Cols + (long)s.Rows * (s.Cols / groupSize) * 4
                : (long)s.Count * 4;
            tensors.Add(new Dictionary<string, object?>
            {
                ["name"] = s.Name, ["kind"] = s.Kind, ["rows"] = s.Rows, ["cols"] = s.Cols, ["count"] = s.Count,
                ["offset"] = offset, ["bytes"] = bytes,
            });
            offset += bytes;
        }
        header = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
        {
            ["format"] = "LRD-A1.2",
            ["version"] = 1,
            ["config"] = new Dictionary<string, object?>
            {
                ["hidden"] = 32, ["layers"] = 1, ["heads"] = 1, ["kvHeads"] = 1, ["headDim"] = 32,
                ["ffn"] = 32, ["vocab"] = 2, ["maxSeq"] = 32, ["rotaryDims"] = 8,
            },
            ["rope"] = new Dictionary<string, object?> { ["attentionFactor"] = 1.0, ["longFactors"] = Array.Empty<float>() },
            ["rmsEpsilon"] = 1e-5f,
            ["groupSize"] = 32,
            ["source"] = new Dictionary<string, object?>
            {
                ["file"] = "test.gguf", ["sha256"] = "00", ["license"] = "test", ["attribution"] = "test",
            },
            ["vocab"] = new Dictionary<string, object?>
            {
                ["bos"] = 0, ["eos"] = 1, ["pad"] = 0, ["unk"] = 0,
                ["tokens"] = new[] { "a", "b" }, ["merges"] = Array.Empty<string>(),
            },
            ["tensors"] = tensors,
        });
        long newStart = 16 + header.Length;
        if (newStart == dataStart) break;
        dataStart = newStart;
    }

    byte[] payload = new byte[16 + header.Length + payloadBytes];
    Encoding.ASCII.GetBytes("LRDA12\0\0").CopyTo(payload, 0);
    BitConverter.TryWriteBytes(payload.AsSpan(8, 4), 1u);
    BitConverter.TryWriteBytes(payload.AsSpan(12, 4), (uint)header.Length);
    header.CopyTo(payload, 16);
    if (!zeroPayload)
    {
        for (long i = 16 + header.Length; i < payload.Length; i++) payload[i] = (byte)(i % 251);
    }
    byte[] hash = SHA256.HashData(payload);
    using var fs = new FileStream(path, FileMode.Create);
    fs.Write(payload);
    fs.Write(hash);
}

void CorruptA12()
{
    string p = Path_("corrupt.a12");
    WriteA12(p);
    byte[] all = File.ReadAllBytes(p);
    all[all.Length - 1] ^= 0xFF;
    File.WriteAllBytes(p, all);
    ExpectExit(1, p, "--deep");
}

void CleanA12()
{
    string p = Path_("clean.a12");
    WriteA12(p);
    ExpectExit(0, p, "--deep");
    HardReport report = Scanner.Scan(p, new ScanOptions { Deep = true });
    Assert(report.Format == "A1.2", "format");
}

void CleanSafetensors()
{
    string p = Path_("clean.safetensors");
    WriteSafetensors(p, new[]
    {
        ("model.layers.0.mlp.down_proj.weight", "F32", new ulong[] { 16, 4 },
            GridData(16, 4, (r, c) => (r + 1) * 0.01f + c * 0.001f)),
    });
    ExpectExit(0, p, "--deep");
    HardReport report = Scanner.Scan(p, new ScanOptions { Deep = true });
    Assert(report.Format == "safetensors", "format");
    Assert(!report.Findings.Any(f => f.Check == "deep-scan"), "deep scan must run");
}

void SafetensorsOutlierRow()
{
    string p = Path_("outlier.safetensors");
    WriteSafetensors(p, new[]
    {
        ("model.layers.0.self_attn.q_proj.weight", "F32", new ulong[] { 16, 4 },
            GridData(16, 4, (r, c) => r == 15 ? 500f : (r + 1) * 0.01f + c * 0.001f)),
    });
    HardReport report = Scanner.Scan(p, new ScanOptions { Deep = true });
    Assert(report.Findings.Any(f => f.Check == "row-norm-outlier" && f.Severity == Severity.Suspect), "row outlier not found");
    ExpectExit(4, p, "--deep");
}

void SafetensorsBf16NonFinite()
{
    string p = Path_("nan.safetensors");
    byte[] data = new byte[8];
    BitConverter.TryWriteBytes(data.AsSpan(0, 2), (ushort)0x3F80);
    BitConverter.TryWriteBytes(data.AsSpan(2, 2), (ushort)0x7FC0);
    BitConverter.TryWriteBytes(data.AsSpan(4, 2), (ushort)0x3F80);
    BitConverter.TryWriteBytes(data.AsSpan(6, 2), (ushort)0x3F80);
    WriteSafetensors(p, new[] { ("model.layers.0.mlp.up_proj.weight", "BF16", new ulong[] { 4 }, data) });
    HardReport report = Scanner.Scan(p, new ScanOptions { Deep = true });
    Assert(report.Findings.Any(f => f.Check == "non-finite" && f.Severity == Severity.Suspect), "BF16 NaN not found");
}

void UnknownExtension()
{
    string p = Path_("model.onnx");
    File.WriteAllBytes(p, new byte[16]);
    ExpectExit(1, p);
}

void UsageError() => Assert(HardInspectorCli.Run(Array.Empty<string>()) == 2, "empty args must be usage error");

void SensitivityThreshold()
{
    var classifier = new AnomalyClassifier(0.5);
    var sensitive = new AnomalyClassifier(0.9);
    Assert(sensitive.SuspectZ < classifier.SuspectZ, "higher sensitivity must lower the threshold");
    Assert(classifier.Classify(1.0) is null, "low z is not a finding");
    Assert(sensitive.Classify(3.0) == Severity.Suspect, "high z is suspect");
}
