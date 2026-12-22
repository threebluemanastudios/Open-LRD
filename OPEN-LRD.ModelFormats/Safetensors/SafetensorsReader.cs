using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace OPEN_LRD.ModelFormats.Safetensors
{
    /// <summary>Parsed safetensors header. Tensor data is not read.</summary>
    public sealed class SafetensorsHeader
    {
        /// <summary>Tensors in file order.</summary>
        public List<TensorInfo> Tensors { get; } = new List<TensorInfo>();

        /// <summary>Absolute file offset where the tensor data section begins.</summary>
        public long DataStart { get; init; }

        /// <summary>String metadata from the optional __metadata__ entry.</summary>
        public Dictionary<string, string> Metadata { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Reads a safetensors header: 8-byte little-endian header size, JSON header, then data. Every offset and size is
    /// checked against the file length, and the header size is capped before allocation (D20).
    /// </summary>
    public static class SafetensorsReader
    {
        private static readonly Dictionary<string, int> DtypeBytes = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["F64"] = 8, ["I64"] = 8, ["U64"] = 8,
            ["F32"] = 4, ["I32"] = 4, ["U32"] = 4,
            ["F16"] = 2, ["BF16"] = 2, ["I16"] = 2, ["U16"] = 2,
            ["I8"] = 1, ["U8"] = 1, ["BOOL"] = 1, ["F8_E4M3"] = 1, ["F8_E5M2"] = 1,
        };

        /// <summary>Parses the header of a safetensors file.</summary>
        /// <param name="path">Path to the file.</param>
        /// <exception cref="ModelFormatException">The header is invalid or out of bounds.</exception>
        public static SafetensorsHeader Read(string path)
        {
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            long length = fs.Length;
            if (length < 8) throw new ModelFormatException("File is too short for a safetensors header.");

            byte[] sizeBytes = new byte[8];
            ReadExact(fs, sizeBytes);
            ulong headerSize = BitConverter.ToUInt64(sizeBytes, 0);
            if (headerSize == 0 || headerSize > Limits.MaxSafetensorsHeaderBytes)
                throw new ModelFormatException($"Safetensors header size {headerSize} is outside 1 to {Limits.MaxSafetensorsHeaderBytes}.");
            if (headerSize > (ulong)(length - 8)) throw new ModelFormatException("Safetensors header runs past the end of the file.");

            byte[] json = new byte[(int)headerSize];
            ReadExact(fs, json);
            ulong dataLength = (ulong)(length - 8) - headerSize;

            var result = new SafetensorsHeader { DataStart = 8 + (long)headerSize };
            try
            {
                using JsonDocument doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
                if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new ModelFormatException("Safetensors header is not a JSON object.");
                int count = 0;
                foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Name == "__metadata__")
                    {
                        if (prop.Value.ValueKind != JsonValueKind.Object) throw new ModelFormatException("__metadata__ is not an object.");
                        foreach (JsonProperty m in prop.Value.EnumerateObject())
                        {
                            if (m.Value.ValueKind != JsonValueKind.String) throw new ModelFormatException("__metadata__ values must be strings.");
                            result.Metadata[m.Name] = m.Value.GetString() ?? "";
                        }
                        continue;
                    }
                    if (++count > Limits.MaxSafetensorsTensors) throw new ModelFormatException($"Tensor count exceeds the cap {Limits.MaxSafetensorsTensors}.");
                    result.Tensors.Add(ParseTensor(prop.Name, prop.Value, dataLength));
                }
            }
            catch (JsonException e)
            {
                throw new ModelFormatException("Safetensors header is not valid JSON: " + e.Message);
            }
            return result;
        }

        private static TensorInfo ParseTensor(string name, JsonElement e, ulong dataLength)
        {
            if (e.ValueKind != JsonValueKind.Object) throw new ModelFormatException($"Tensor '{name}' entry is not an object.");
            if (!e.TryGetProperty("dtype", out JsonElement dtypeEl) || dtypeEl.ValueKind != JsonValueKind.String)
                throw new ModelFormatException($"Tensor '{name}' has no dtype.");
            string dtype = dtypeEl.GetString() ?? "";
            if (!e.TryGetProperty("shape", out JsonElement shapeEl) || shapeEl.ValueKind != JsonValueKind.Array)
                throw new ModelFormatException($"Tensor '{name}' has no shape.");
            if (shapeEl.GetArrayLength() > Limits.MaxDims) throw new ModelFormatException($"Tensor '{name}' rank exceeds {Limits.MaxDims}.");

            var shape = new List<ulong>();
            foreach (JsonElement d in shapeEl.EnumerateArray())
            {
                if (d.ValueKind != JsonValueKind.Number || !d.TryGetUInt64(out ulong v)) throw new ModelFormatException($"Tensor '{name}' shape has a non-integer dimension.");
                shape.Add(v);
            }

            if (!e.TryGetProperty("data_offsets", out JsonElement offEl) || offEl.ValueKind != JsonValueKind.Array || offEl.GetArrayLength() != 2)
                throw new ModelFormatException($"Tensor '{name}' has no data_offsets pair.");
            if (!offEl[0].TryGetUInt64(out ulong begin) || !offEl[1].TryGetUInt64(out ulong end))
                throw new ModelFormatException($"Tensor '{name}' data_offsets must be non-negative integers.");
            if (begin > end || end > dataLength) throw new ModelFormatException($"Tensor '{name}' data_offsets lie outside the data section.");

            ulong? expected = null;
            if (DtypeBytes.TryGetValue(dtype, out int size))
            {
                ulong elements = 1;
                foreach (ulong d in shape)
                {
                    if (d != 0 && elements > ulong.MaxValue / d) throw new ModelFormatException($"Tensor '{name}' element count overflows.");
                    elements *= d;
                }
                if (elements > ulong.MaxValue / (ulong)size) throw new ModelFormatException($"Tensor '{name}' byte size overflows.");
                expected = elements * (ulong)size;
                if (expected != end - begin) throw new ModelFormatException($"Tensor '{name}' size does not match its shape and dtype.");
            }

            return new TensorInfo { Name = name, Type = dtype, Shape = shape.ToArray(), Bytes = expected ?? end - begin, DataOffset = begin };
        }

        private static void ReadExact(FileStream fs, byte[] buffer)
        {
            int off = 0;
            while (off < buffer.Length)
            {
                int n = fs.Read(buffer, off, buffer.Length - off);
                if (n <= 0) throw new ModelFormatException("File is truncated inside the header.");
                off += n;
            }
        }
    }
}
