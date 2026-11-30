using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ModelInspector.Inspection
{
    /// <summary>A parsed GGUF metadata value. Arrays larger than <see cref="Limits.MaxStoredArray"/> keep only their count.</summary>
    public sealed class GgufValue
    {
        /// <summary>GGUF value type code.</summary>
        public uint Type { get; init; }

        /// <summary>Scalar value (string, bool, integer, or float). Null for arrays.</summary>
        public object? Scalar { get; init; }

        /// <summary>Array element type code. Null for scalars.</summary>
        public uint? ElementType { get; init; }

        /// <summary>Array element count. Null for scalars.</summary>
        public ulong? ArrayCount { get; init; }

        /// <summary>Stored array elements, or null when the array was larger than the storage cap.</summary>
        public List<object?>? Elements { get; init; }
    }

    /// <summary>A GGUF tensor descriptor. Data is not read.</summary>
    public sealed class GgufTensor
    {
        /// <summary>Tensor name.</summary>
        public string Name { get; init; } = "";

        /// <summary>Dimensions in GGUF order (innermost first).</summary>
        public ulong[] Dims { get; init; } = Array.Empty<ulong>();

        /// <summary>ggml type code.</summary>
        public uint GgmlType { get; init; }

        /// <summary>Byte size of the data, or null when the type is not in the known table.</summary>
        public ulong? Bytes { get; init; }

        /// <summary>Offset from the start of the data section.</summary>
        public ulong Offset { get; init; }
    }

    /// <summary>Parsed GGUF header: version, metadata, and tensor table. The tensor data is never read.</summary>
    public sealed class GgufHeader
    {
        /// <summary>GGUF version (2 or 3).</summary>
        public uint Version { get; init; }

        /// <summary>Metadata in file order.</summary>
        public IReadOnlyDictionary<string, GgufValue> Metadata { get; init; } = new Dictionary<string, GgufValue>();

        /// <summary>Tensor descriptors in file order.</summary>
        public IReadOnlyList<GgufTensor> Tensors { get; init; } = Array.Empty<GgufTensor>();

        /// <summary>Byte offset in the file where tensor data begins.</summary>
        public long DataStart { get; init; }

        /// <summary>Alignment of the data section.</summary>
        public ulong Alignment { get; init; }
    }

    /// <summary>
    /// Reads a GGUF header (versions 2 and 3) with bounds checks on every length, count, and offset. Untrusted input:
    /// nothing is allocated from a file value until it has passed a cap in <see cref="Limits"/>.
    /// </summary>
    public static class GgufReader
    {
        private const uint Magic = 0x46554747; // "GGUF" read as little-endian uint32
        private const ulong DefaultAlignment = 32;

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        /// <summary>Known ggml types: element size in bytes and elements per block (K-quant and legacy blocks).</summary>
        private static readonly Dictionary<uint, (ulong BlockBytes, ulong BlockElems)> GgmlTypes = new()
        {
            [0] = (4, 1),    // F32
            [1] = (2, 1),    // F16
            [2] = (18, 32),  // Q4_0
            [3] = (20, 32),  // Q4_1
            [6] = (22, 32),  // Q5_0
            [7] = (24, 32),  // Q5_1
            [8] = (34, 32),  // Q8_0
            [30] = (2, 1),   // BF16
        };

        /// <summary>Human-readable name for a ggml type code, or "type N" when unknown.</summary>
        public static string GgmlTypeName(uint code) => code switch
        {
            0 => "F32", 1 => "F16", 2 => "Q4_0", 3 => "Q4_1", 6 => "Q5_0", 7 => "Q5_1", 8 => "Q8_0", 30 => "BF16",
            _ => $"type {code}",
        };

        /// <summary>Parses the header of a GGUF file.</summary>
        /// <param name="path">Path to the file.</param>
        /// <exception cref="InspectionException">The header is invalid, truncated, or out of bounds.</exception>
        public static GgufHeader Read(string path, bool keepStringArrays = false)
        {
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            using BinaryReader r = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
            long length = fs.Length;

            uint magic = ReadU32(r, fs, length);
            if (magic != Magic) throw new InspectionException("Not a GGUF file (bad magic).");
            uint version = ReadU32(r, fs, length);
            if (version != 2 && version != 3) throw new InspectionException($"Unsupported GGUF version {version} (supported: 2, 3).");

            ulong tensorCount = ReadU64(r, fs, length);
            ulong kvCount = ReadU64(r, fs, length);
            if (tensorCount > Limits.MaxTensorCount) throw new InspectionException($"Tensor count {tensorCount} exceeds the cap {Limits.MaxTensorCount}.");
            if (kvCount > Limits.MaxMetadataCount) throw new InspectionException($"Metadata count {kvCount} exceeds the cap {Limits.MaxMetadataCount}.");

            var metadata = new Dictionary<string, GgufValue>(StringComparer.Ordinal);
            for (ulong i = 0; i < kvCount; i++)
            {
                string key = ReadString(r, fs, length);
                if (metadata.ContainsKey(key)) throw new InspectionException($"Duplicate metadata key '{key}'.");
                uint type = ReadU32(r, fs, length);
                metadata[key] = ReadValue(r, fs, length, type, allowArray: true, keepStringArrays);
            }

            ulong alignment = DefaultAlignment;
            if (metadata.TryGetValue("general.alignment", out GgufValue? align))
            {
                if (align.Scalar is not null && TryUnsigned(align.Scalar, out ulong a)) alignment = a;
                else throw new InspectionException("general.alignment is not an unsigned integer.");
            }
            if (alignment == 0 || (alignment & (alignment - 1)) != 0 || alignment > 4096)
                throw new InspectionException($"general.alignment {alignment} must be a power of two no larger than 4096.");

            var tensors = new List<GgufTensor>((int)tensorCount);
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (ulong i = 0; i < tensorCount; i++)
            {
                string name = ReadString(r, fs, length);
                if (!names.Add(name)) throw new InspectionException($"Duplicate tensor name '{name}'.");
                uint nDims = ReadU32(r, fs, length);
                if (nDims == 0 || nDims > Limits.MaxDims) throw new InspectionException($"Tensor '{name}' has {nDims} dimensions (allowed 1 to {Limits.MaxDims}).");
                ulong[] dims = new ulong[nDims];
                for (int d = 0; d < dims.Length; d++)
                {
                    dims[d] = ReadU64(r, fs, length);
                    if (dims[d] == 0) throw new InspectionException($"Tensor '{name}' has a zero dimension.");
                }
                uint type = ReadU32(r, fs, length);
                ulong offset = ReadU64(r, fs, length);
                tensors.Add(new GgufTensor
                {
                    Name = name,
                    Dims = dims,
                    GgmlType = type,
                    Bytes = TensorBytes(name, dims, type),
                    Offset = offset,
                });
            }

            long dataStart = AlignUp(fs.Position, alignment);
            if (dataStart > length) throw new InspectionException("File ends before the data section starts.");

            foreach (GgufTensor t in tensors)
            {
                if (t.Bytes is null) continue;
                ulong start = (ulong)dataStart + t.Offset;
                if (start < (ulong)dataStart || start > (ulong)length || t.Bytes.Value > (ulong)length - start)
                    throw new InspectionException($"Tensor '{t.Name}' data lies outside the file.");
            }

            return new GgufHeader
            {
                Version = version,
                Metadata = metadata,
                Tensors = tensors,
                DataStart = dataStart,
                Alignment = alignment,
            };
        }

        /// <summary>Byte size of a tensor, or null for an unknown type. Throws when the element count does not fill whole blocks.</summary>
        private static ulong? TensorBytes(string name, ulong[] dims, uint type)
        {
            ulong elements = 1;
            foreach (ulong d in dims)
            {
                if (elements > ulong.MaxValue / d) throw new InspectionException($"Tensor '{name}' element count overflows.");
                elements *= d;
            }
            if (!GgmlTypes.TryGetValue(type, out var info)) return null;
            if (elements % info.BlockElems != 0) throw new InspectionException($"Tensor '{name}' element count is not a multiple of its block size.");
            ulong blocks = elements / info.BlockElems;
            if (blocks > ulong.MaxValue / info.BlockBytes) throw new InspectionException($"Tensor '{name}' byte size overflows.");
            return blocks * info.BlockBytes;
        }

        private static GgufValue ReadValue(BinaryReader r, FileStream fs, long length, uint type, bool allowArray, bool keepStringArrays = false)
        {
            switch (type)
            {
                case 0: return Scalar(type, ReadByte(r, fs, length));
                case 1: return Scalar(type, (sbyte)ReadByte(r, fs, length));
                case 2: return Scalar(type, ReadU16(r, fs, length));
                case 3: return Scalar(type, (short)ReadU16(r, fs, length));
                case 4: return Scalar(type, ReadU32(r, fs, length));
                case 5: return Scalar(type, (int)ReadU32(r, fs, length));
                case 6: return Scalar(type, BitConverter.Int32BitsToSingle((int)ReadU32(r, fs, length)));
                case 7:
                    byte b = ReadByte(r, fs, length);
                    if (b > 1) throw new InspectionException("Boolean metadata value is not 0 or 1.");
                    return Scalar(type, b == 1);
                case 8: return Scalar(type, ReadString(r, fs, length));
                case 10: return Scalar(type, ReadU64(r, fs, length));
                case 11: return Scalar(type, (long)ReadU64(r, fs, length));
                case 12: return Scalar(type, BitConverter.Int64BitsToDouble((long)ReadU64(r, fs, length)));
                case 9:
                    if (!allowArray) throw new InspectionException("Nested arrays are not allowed.");
                    return ReadArray(r, fs, length, keepStringArrays);
                default:
                    throw new InspectionException($"Unknown metadata value type {type}.");
            }
        }

        private static GgufValue ReadArray(BinaryReader r, FileStream fs, long length, bool keepStringArrays)
        {
            uint elemType = ReadU32(r, fs, length);
            ulong count = ReadU64(r, fs, length);
            if (count > Limits.MaxArrayCount) throw new InspectionException($"Array length {count} exceeds the cap {Limits.MaxArrayCount}.");
            if (elemType == 9) throw new InspectionException("Nested arrays are not allowed.");
            // String arrays (the tokenizer vocabulary and merges) are kept in full only when the caller asks.
            bool keep = count <= (ulong)Limits.MaxStoredArray || (keepStringArrays && elemType == 8);
            List<object?>? kept = keep ? new List<object?>((int)count) : null;
            for (ulong i = 0; i < count; i++)
            {
                GgufValue v = ReadValue(r, fs, length, elemType, allowArray: false);
                if (kept is not null) kept.Add(v.Scalar);
            }
            return new GgufValue { Type = 9, ElementType = elemType, ArrayCount = count, Elements = kept };
        }

        private static GgufValue Scalar(uint type, object value) => new GgufValue { Type = type, Scalar = value };

        /// <summary>Converts an unsigned integer scalar to ulong. Returns false for other types or negative values.</summary>
        public static bool TryUnsigned(object? v, out ulong value)
        {
            switch (v)
            {
                case byte b: value = b; return true;
                case ushort us: value = us; return true;
                case uint ui: value = ui; return true;
                case ulong ul: value = ul; return true;
                case int i when i >= 0: value = (ulong)i; return true;
                case long l when l >= 0: value = (ulong)l; return true;
                default: value = 0; return false;
            }
        }

        private static long AlignUp(long value, ulong alignment)
        {
            ulong a = alignment;
            return (long)(((ulong)value + a - 1) & ~(a - 1));
        }

        // Every read goes through Need, so a short file is reported as truncated, never as an unhandled EOF.
        private static byte[] Need(BinaryReader r, FileStream fs, long length, int count)
        {
            if (count < 0 || fs.Position + count > length) throw new InspectionException("File is truncated inside the header.");
            return r.ReadBytes(count);
        }

        private static byte ReadByte(BinaryReader r, FileStream fs, long length) => Need(r, fs, length, 1)[0];

        private static ushort ReadU16(BinaryReader r, FileStream fs, long length) => BitConverter.ToUInt16(Need(r, fs, length, 2), 0);

        private static uint ReadU32(BinaryReader r, FileStream fs, long length) => BitConverter.ToUInt32(Need(r, fs, length, 4), 0);

        private static ulong ReadU64(BinaryReader r, FileStream fs, long length) => BitConverter.ToUInt64(Need(r, fs, length, 8), 0);

        private static string ReadString(BinaryReader r, FileStream fs, long length)
        {
            ulong n = ReadU64(r, fs, length);
            if (n > Limits.MaxStringBytes) throw new InspectionException($"String length {n} exceeds the cap {Limits.MaxStringBytes}.");
            byte[] bytes = Need(r, fs, length, (int)n);
            try
            {
                return StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                throw new InspectionException("String is not valid UTF-8.");
            }
        }
    }
}
