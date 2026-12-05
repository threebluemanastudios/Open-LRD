using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>
    /// fp32 LoRA adapter on the attention Q and V projections, the attention output, and the MLP down projection
    /// (plan D15). The adapter is applied as y += (alpha / rank) * B (A x). It is bound to the base weight file by
    /// SHA-256: loading or attaching against a different base is refused (plan C11).
    ///
    /// File layout, little-endian: magic "LRDLORA\0" (8 bytes), u32 version (1), u32 rank, f32 alpha,
    /// 64 ASCII hex bytes of the base file SHA-256, u32 target count, then per target: u32 layer, u8 kind
    /// (0 = q, 1 = v, 2 = o, 3 = down), A (rank x in, fp32 row-major), B (out x rank, fp32 row-major).
    /// Trailer: 32-byte SHA-256 of everything before it.
    /// </summary>
    public sealed class LoraAdapter
    {
        /// <summary>File magic.</summary>
        public static readonly byte[] Magic = Encoding.ASCII.GetBytes("LRDLORA\0");

        /// <summary>Format version written and accepted.</summary>
        public const uint Version = 1;

        /// <summary>Projection kinds with an adapter.</summary>
        public enum Kind : byte
        {
            /// <summary>Query rows of the fused QKV projection.</summary>
            Q = 0,
            /// <summary>Value rows of the fused QKV projection.</summary>
            V = 1,
            /// <summary>Attention output projection.</summary>
            O = 2,
            /// <summary>MLP down projection.</summary>
            Down = 3,
        }

        private readonly Dictionary<(int Layer, Kind Kind), (float[] A, float[] B)> targets;

        /// <summary>Creates an adapter.</summary>
        /// <param name="baseSha256">Lowercase hex SHA-256 of the base weight file.</param>
        /// <param name="rank">Rank, 1 to 64.</param>
        /// <param name="alpha">Scale numerator, finite.</param>
        public LoraAdapter(string baseSha256, int rank, float alpha)
        {
            if (baseSha256 is null || baseSha256.Length != 64 || !IsLowerHex(baseSha256))
                throw new ArgumentException("Base SHA-256 must be 64 lowercase hex characters.", nameof(baseSha256));
            if (rank < 1 || rank > 64) throw new ArgumentOutOfRangeException(nameof(rank), "Rank must be 1 to 64.");
            if (!float.IsFinite(alpha)) throw new ArgumentOutOfRangeException(nameof(alpha));
            BaseSha256 = baseSha256;
            Rank = rank;
            Alpha = alpha;
            targets = new Dictionary<(int, Kind), (float[], float[])>();
        }

        /// <summary>Base weight file SHA-256 this adapter is bound to.</summary>
        public string BaseSha256 { get; }

        /// <summary>LoRA rank.</summary>
        public int Rank { get; }

        /// <summary>Scale numerator.</summary>
        public float Alpha { get; }

        /// <summary>Number of adapted projections.</summary>
        public int TargetCount => targets.Count;

        /// <summary>Adds one projection. A is rank x in, B is out x rank, both row-major.</summary>
        public void SetTarget(int layer, Kind kind, float[] a, float[] b)
        {
            if (layer < 0) throw new ArgumentOutOfRangeException(nameof(layer));
            if (a is null || b is null) throw new ArgumentNullException(a is null ? nameof(a) : nameof(b));
            if (a.Length % Rank != 0 || b.Length % Rank != 0 || a.Length == 0 || b.Length == 0)
                throw new ArgumentException("A and B must be whole multiples of the rank.");
            foreach (float v in a) if (!float.IsFinite(v)) throw new ArgumentException("Adapter values must be finite.");
            foreach (float v in b) if (!float.IsFinite(v)) throw new ArgumentException("Adapter values must be finite.");
            targets[(layer, kind)] = ((float[])a.Clone(), (float[])b.Clone());
        }

        /// <summary>Checks every target against the model shape. Throws <see cref="ArgumentException"/> on a mismatch.</summary>
        public void Validate(ModelConfig cfg)
        {
            foreach (var kv in targets)
            {
                (int inCols, int outRows) = Shape(cfg, kv.Key.Kind);
                if (kv.Value.A.Length != Rank * inCols || kv.Value.B.Length != outRows * Rank)
                    throw new ArgumentException($"Adapter target layer {kv.Key.Layer} {kv.Key.Kind} does not match the model shape.");
            }
        }

        /// <summary>True when the projection has an adapter.</summary>
        public bool Has(int layer, Kind kind) => targets.ContainsKey((layer, kind));

        // Read-only access to the factors for inspection (the inspector computes Frobenius norms). The arrays are
        // shared, not copied, so callers must not mutate them.
        internal bool TryGetTarget(int layer, Kind kind, out float[] a, out float[] b)
        {
            if (targets.TryGetValue((layer, kind), out var target))
            {
                a = target.A;
                b = target.B;
                return true;
            }
            a = Array.Empty<float>();
            b = Array.Empty<float>();
            return false;
        }

        /// <summary>Adds the adapter output for one projection: output[r] += (alpha/rank) * sum_k B[r,k] * (A x)[k].</summary>
        /// <param name="layer">Layer index.</param>
        /// <param name="kind">Projection.</param>
        /// <param name="input">Projection input.</param>
        /// <param name="output">Projection output, updated in place. Its offset must be given by <paramref name="offset"/>.</param>
        /// <param name="offset">Start of the projection's rows inside <paramref name="output"/>.</param>
        /// <param name="rows">Output rows of the projection.</param>
        public void AddTo(int layer, Kind kind, ReadOnlySpan<float> input, Span<float> output, int offset, int rows)
        {
            if (!targets.TryGetValue((layer, kind), out var t)) return;
            int inCols = t.A.Length / Rank;
            int outRows = t.B.Length / Rank;
            if (input.Length != inCols || outRows != rows) throw new ArgumentException("Adapter shape does not match the projection.");
            Span<float> ax = stackalloc float[Rank];
            for (int k = 0; k < Rank; k++)
            {
                float acc = 0f;
                int ab = k * inCols;
                for (int c = 0; c < inCols; c++) acc += t.A[ab + c] * input[c];
                ax[k] = acc;
            }
            float scale = Alpha / Rank;
            for (int r = 0; r < rows; r++)
            {
                float acc = 0f;
                int bb = r * Rank;
                for (int k = 0; k < Rank; k++) acc += t.B[bb + k] * ax[k];
                output[offset + r] += scale * acc;
            }
        }

        /// <summary>Writes the adapter to a file (temporary file, then moved into place).</summary>
        public void Write(string path)
        {
            if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("The adapter file is little-endian.");
            string temp = path + ".tmp";
            using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                void Emit(ReadOnlySpan<byte> b) { fs.Write(b); hash.AppendData(b); }
                Emit(Magic);
                Emit(BitConverter.GetBytes(Version));
                Emit(BitConverter.GetBytes((uint)Rank));
                Emit(BitConverter.GetBytes(Alpha));
                Emit(Encoding.ASCII.GetBytes(BaseSha256));
                Emit(BitConverter.GetBytes((uint)targets.Count));
                foreach (var kv in targets.OrderBy(k => k.Key.Layer).ThenBy(k => (int)k.Key.Kind))
                {
                    Emit(BitConverter.GetBytes((uint)kv.Key.Layer));
                    Emit(new[] { (byte)kv.Key.Kind });
                    Emit(MemoryMarshal.AsBytes(kv.Value.A.AsSpan()));
                    Emit(MemoryMarshal.AsBytes(kv.Value.B.AsSpan()));
                }
                fs.Write(hash.GetHashAndReset());
            }
            File.Move(temp, path, overwrite: true);
        }

        /// <summary>
        /// Reads an adapter. The file checksum is verified first. The base SHA-256 recorded in the file must equal
        /// <paramref name="expectedBaseSha256"/>, and every target must match the base shape (checked by the decoder on attach).
        /// </summary>
        /// <exception cref="InvalidDataException">Corrupt, truncated, or bound to a different base.</exception>
        public static LoraAdapter Read(string path, string expectedBaseSha256, ModelConfig cfg)
        {
            if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("The adapter file is little-endian.");
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length < Magic.Length + 4 + 4 + 4 + 64 + 4 + 32) throw new InvalidDataException("Adapter file is too short.");
            byte[] body = bytes.AsSpan(0, bytes.Length - 32).ToArray();
            byte[] stored = bytes.AsSpan(bytes.Length - 32).ToArray();
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(body), stored))
                throw new InvalidDataException("Adapter checksum does not match its contents.");

            using var ms = new MemoryStream(body, writable: false);
            using var r = new BinaryReader(ms, Encoding.ASCII, leaveOpen: true);
            byte[] magic = r.ReadBytes(Magic.Length);
            if (!magic.AsSpan().SequenceEqual(Magic)) throw new InvalidDataException("Not a LoRA adapter (bad magic).");
            if (r.ReadUInt32() != Version) throw new InvalidDataException("Unsupported adapter version.");
            uint rank = r.ReadUInt32();
            float alpha = r.ReadSingle();
            string baseSha = Encoding.ASCII.GetString(r.ReadBytes(64));
            if (!string.Equals(baseSha, expectedBaseSha256, StringComparison.Ordinal))
                throw new InvalidDataException("Adapter is bound to a different base weight file.");
            if (rank < 1 || rank > 64) throw new InvalidDataException("Rank must be 1 to 64.");
            var adapter = new LoraAdapter(baseSha, (int)rank, alpha);
            uint count = r.ReadUInt32();
            if (count > 4 * (uint)cfg.Layers) throw new InvalidDataException("Too many adapter targets for this model.");
            for (uint i = 0; i < count; i++)
            {
                uint layer = r.ReadUInt32();
                if (layer >= cfg.Layers) throw new InvalidDataException("Adapter layer is outside the model.");
                Kind kind = (Kind)r.ReadByte();
                if ((byte)kind > 3) throw new InvalidDataException("Unknown adapter target.");
                (int inCols, int outRows) = Shape(cfg, kind);
                float[] a = ReadFloats(r, (int)rank * inCols);
                float[] b = ReadFloats(r, outRows * (int)rank);
                if (adapter.Has((int)layer, kind)) throw new InvalidDataException("Duplicate adapter target.");
                adapter.SetTarget((int)layer, kind, a, b);
            }
            if (ms.Position != ms.Length) throw new InvalidDataException("Trailing bytes in adapter file.");
            return adapter;
        }

        /// <summary>Input width and output rows for a projection kind.</summary>
        public static (int In, int Out) Shape(ModelConfig cfg, Kind kind) => kind switch
        {
            Kind.Q => (cfg.Hidden, cfg.Hidden),
            Kind.V => (cfg.Hidden, cfg.KvDim),
            Kind.O => (cfg.Hidden, cfg.Hidden),
            Kind.Down => (cfg.Ffn, cfg.Hidden),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        private static float[] ReadFloats(BinaryReader r, int count)
        {
            var f = new float[count];
            byte[] raw = r.ReadBytes(count * 4);
            if (raw.Length != count * 4) throw new InvalidDataException("Adapter data is truncated.");
            Buffer.BlockCopy(raw, 0, f, 0, raw.Length);
            return f;
        }

        private static bool IsLowerHex(string s)
        {
            foreach (char c in s)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }
    }
}
