using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>Monotonic 0-100% progress reported while loading a full .a12 model.</summary>
    /// <param name="Percent">Completed percentage, clamped to the range 0-100.</param>
    /// <param name="Stage">Current load stage label.</param>
    internal readonly record struct A12ModelLoadProgress(int Percent, string Stage);

    /// <summary>Provenance recorded in a weight file.</summary>
    public sealed class WeightSource
    {
        /// <summary>Creates provenance.</summary>
        public WeightSource(string file, string sha256, string license, string attribution)
        {
            File = file ?? throw new ArgumentNullException(nameof(file));
            Sha256 = sha256 ?? throw new ArgumentNullException(nameof(sha256));
            License = license ?? throw new ArgumentNullException(nameof(license));
            Attribution = attribution ?? throw new ArgumentNullException(nameof(attribution));
        }

        /// <summary>Source file name.</summary>
        public string File { get; }

        /// <summary>SHA-256 of the source file, lowercase hex.</summary>
        public string Sha256 { get; }

        /// <summary>Source license (for example MIT).</summary>
        public string License { get; }

        /// <summary>Attribution and notice text.</summary>
        public string Attribution { get; }
    }

    /// <summary>A loaded weight file: runtime weights, tokenizer data, and provenance.</summary>
    public sealed class WeightModel
    {
        /// <summary>Creates a loaded model.</summary>
        public WeightModel(DecoderWeights weights, VocabData vocab, WeightSource source, string fileSha256)
        {
            Weights = weights;
            Vocab = vocab;
            Source = source;
            FileSha256 = fileSha256;
        }

        /// <summary>Runtime weights (group int8 with fp32 scales; group size QMat.GroupSize).</summary>
        public DecoderWeights Weights { get; }

        /// <summary>Tokenizer data stored with the weights.</summary>
        public VocabData Vocab { get; }

        /// <summary>Provenance of the converted weights.</summary>
        public WeightSource Source { get; }

        /// <summary>SHA-256 of this weight file (the base checksum that adapters bind to, plan C11).</summary>
        public string FileSha256 { get; }
    }

    /// <summary>
    /// Describes one tensor in a weight file's table without loading its payload. Produced by
    /// <see cref="WeightFile.ReadHeaderAndVocab"/> so callers can inspect shapes and offsets with the 4.33 GB
    /// tensor payload still on disk.
    /// </summary>
    public sealed class TensorSummary
    {
        /// <summary>Creates a tensor summary.</summary>
        /// <param name="name">Tensor name from the file table (for example <c>blk.0.attn_q</c>).</param>
        /// <param name="kind">Storage kind: <c>int8</c> (group-quantized) or <c>f32</c>.</param>
        /// <param name="rows">Row count (0 when <paramref name="kind"/> is <c>f32</c>).</param>
        /// <param name="cols">Column count (0 when <paramref name="kind"/> is <c>f32</c>).</param>
        /// <param name="count">Scalar count (used by <c>f32</c> tensors; 0 for <c>int8</c>).</param>
        /// <param name="offset">Byte offset of the payload in the file.</param>
        /// <param name="bytes">Encoded payload size in bytes.</param>
        public TensorSummary(string name, string kind, int rows, int cols, int count, long offset, long bytes)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Kind = kind ?? throw new ArgumentNullException(nameof(kind));
            Rows = rows;
            Cols = cols;
            Count = count;
            Offset = offset;
            Bytes = bytes;
        }

        /// <summary>Tensor name from the file table.</summary>
        public string Name { get; }

        /// <summary>Storage kind: <c>int8</c> (group-quantized) or <c>f32</c>.</summary>
        public string Kind { get; }

        /// <summary>Row count for an <c>int8</c> tensor; 0 for <c>f32</c>.</summary>
        public int Rows { get; }

        /// <summary>Column count for an <c>int8</c> tensor; 0 for <c>f32</c>.</summary>
        public int Cols { get; }

        /// <summary>Scalar count for an <c>f32</c> tensor; 0 for <c>int8</c>.</summary>
        public int Count { get; }

        /// <summary>Byte offset of the payload in the file.</summary>
        public long Offset { get; }

        /// <summary>Encoded payload size in bytes.</summary>
        public long Bytes { get; }
    }

    /// <summary>
    /// The A1.2 versioned weight format (plan C3). Layout, all little-endian:
    /// <code>
    /// magic      8 bytes  "LRDA12\0\0"
    /// version    u32      1
    /// headerLen  u32      length of the JSON header (at most 64 MiB)
    /// header     JSON     config, RoPE spec, norm epsilon, group size, provenance, tokenizer, tensor table
    /// data       tensors  at the offsets in the table. int8 tensor: rows*cols bytes then rows*groups fp32 scales.
    ///                     f32 tensor: count fp32 values.
    /// trailer    32 bytes SHA-256 of every byte before it
    /// </code>
    /// The checksum is verified before any field is parsed. The reader accepts only the exact tensor table that the
    /// header's shape implies, so a file cannot name extra or differently shaped tensors.
    /// </summary>
    public static class WeightFile
    {
        /// <summary>File magic.</summary>
        public static readonly byte[] Magic = Encoding.ASCII.GetBytes("LRDA12\0\0");

        /// <summary>Format version written and accepted.</summary>
        public const uint Version = 1;

        /// <summary>Largest header accepted, in bytes.</summary>
        public const int MaximumHeaderBytes = 64 * 1024 * 1024;

        /// <summary>Quantization group size (D22).</summary>
        public const int GroupSize = QMat.GroupSize;

        private const int TrailerBytes = 32;

        /// <summary>Writes a weight file.</summary>
        /// <param name="path">Destination. Written to a temporary file and moved into place.</param>
        /// <param name="weights">Runtime weights to store.</param>
        /// <param name="vocab">Tokenizer data.</param>
        /// <param name="source">Provenance.</param>
        public static void Write(string path, DecoderWeights weights, VocabData vocab, WeightSource source)
        {
            ArgumentNullException.ThrowIfNull(weights);
            ArgumentNullException.ThrowIfNull(vocab);
            ArgumentNullException.ThrowIfNull(source);
            if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("The weight file is little-endian.");
            ModelConfig cfg = weights.Config;
            if (vocab.Tokens.Count != cfg.Vocab) throw new ArgumentException("Vocabulary size must match the model.", nameof(vocab));

            List<TensorPlan> plan = PlanTensors(cfg);
            BindSources(plan, weights);
            var header = new HeaderDto
            {
                Format = "LRD-A1.2",
                Version = (int)Version,
                Config = new ConfigDto
                {
                    Hidden = cfg.Hidden, Layers = cfg.Layers, Heads = cfg.Heads, KvHeads = cfg.KvHeads, HeadDim = cfg.HeadDim,
                    Ffn = cfg.Ffn, Vocab = cfg.Vocab, MaxSeq = cfg.MaxSeq, RotaryDims = cfg.RotaryDims,
                },
                Rope = new RopeDto { AttentionFactor = weights.Rope.AttentionFactor, LongFactors = weights.Rope.LongFactors },
                RmsEpsilon = weights.RmsEpsilon,
                GroupSize = GroupSize,
                Source = new SourceDto { File = source.File, Sha256 = source.Sha256, License = source.License, Attribution = source.Attribution },
                Vocab = new VocabDto
                {
                    Bos = vocab.Bos, Eos = vocab.Eos, Pad = vocab.Pad, Unk = vocab.Unk,
                    Tokens = vocab.Tokens.ToList(),
                    Merges = vocab.Merges.Select(m => m.Left + " " + m.Right).ToList(),
                },
            };
            // The header holds the offsets, and the offsets depend on the header length. Iterate until stable.
            byte[] headerBytes = Array.Empty<byte>();
            long headerLen = 0;
            for (int pass = 0; ; pass++)
            {
                if (pass == 8) throw new InvalidOperationException("Header layout did not converge.");
                long offset = Magic.Length + 8 + headerLen;
                var table = new List<TensorDto>(plan.Count);
                foreach (TensorPlan t in plan)
                {
                    t.Offset = offset;
                    offset += t.Bytes;
                    table.Add(new TensorDto { Name = t.Name, Kind = t.Kind, Rows = t.Rows, Cols = t.Cols, Count = t.Count, Offset = t.Offset, Bytes = t.Bytes });
                }
                header.Tensors = table;
                headerBytes = JsonSerializer.SerializeToUtf8Bytes(header, JsonOptions);
                if (headerBytes.Length > MaximumHeaderBytes) throw new InvalidDataException("Header exceeds the size limit.");
                if (headerBytes.Length == headerLen) break;
                headerLen = headerBytes.Length;
            }

            string temp = path + ".tmp";
            using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                void Emit(ReadOnlySpan<byte> bytes)
                {
                    fs.Write(bytes);
                    hash.AppendData(bytes);
                }

                Emit(Magic);
                Emit(BitConverter.GetBytes(Version));
                Emit(BitConverter.GetBytes((uint)headerBytes.Length));
                Emit(headerBytes);
                foreach (TensorPlan t in plan)
                {
                    if (t.Matrix is not null) EmitQMat(t.Matrix, Emit);
                    else Emit(MemoryMarshal.AsBytes(t.Floats.AsSpan()));
                }
                fs.Write(hash.GetHashAndReset());
            }
            File.Move(temp, path, overwrite: true);
        }

        // Binds each plan entry to its source in the same order PlanTensors uses.
        private static void BindSources(List<TensorPlan> plan, DecoderWeights w)
        {
            int idx = 0;
            for (int l = 0; l < w.Config.Layers; l++)
            {
                plan[idx++].Matrix = w.Wq[l];
                plan[idx++].Matrix = w.Wk[l];
                plan[idx++].Matrix = w.Wv[l];
                plan[idx++].Matrix = w.Wo[l];
                plan[idx++].Matrix = w.W1[l];
                plan[idx++].Matrix = w.W3[l];
                plan[idx++].Matrix = w.W2[l];
                plan[idx++].Floats = w.Norm1[l];
                plan[idx++].Floats = w.Norm2[l];
            }
            plan[idx++].Matrix = w.Embedding;
            plan[idx++].Floats = w.NormF;
        }

        /// <summary>Reads and verifies a weight file.</summary>
        /// <param name="path">File to read.</param>
        /// <param name="expectedSha256">If not null, the file's SHA-256 must equal this (lowercase or uppercase hex).</param>
        /// <returns>The loaded model.</returns>
        /// <exception cref="InvalidDataException">The file is corrupt, truncated, or does not match its own shape.</exception>
        public static WeightModel Read(string path, string? expectedSha256 = null) =>
            Read(path, expectedSha256, progress: null);

        /// <summary>Reads and verifies a weight file while reporting monotonic load progress.</summary>
        /// <param name="path">File to read.</param>
        /// <param name="expectedSha256">If not null, the file's SHA-256 must equal this (lowercase or uppercase hex).</param>
        /// <param name="progress">Optional progress sink reported from the loading thread.</param>
        /// <returns>The loaded model.</returns>
        internal static WeightModel Read(string path, string? expectedSha256, IProgress<A12ModelLoadProgress>? progress)
        {
            HeaderReadResult header = ParseHeader(path, expectedSha256, progress);
            progress?.Report(new A12ModelLoadProgress(25, "Reading tensor payload"));

            // Read tensors in plan order.
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            fs.Position = header.DataStart;
            ModelConfig cfg = header.Config;
            List<TensorPlan> plan = header.Plan;
            long totalPayloadBytes = plan.Sum(t => t.Bytes);
            long completedPayloadBytes = 0;
            var wq = new QMat[cfg.Layers];
            var wk = new QMat[cfg.Layers];
            var wv = new QMat[cfg.Layers];
            var wo = new QMat[cfg.Layers];
            var w1 = new QMat[cfg.Layers];
            var w3 = new QMat[cfg.Layers];
            var w2 = new QMat[cfg.Layers];
            var norm1 = new float[cfg.Layers][];
            var norm2 = new float[cfg.Layers][];
            QMat? embedding = null;
            float[]? normF = null;
            int idx = 0;
            int lastTensorPercent = 24;
            void ReportTensorProgress(string tensorName)
            {
                completedPayloadBytes += plan[idx - 1].Bytes;
                if (progress is null || totalPayloadBytes <= 0) return;
                int percent = 25 + (int)(67L * completedPayloadBytes / totalPayloadBytes);
                if (percent == lastTensorPercent) return;
                lastTensorPercent = percent;
                progress.Report(new A12ModelLoadProgress(percent, $"Reading {tensorName}"));
            }
            for (int l = 0; l < cfg.Layers; l++)
            {
                wq[l] = ReadQMat(fs, plan[idx]); ReportTensorProgress(plan[idx++].Name);
                wk[l] = ReadQMat(fs, plan[idx]); ReportTensorProgress(plan[idx++].Name);
                wv[l] = ReadQMat(fs, plan[idx]); ReportTensorProgress(plan[idx++].Name);
                wo[l] = ReadQMat(fs, plan[idx]); ReportTensorProgress(plan[idx++].Name);
                w1[l] = ReadQMat(fs, plan[idx]); ReportTensorProgress(plan[idx++].Name);
                w3[l] = ReadQMat(fs, plan[idx]); ReportTensorProgress(plan[idx++].Name);
                w2[l] = ReadQMat(fs, plan[idx]); ReportTensorProgress(plan[idx++].Name);
                norm1[l] = ReadFloats(fs, plan[idx]); ReportTensorProgress(plan[idx++].Name);
                norm2[l] = ReadFloats(fs, plan[idx]); ReportTensorProgress(plan[idx++].Name);
            }
            embedding = ReadQMat(fs, plan[idx]); ReportTensorProgress(plan[idx++].Name);
            normF = ReadFloats(fs, plan[idx]); ReportTensorProgress(plan[idx++].Name);

            progress?.Report(new A12ModelLoadProgress(92, "Constructing decoder weights"));
            DecoderWeights weights = new DecoderWeights(cfg, wq, wk, wv, wo, w1, w3, w2, embedding!, norm1, norm2, normF)
            {
                Rope = header.Rope,
                RmsEpsilon = header.RmsEpsilon,
                BaseSha256 = header.FileSha256,
            };
            progress?.Report(new A12ModelLoadProgress(98, "Model weights ready"));
            progress?.Report(new A12ModelLoadProgress(100, "Model file load complete"));
            return new WeightModel(weights, header.Vocab, header.Source, header.FileSha256);
        }

        /// <summary>
        /// Reads and verifies only the header, vocabulary, provenance, and tensor table of a weight file, without
        /// loading the tensor payload. This keeps the 4.33 GB of quantized weights on disk so callers (the vocabulary
        /// importer, the weight inspector, and the visualizer) can inspect shapes and metadata cheaply.
        /// </summary>
        /// <param name="path">File to read.</param>
        /// <param name="expectedSha256">If not null, the file's SHA-256 must equal this (lowercase or uppercase hex).</param>
        /// <returns>
        /// The model config, vocabulary, provenance, one summary per tensor in file order, and the file's SHA-256.
        /// The returned vocabulary, source, and list are freshly allocated and owned by the caller.
        /// </returns>
        /// <exception cref="InvalidDataException">The file is corrupt, truncated, or does not match its own shape.</exception>
        public static (ModelConfig Config, VocabData Vocab, WeightSource Source, IReadOnlyList<TensorSummary> Tensors, string FileSha256)
            ReadHeaderAndVocab(string path, string? expectedSha256 = null)
        {
            HeaderReadResult header = ParseHeader(path, expectedSha256);
            var tensors = new List<TensorSummary>(header.Plan.Count);
            foreach (TensorPlan t in header.Plan)
                tensors.Add(new TensorSummary(t.Name, t.Kind, t.Rows, t.Cols, t.Count, t.Offset, t.Bytes));
            return (header.Config, header.Vocab, header.Source, tensors, header.FileSha256);
        }

        // Everything the reader learns from the header, after full verification. The tensor payload is not included.
        private sealed class HeaderReadResult
        {
            public ModelConfig Config = null!;
            public RopeSpec Rope = null!;
            public float RmsEpsilon;
            public List<TensorPlan> Plan = null!;
            public long DataStart;
            public VocabData Vocab = null!;
            public WeightSource Source = null!;
            public string FileSha256 = "";
        }

        // Verifies the checksum and parses and validates the header and tensor table. Shared by Read and ReadHeaderAndVocab.
        private static HeaderReadResult ParseHeader(string path, string? expectedSha256,
            IProgress<A12ModelLoadProgress>? progress = null)
        {
            if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("The weight file is little-endian.");
            var info = new FileInfo(path);
            if (!info.Exists) throw new InvalidDataException("Weight file not found.");
            long length = info.Length;
            if (length < Magic.Length + 8 + TrailerBytes) throw new InvalidDataException("Weight file is too short.");

            progress?.Report(new A12ModelLoadProgress(0, "Verifying SHA-256 trailer"));
            string fileHash = StreamSha256(path, length - TrailerBytes, out byte[] stored, progress);
            if (expectedSha256 is not null && !string.Equals(fileHash, expectedSha256.ToLowerInvariant(), StringComparison.Ordinal))
                throw new InvalidDataException("Weight file SHA-256 does not match the expected value.");
            if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(fileHash), stored))
                throw new InvalidDataException("Weight file checksum does not match its contents (corrupt or truncated).");

            progress?.Report(new A12ModelLoadProgress(12, "Parsing header"));
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            using var r = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
            byte[] magic = r.ReadBytes(Magic.Length);
            if (!magic.AsSpan().SequenceEqual(Magic)) throw new InvalidDataException("Not an A1.2 weight file (bad magic).");
            uint version = r.ReadUInt32();
            if (version != Version) throw new InvalidDataException($"Unsupported A1.2 version {version}.");
            uint headerLen = r.ReadUInt32();
            if (headerLen == 0 || headerLen > MaximumHeaderBytes || Magic.Length + 8 + headerLen > length - TrailerBytes)
                throw new InvalidDataException("Header length is out of range.");
            byte[] headerBytes = r.ReadBytes((int)headerLen);

            HeaderDto header;
            try
            {
                header = JsonSerializer.Deserialize<HeaderDto>(headerBytes, JsonOptions) ?? throw new InvalidDataException("Header is empty.");
            }
            catch (JsonException e)
            {
                throw new InvalidDataException("Header is not valid: " + e.Message);
            }
            if (header.Format != "LRD-A1.2") throw new InvalidDataException("Unknown format name.");
            if (header.Version != Version) throw new InvalidDataException("Header version mismatch.");
            if (header.GroupSize != GroupSize) throw new InvalidDataException($"Group size must be {GroupSize}.");
            if (header.Config is null) throw new InvalidDataException("Missing config.");
            ConfigDto c = header.Config;
            var cfg = new ModelConfig(c.Hidden, c.Layers, c.Heads, c.KvHeads, c.HeadDim, c.Ffn, c.Vocab, c.MaxSeq, c.RotaryDims);
            try
            {
                cfg.Validate();
            }
            catch (ArgumentException e)
            {
                throw new InvalidDataException("Config is invalid: " + e.Message);
            }

            if (header.Rope is null) throw new InvalidDataException("Missing RoPE spec.");
            RopeSpec rope;
            try
            {
                rope = new RopeSpec(header.Rope.LongFactors, header.Rope.AttentionFactor);
                rope.Validate(cfg);
            }
            catch (ArgumentException e)
            {
                throw new InvalidDataException("RoPE spec is invalid: " + e.Message);
            }
            if (!(header.RmsEpsilon > 0) || header.RmsEpsilon > 1e-2f) throw new InvalidDataException("RMS epsilon is out of range.");
            if (header.Source is null || header.Vocab is null) throw new InvalidDataException("Missing provenance or vocabulary.");

            VocabData vocab = BuildVocab(header.Vocab, cfg.Vocab);
            WeightSource source = new WeightSource(header.Source.File ?? "", header.Source.Sha256 ?? "",
                header.Source.License ?? "", header.Source.Attribution ?? "");

            // Check the table count before building the plan, so a hostile header cannot drive unbounded allocation.
            long dataStart = Magic.Length + 8 + headerLen;
            int expectedTensors = checked(9 * cfg.Layers + 2);
            if (header.Tensors is null || header.Tensors.Count != expectedTensors)
                throw new InvalidDataException("Tensor table does not match the shape.");

            // The table must be exactly the plan for this shape, in order, with contiguous offsets.
            List<TensorPlan> plan = PlanTensors(cfg);
            if (plan.Count != expectedTensors) throw new InvalidDataException("Tensor table does not match the shape.");
            long expectOffset = dataStart;
            for (int i = 0; i < plan.Count; i++)
            {
                TensorPlan want = plan[i];
                TensorDto got = header.Tensors[i];
                if (got.Name != want.Name || got.Kind != want.Kind || got.Rows != want.Rows || got.Cols != want.Cols || got.Count != want.Count)
                    throw new InvalidDataException($"Tensor {i} does not match the expected '{want.Name}'.");
                if (got.Offset != expectOffset || got.Bytes != want.Bytes)
                    throw new InvalidDataException($"Tensor '{want.Name}' has a bad offset or size.");
                want.Offset = got.Offset;
                expectOffset += want.Bytes;
            }
            if (expectOffset != length - TrailerBytes) throw new InvalidDataException("Data section length does not match the tensor table.");

            progress?.Report(new A12ModelLoadProgress(25, "Header and tensor table validated"));
            return new HeaderReadResult
            {
                Config = cfg,
                Rope = rope,
                RmsEpsilon = header.RmsEpsilon,
                Plan = plan,
                DataStart = dataStart,
                Vocab = vocab,
                Source = source,
                FileSha256 = fileHash,
            };
        }

        private static VocabData BuildVocab(VocabDto v, int vocabSize)
        {
            if (v.Tokens is null || v.Tokens.Count != vocabSize) throw new InvalidDataException("Token count must equal the vocabulary size.");
            var merges = new List<(string Left, string Right)>(v.Merges?.Count ?? 0);
            if (v.Merges is not null)
            {
                foreach (string m in v.Merges)
                {
                    int sp = m.IndexOf(' ');
                    if (sp <= 0 || sp != m.LastIndexOf(' ') || sp == m.Length - 1)
                        throw new InvalidDataException("Each merge must be two tokens separated by one space.");
                    merges.Add((m.Substring(0, sp), m.Substring(sp + 1)));
                }
            }
            try
            {
                return new VocabData(v.Tokens, merges, v.Bos, v.Eos, v.Pad, v.Unk);
            }
            catch (ArgumentException e)
            {
                throw new InvalidDataException("Vocabulary is invalid: " + e.Message);
            }
        }

        // ---- tensor plan (shared by writer and reader) ----

        private enum TensorId { Layer, Norm }

        private sealed class TensorPlan
        {
            public string Name = "";
            public string Kind = "";
            public int Rows, Cols, Count;
            public long Bytes;
            public long Offset;
            public TensorId Id;
            public QMat? Matrix;
            public float[] Floats = Array.Empty<float>();
        }

        // Plan order: per layer Wq, Wk, Wv, Wo, W1 (gate), W3 (up), W2, attn norm, ffn norm; then embedding and final norm.
        private static List<TensorPlan> PlanTensors(ModelConfig cfg)
        {
            var list = new List<TensorPlan>();
            int groups = cfg.Hidden / GroupSize;
            for (int l = 0; l < cfg.Layers; l++)
            {
                list.Add(Q($"blk.{l}.attn_q", cfg.Hidden, cfg.Hidden));
                list.Add(Q($"blk.{l}.attn_k", cfg.KvDim, cfg.Hidden));
                list.Add(Q($"blk.{l}.attn_v", cfg.KvDim, cfg.Hidden));
                list.Add(Q($"blk.{l}.attn_output", cfg.Hidden, cfg.Hidden));
                list.Add(Q($"blk.{l}.ffn_gate", cfg.Ffn, cfg.Hidden));
                list.Add(Q($"blk.{l}.ffn_up", cfg.Ffn, cfg.Hidden));
                list.Add(Q($"blk.{l}.ffn_down", cfg.Hidden, cfg.Ffn));
                list.Add(F($"blk.{l}.attn_norm", cfg.Hidden));
                list.Add(F($"blk.{l}.ffn_norm", cfg.Hidden));
            }
            list.Add(Q("token_embd", cfg.Vocab, cfg.Hidden));
            list.Add(F("output_norm", cfg.Hidden));
            return list;

            static TensorPlan Q(string name, int rows, int cols) => new TensorPlan
            {
                Name = name, Kind = "int8", Rows = rows, Cols = cols, Id = TensorId.Layer,
                Bytes = (long)rows * cols + (long)rows * (cols / GroupSize) * 4,
            };
            static TensorPlan F(string name, int count) => new TensorPlan
            {
                Name = name, Kind = "f32", Count = count, Id = TensorId.Norm, Bytes = (long)count * 4,
            };
        }

        // The plan's Matrix/Floats are filled by the writer from the weights; the reader builds QMat from bytes.
        private delegate void SpanSink(ReadOnlySpan<byte> bytes);

        private static void EmitQMat(QMat m, SpanSink emit)
        {
            for (int r = 0; r < m.Rows; r++)
                emit(MemoryMarshal.AsBytes(m.Row(r)));
            for (int r = 0; r < m.Rows; r++)
                emit(MemoryMarshal.AsBytes(m.RowScales(r)));
        }

        private static QMat ReadQMat(FileStream fs, TensorPlan t)
        {
            var w = new sbyte[(long)t.Rows * t.Cols];
            fs.ReadExactly(MemoryMarshal.AsBytes(w.AsSpan()));
            var s = new float[(long)t.Rows * (t.Cols / GroupSize)];
            fs.ReadExactly(MemoryMarshal.AsBytes(s.AsSpan()));
            return new QMat(t.Rows, t.Cols, w, s);
        }

        private static float[] ReadFloats(FileStream fs, TensorPlan t)
        {
            var f = new float[t.Count];
            fs.ReadExactly(MemoryMarshal.AsBytes(f.AsSpan()));
            return f;
        }

        private static string StreamSha256(string path, long hashedLength, out byte[] stored,
            IProgress<A12ModelLoadProgress>? progress = null)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[1 << 20];
            long remaining = hashedLength;
            long processed = 0;
            int lastPercent = -1;
            while (remaining > 0)
            {
                int n = fs.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (n <= 0) throw new InvalidDataException("File is truncated.");
                hash.AppendData(buffer, 0, n);
                remaining -= n;
                processed += n;
                if (progress is not null && hashedLength > 0)
                {
                    int percent = 2 + (int)(10L * processed / hashedLength);
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        progress.Report(new A12ModelLoadProgress(percent, "Verifying SHA-256 trailer"));
                    }
                }
            }
            byte[] digest = hash.GetHashAndReset();
            stored = new byte[TrailerBytes];
            fs.ReadExactly(stored);
            progress?.Report(new A12ModelLoadProgress(12, "SHA-256 trailer verified"));
            return Convert.ToHexString(digest).ToLowerInvariant();
        }

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            WriteIndented = false,
        };

        private sealed class HeaderDto
        {
            [JsonPropertyName("format")] public string? Format { get; set; }
            [JsonPropertyName("version")] public int Version { get; set; }
            [JsonPropertyName("config")] public ConfigDto? Config { get; set; }
            [JsonPropertyName("rope")] public RopeDto? Rope { get; set; }
            [JsonPropertyName("rmsEpsilon")] public float RmsEpsilon { get; set; }
            [JsonPropertyName("groupSize")] public int GroupSize { get; set; }
            [JsonPropertyName("source")] public SourceDto? Source { get; set; }
            [JsonPropertyName("vocab")] public VocabDto? Vocab { get; set; }
            [JsonPropertyName("tensors")] public List<TensorDto>? Tensors { get; set; } = new List<TensorDto>();
        }

        private sealed class ConfigDto
        {
            [JsonPropertyName("hidden")] public int Hidden { get; set; }
            [JsonPropertyName("layers")] public int Layers { get; set; }
            [JsonPropertyName("heads")] public int Heads { get; set; }
            [JsonPropertyName("kvHeads")] public int KvHeads { get; set; }
            [JsonPropertyName("headDim")] public int HeadDim { get; set; }
            [JsonPropertyName("ffn")] public int Ffn { get; set; }
            [JsonPropertyName("vocab")] public int Vocab { get; set; }
            [JsonPropertyName("maxSeq")] public int MaxSeq { get; set; }
            [JsonPropertyName("rotaryDims")] public int RotaryDims { get; set; }
        }

        private sealed class RopeDto
        {
            [JsonPropertyName("attentionFactor")] public double AttentionFactor { get; set; }
            [JsonPropertyName("longFactors")] public float[]? LongFactors { get; set; }
        }

        private sealed class SourceDto
        {
            [JsonPropertyName("file")] public string? File { get; set; }
            [JsonPropertyName("sha256")] public string? Sha256 { get; set; }
            [JsonPropertyName("license")] public string? License { get; set; }
            [JsonPropertyName("attribution")] public string? Attribution { get; set; }
        }

        private sealed class VocabDto
        {
            [JsonPropertyName("bos")] public int Bos { get; set; }
            [JsonPropertyName("eos")] public int Eos { get; set; }
            [JsonPropertyName("pad")] public int Pad { get; set; }
            [JsonPropertyName("unk")] public int Unk { get; set; }
            [JsonPropertyName("tokens")] public List<string>? Tokens { get; set; }
            [JsonPropertyName("merges")] public List<string>? Merges { get; set; }
        }

        private sealed class TensorDto
        {
            [JsonPropertyName("name")] public string? Name { get; set; }
            [JsonPropertyName("kind")] public string? Kind { get; set; }
            [JsonPropertyName("rows")] public int Rows { get; set; }
            [JsonPropertyName("cols")] public int Cols { get; set; }
            [JsonPropertyName("count")] public int Count { get; set; }
            [JsonPropertyName("offset")] public long Offset { get; set; }
            [JsonPropertyName("bytes")] public long Bytes { get; set; }
        }
    }
}
