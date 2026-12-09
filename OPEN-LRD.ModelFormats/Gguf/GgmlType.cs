using System;
using System.Collections.Generic;

namespace OPEN_LRD.ModelFormats.Gguf
{
    /// <summary>GGML tensor type codes, block geometry, and human-readable names (HardInspector H11).</summary>
    public static class GgmlType
    {
        /// <summary>32-bit IEEE float.</summary>
        public const uint F32 = 0;
        /// <summary>16-bit IEEE float.</summary>
        public const uint F16 = 1;
        /// <summary>4-bit legacy block quantization.</summary>
        public const uint Q4_0 = 2;
        /// <summary>4-bit legacy block quantization with a minimum.</summary>
        public const uint Q4_1 = 3;
        /// <summary>5-bit legacy block quantization.</summary>
        public const uint Q5_0 = 6;
        /// <summary>5-bit legacy block quantization with a minimum.</summary>
        public const uint Q5_1 = 7;
        /// <summary>8-bit legacy block quantization.</summary>
        public const uint Q8_0 = 8;
        /// <summary>8-bit legacy block quantization with a sum.</summary>
        public const uint Q8_1 = 9;
        /// <summary>2-bit K-quant super-block.</summary>
        public const uint Q2_K = 10;
        /// <summary>3-bit K-quant super-block.</summary>
        public const uint Q3_K = 11;
        /// <summary>4-bit K-quant super-block.</summary>
        public const uint Q4_K = 12;
        /// <summary>5-bit K-quant super-block.</summary>
        public const uint Q5_K = 13;
        /// <summary>6-bit K-quant super-block.</summary>
        public const uint Q6_K = 14;
        /// <summary>8-bit K-quant super-block.</summary>
        public const uint Q8_K = 15;
        /// <summary>8-bit signed integer.</summary>
        public const uint I8 = 24;
        /// <summary>16-bit signed integer.</summary>
        public const uint I16 = 25;
        /// <summary>32-bit signed integer.</summary>
        public const uint I32 = 26;
        /// <summary>64-bit signed integer.</summary>
        public const uint I64 = 27;
        /// <summary>64-bit IEEE float.</summary>
        public const uint F64 = 28;
        /// <summary>16-bit brain float.</summary>
        public const uint BF16 = 30;

        private static readonly Dictionary<uint, (string Name, int Elements, int Bytes)> Types = new()
        {
            [F32] = ("F32", 1, 4),
            [F16] = ("F16", 1, 2),
            [Q4_0] = ("Q4_0", 32, 18),
            [Q4_1] = ("Q4_1", 32, 20),
            [Q5_0] = ("Q5_0", 32, 22),
            [Q5_1] = ("Q5_1", 32, 24),
            [Q8_0] = ("Q8_0", 32, 34),
            [Q8_1] = ("Q8_1", 32, 36),
            [Q2_K] = ("Q2_K", 256, 84),
            [Q3_K] = ("Q3_K", 256, 110),
            [Q4_K] = ("Q4_K", 256, 144),
            [Q5_K] = ("Q5_K", 256, 176),
            [Q6_K] = ("Q6_K", 256, 210),
            [Q8_K] = ("Q8_K", 256, 292),
            [I8] = ("I8", 1, 1),
            [I16] = ("I16", 1, 2),
            [I32] = ("I32", 1, 4),
            [I64] = ("I64", 1, 8),
            [F64] = ("F64", 1, 8),
            [BF16] = ("BF16", 1, 2),
        };

        /// <summary>Type codes that the shared decoder understands.</summary>
        public static IReadOnlyCollection<uint> SupportedTypes => Types.Keys;

        /// <summary>Returns true when the code is in the shared standard set.</summary>
        /// <param name="code">GGML type code.</param>
        public static bool IsKnown(uint code) => Types.ContainsKey(code);

        /// <summary>Human-readable name for a code, or "type N" when unknown.</summary>
        /// <param name="code">GGML type code.</param>
        public static string Name(uint code) => Types.TryGetValue(code, out var info) ? info.Name : $"type {code}";

        /// <summary>Number of elements in one block, or 0 when the code is unknown.</summary>
        /// <param name="code">GGML type code.</param>
        public static int ElementsPerBlock(uint code) => Types.TryGetValue(code, out var info) ? info.Elements : 0;

        /// <summary>Number of bytes in one block, or 0 when the code is unknown.</summary>
        /// <param name="code">GGML type code.</param>
        public static int BytesPerBlock(uint code) => Types.TryGetValue(code, out var info) ? info.Bytes : 0;

        /// <summary>Returns the block geometry for a known code.</summary>
        /// <param name="code">GGML type code.</param>
        /// <param name="elementsPerBlock">Elements in one block.</param>
        /// <param name="bytesPerBlock">Bytes in one block.</param>
        public static bool TryGetBlock(uint code, out int elementsPerBlock, out int bytesPerBlock)
        {
            if (Types.TryGetValue(code, out var info))
            {
                elementsPerBlock = info.Elements;
                bytesPerBlock = info.Bytes;
                return true;
            }
            elementsPerBlock = 0;
            bytesPerBlock = 0;
            return false;
        }
    }
}
