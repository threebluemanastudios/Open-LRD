using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OPEN_LRD.ModelFormats.A12
{
    /// <summary>Model configuration stored in an A12 header.</summary>
    public sealed class A12Config
    {
        /// <summary>Hidden width.</summary>
        public int Hidden { get; init; }
        /// <summary>Layer count.</summary>
        public int Layers { get; init; }
        /// <summary>Attention heads.</summary>
        public int Heads { get; init; }
        /// <summary>Key/value heads.</summary>
        public int KvHeads { get; init; }
        /// <summary>Head dimension.</summary>
        public int HeadDim { get; init; }
        /// <summary>SwiGLU width.</summary>
        public int Ffn { get; init; }
        /// <summary>Vocabulary size.</summary>
        public int Vocab { get; init; }
        /// <summary>Maximum sequence length.</summary>
        public int MaxSeq { get; init; }
        /// <summary>Rotated dimensions.</summary>
        public int RotaryDims { get; init; }
    }

    /// <summary>Provenance stored in an A12 header.</summary>
    public sealed class A12Source
    {
        /// <summary>Source file name.</summary>
        public string File { get; init; } = "";
        /// <summary>Source payload SHA-256.</summary>
        public string Sha256 { get; init; } = "";
        /// <summary>License label.</summary>
        public string License { get; init; } = "";
        /// <summary>Attribution text.</summary>
        public string Attribution { get; init; } = "";
    }

    /// <summary>A tensor-table entry in an A12 file.</summary>
    public sealed class A12Tensor
    {
        /// <summary>Tensor name.</summary>
        public string Name { get; init; } = "";
        /// <summary>"int8" or "f32".</summary>
        public string Kind { get; init; } = "";
        /// <summary>Matrix rows (int8 only).</summary>
        public int Rows { get; init; }
        /// <summary>Matrix columns (int8 only).</summary>
        public int Cols { get; init; }
        /// <summary>Element count (f32 only).</summary>
        public int Count { get; init; }
        /// <summary>Payload offset in bytes.</summary>
        public long Offset { get; init; }
        /// <summary>Payload size in bytes.</summary>
        public long Bytes { get; init; }
    }

    /// <summary>Parsed and trailer-verified A12 header. Tensor data is not read.</summary>
    public sealed class A12Header
    {
        /// <summary>Format version.</summary>
        public uint Version { get; init; }
        /// <summary>Quantization group size.</summary>
        public int GroupSize { get; init; }
        /// <summary>RMSNorm epsilon.</summary>
        public float RmsEpsilon { get; init; }
        /// <summary>Model configuration.</summary>
        public A12Config Config { get; init; } = new A12Config();
        /// <summary>Provenance.</summary>
        public A12Source Source { get; init; } = new A12Source();
        /// <summary>Tensor table in file order.</summary>
        public IReadOnlyList<A12Tensor> Tensors { get; init; } = Array.Empty<A12Tensor>();
        /// <summary>Tokenizer vocabulary tokens.</summary>
        public IReadOnlyList<string> Tokens { get; init; } = Array.Empty<string>();
        /// <summary>Number of BPE merges.</summary>
        public int MergeCount { get; init; }
        /// <summary>Byte offset where tensor payloads begin.</summary>
        public long DataStart { get; init; }
        /// <summary>Header section size in bytes, including magic, version, length, and JSON.</summary>
        public long HeaderBytes { get; init; }
        /// <summary>SHA-256 of the payload, lowercase hex.</summary>
        public string FileSha256 { get; init; } = "";
    }

    /// <summary>
    /// Read-only A12 header reader. Verifies the SHA-256 trailer before parsing, then validates the header shape and
    /// contiguous tensor table without referencing the runtime (HardInspector H2).
    /// </summary>
    public static class A12HeaderReader
    {
        private static readonly byte[] Magic = { (byte)'L', (byte)'R', (byte)'D', (byte)'A', (byte)'1', (byte)'2', 0, 0 };

        /// <summary>Quantization group size accepted by the current format.</summary>
        public const int GroupSize = 32;

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };

        /// <summary>Verifies and parses an A12 header.</summary>
        /// <param name="path">Path to the file.</param>
        /// <exception cref="ModelFormatException">The trailer, magic, version, header, or tensor table is invalid.</exception>
        public static A12Header Read(string path)
        {
            A12TrailerResult trailer = A12TrailerVerifier.Verify(path);
            if (!trailer.Matches) throw new ModelFormatException("A12 checksum does not match its contents (corrupt or truncated).");
            return ReadVerified(path, trailer);
        }

        // Reads a header scalar, converting truncation into the documented format exception.
        private static uint ReadUInt32(BinaryReader reader)
        {
            try
            {
                return reader.ReadUInt32();
            }
            catch (EndOfStreamException e)
            {
                throw new ModelFormatException("A12 header is truncated.", e);
            }
        }

        private static A12Header ReadVerified(string path, A12TrailerResult trailer)
        {
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            using BinaryReader r = new BinaryReader(fs, System.Text.Encoding.UTF8, leaveOpen: true);

            byte[] magic = r.ReadBytes(Magic.Length);
            if (magic.Length != Magic.Length || !magic.AsSpan().SequenceEqual(Magic))
                throw new ModelFormatException("Not an A1.2 weight file (bad magic).");
            uint version = ReadUInt32(r);
            if (version != 1) throw new ModelFormatException($"Unsupported A1.2 version {version}.");
            uint headerLen = ReadUInt32(r);
            long dataStart = Magic.Length + 8L + headerLen;
            if (headerLen == 0 || headerLen > Limits.MaxA12HeaderBytes || dataStart > trailer.PayloadBytes)
                throw new ModelFormatException("A12 header length is out of range.");

            byte[] headerBytes = r.ReadBytes((int)headerLen);
            if (headerBytes.Length != headerLen) throw new ModelFormatException("A12 header is truncated.");

            HeaderDto header;
            try
            {
                header = JsonSerializer.Deserialize<HeaderDto>(headerBytes, JsonOptions) ?? throw new ModelFormatException("A12 header is empty.");
            }
            catch (JsonException e)
            {
                throw new ModelFormatException("A12 header is not valid JSON: " + e.Message);
            }

            if (header.Format != "LRD-A1.2") throw new ModelFormatException("Unknown A12 format name.");
            if (header.Version != version) throw new ModelFormatException("A12 header version mismatch.");
            if (header.GroupSize != GroupSize) throw new ModelFormatException($"A12 group size must be {GroupSize}, got {header.GroupSize}.");
            if (header.Config is null) throw new ModelFormatException("A12 header is missing config.");
            if (header.Source is null) throw new ModelFormatException("A12 header is missing provenance.");
            if (header.Vocab is null) throw new ModelFormatException("A12 header is missing vocabulary.");
            ConfigDto c = header.Config;
            var config = new A12Config
            {
                Hidden = c.Hidden, Layers = c.Layers, Heads = c.Heads, KvHeads = c.KvHeads, HeadDim = c.HeadDim,
                Ffn = c.Ffn, Vocab = c.Vocab, MaxSeq = c.MaxSeq, RotaryDims = c.RotaryDims,
            };
            if (config.Hidden <= 0 || config.Layers <= 0 || config.Heads <= 0 || config.KvHeads <= 0 || config.HeadDim <= 0
                || config.Ffn <= 0 || config.Vocab <= 0 || config.MaxSeq <= 0 || config.Hidden % GroupSize != 0)
                throw new ModelFormatException("A12 config is invalid.");

            if (header.Tensors is null) throw new ModelFormatException("A12 header is missing the tensor table.");
            var tensors = new List<A12Tensor>(header.Tensors.Count);
            long expectedOffset = dataStart;
            long expectedCount;
            try
            {
                expectedCount = checked(9L * config.Layers + 2);
            }
            catch (OverflowException e)
            {
                throw new ModelFormatException("A12 layer count is too large.", e);
            }
            if (header.Tensors.Count != expectedCount)
                throw new ModelFormatException("A12 tensor table does not match the model shape.");
            foreach (TensorDto t in header.Tensors)
            {
                if (t.Name is null || t.Kind is null) throw new ModelFormatException("A12 tensor entry is incomplete.");
                if (t.Offset != expectedOffset) throw new ModelFormatException($"A12 tensor '{t.Name}' has a non-contiguous offset.");
                if (t.Bytes <= 0) throw new ModelFormatException($"A12 tensor '{t.Name}' has a non-positive size.");
                // The table must describe exactly the payload it indexes: kind, shape, and byte size have to agree,
                // so a crafted header cannot make consumers allocate or seek outside the tensor.
                long derivedBytes;
                if (t.Kind == "int8")
                {
                    if (t.Rows <= 0 || t.Cols <= 0 || t.Cols % GroupSize != 0)
                        throw new ModelFormatException($"A12 int8 tensor '{t.Name}' has invalid dimensions.");
                    derivedBytes = (long)t.Rows * t.Cols + (long)t.Rows * (t.Cols / GroupSize) * sizeof(float);
                }
                else if (t.Kind == "f32")
                {
                    if (t.Count <= 0)
                        throw new ModelFormatException($"A12 f32 tensor '{t.Name}' has an invalid element count.");
                    derivedBytes = (long)t.Count * sizeof(float);
                }
                else
                {
                    throw new ModelFormatException($"A12 tensor '{t.Name}' has unsupported kind '{t.Kind}'.");
                }
                if (t.Bytes != derivedBytes)
                    throw new ModelFormatException($"A12 tensor '{t.Name}' size does not match its kind and shape.");
                var tensor = new A12Tensor
                {
                    Name = t.Name, Kind = t.Kind, Rows = t.Rows, Cols = t.Cols, Count = t.Count,
                    Offset = t.Offset, Bytes = t.Bytes,
                };
                tensors.Add(tensor);
                try
                {
                    expectedOffset = checked(expectedOffset + t.Bytes);
                }
                catch (OverflowException e)
                {
                    throw new ModelFormatException($"A12 tensor '{t.Name}' offset overflows.", e);
                }
            }
            if (expectedOffset != trailer.PayloadBytes) throw new ModelFormatException("A12 data section length does not match the tensor table.");

            List<string> tokens = header.Vocab.Tokens ?? new List<string>();
            if (tokens.Count != config.Vocab) throw new ModelFormatException("A12 token count must equal the vocabulary size.");

            return new A12Header
            {
                Version = version,
                GroupSize = header.GroupSize,
                RmsEpsilon = header.RmsEpsilon,
                Config = config,
                Source = new A12Source
                {
                    File = header.Source.File ?? "",
                    Sha256 = header.Source.Sha256 ?? "",
                    License = header.Source.License ?? "",
                    Attribution = header.Source.Attribution ?? "",
                },
                Tensors = tensors,
                Tokens = tokens,
                MergeCount = header.Vocab.Merges?.Count ?? 0,
                DataStart = dataStart,
                HeaderBytes = dataStart,
                FileSha256 = trailer.ComputedSha256,
            };
        }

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
            [JsonPropertyName("tensors")] public List<TensorDto>? Tensors { get; set; }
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
