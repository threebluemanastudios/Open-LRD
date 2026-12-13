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
        /// <summary>2-bit IQ super-block (XXS grid).</summary>
        public const uint IQ2_XXS = 16;
        /// <summary>2-bit IQ super-block with per-group scales (XS grid).</summary>
        public const uint IQ2_XS = 17;
        /// <summary>3-bit IQ super-block (XXS grid).</summary>
        public const uint IQ3_XXS = 18;
        /// <summary>1-bit IQ super-block (signed grid plus delta).</summary>
        public const uint IQ1_S = 19;
        /// <summary>4-bit non-linear block quantization.</summary>
        public const uint IQ4_NL = 20;
        /// <summary>3-bit IQ super-block with per-group scales (S grid).</summary>
        public const uint IQ3_S = 21;
        /// <summary>2-bit IQ super-block with per-group scales (S grid).</summary>
        public const uint IQ2_S = 22;
        /// <summary>4-bit IQ super-block with per-group scales and the IQ4_NL grid.</summary>
        public const uint IQ4_XS = 23;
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
        /// <summary>1-bit IQ super-block with coded scales (IQ1_S grid).</summary>
        public const uint IQ1_M = 29;
        /// <summary>16-bit brain float.</summary>
        public const uint BF16 = 30;
        /// <summary>Ternary quantization, 1.6875 bpw.</summary>
        public const uint TQ1_0 = 34;
        /// <summary>Ternary quantization, 2.0625 bpw.</summary>
        public const uint TQ2_0 = 35;
        /// <summary>OCP MXFP4: E2M1 values with an E8M0 block scale.</summary>
        public const uint MXFP4 = 39;
        /// <summary>NVFP4: E2M1 values with per-16-element UE4M3 scales.</summary>
        public const uint NVFP4 = 40;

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
            [IQ2_XXS] = ("IQ2_XXS", 256, 66),
            [IQ2_XS] = ("IQ2_XS", 256, 74),
            [IQ3_XXS] = ("IQ3_XXS", 256, 98),
            [IQ1_S] = ("IQ1_S", 256, 50),
            [IQ4_NL] = ("IQ4_NL", 32, 18),
            [IQ3_S] = ("IQ3_S", 256, 110),
            [IQ2_S] = ("IQ2_S", 256, 82),
            [IQ4_XS] = ("IQ4_XS", 256, 136),
            [I8] = ("I8", 1, 1),
            [I16] = ("I16", 1, 2),
            [I32] = ("I32", 1, 4),
            [I64] = ("I64", 1, 8),
            [F64] = ("F64", 1, 8),
            [BF16] = ("BF16", 1, 2),
            [IQ1_M] = ("IQ1_M", 256, 56),
            [TQ1_0] = ("TQ1_0", 256, 54),
            [TQ2_0] = ("TQ2_0", 256, 66),
            [MXFP4] = ("MXFP4", 32, 17),
            [NVFP4] = ("NVFP4", 64, 36),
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
