using System;

namespace OPEN_LRD.ModelFormats.Gguf
{
    /// <summary>
    /// Decodes one GGML block into floats for the shared standard type set (HardInspector H11). Integer and F64 blocks
    /// are converted to float for statistical purposes. Unknown types are refused.
    /// </summary>
    public static class GgmlBlockDecoder
    {
        /// <summary>Decodes a single block.</summary>
        /// <param name="ggmlType">GGML type code.</param>
        /// <param name="block">Raw block bytes.</param>
        /// <param name="destination">Destination floats; must hold <see cref="GgmlType.ElementsPerBlock"/> values.</param>
        /// <exception cref="ModelFormatException">The type is not supported or the spans have the wrong size.</exception>
        public static void Decode(uint ggmlType, ReadOnlySpan<byte> block, Span<float> destination)
        {
            int expectedBytes = GgmlType.BytesPerBlock(ggmlType);
            int expectedElements = GgmlType.ElementsPerBlock(ggmlType);
            if (expectedBytes == 0) throw new ModelFormatException($"GGML type {ggmlType} is not supported by the shared decoder.");
            if (block.Length != expectedBytes) throw new ModelFormatException($"GGML type {GgmlType.Name(ggmlType)} needs {expectedBytes} bytes per block, got {block.Length}.");
            if (destination.Length < expectedElements) throw new ModelFormatException($"Destination needs at least {expectedElements} floats for {GgmlType.Name(ggmlType)}.");

            switch (ggmlType)
            {
                case GgmlType.F32: DecodeF32(block, destination); break;
                case GgmlType.F16: DecodeF16(block, destination); break;
                case GgmlType.BF16: DecodeBf16(block, destination); break;
                case GgmlType.F64: DecodeF64(block, destination); break;
                case GgmlType.I8: DecodeI8(block, destination); break;
                case GgmlType.I16: DecodeI16(block, destination); break;
                case GgmlType.I32: DecodeI32(block, destination); break;
                case GgmlType.I64: DecodeI64(block, destination); break;
                case GgmlType.Q4_0: DecodeQ4_0(block, destination); break;
                case GgmlType.Q4_1: DecodeQ4_1(block, destination); break;
                case GgmlType.Q5_0: DecodeQ5_0(block, destination); break;
                case GgmlType.Q5_1: DecodeQ5_1(block, destination); break;
                case GgmlType.Q8_0: DecodeQ8_0(block, destination); break;
                case GgmlType.Q8_1: DecodeQ8_1(block, destination); break;
                case GgmlType.Q2_K: DecodeQ2K(block, destination); break;
                case GgmlType.Q3_K: DecodeQ3K(block, destination); break;
                case GgmlType.Q4_K: DecodeQ4K(block, destination); break;
                case GgmlType.Q5_K: DecodeQ5K(block, destination); break;
                case GgmlType.Q6_K: DecodeQ6K(block, destination); break;
                case GgmlType.Q8_K: DecodeQ8K(block, destination); break;
                default: throw new ModelFormatException($"GGML type {ggmlType} is not supported by the shared decoder.");
            }
        }

        /// <summary>Converts a little-endian half-precision value to float.</summary>
        /// <param name="bits">Raw 16-bit value.</param>
        public static float HalfToFloat(ushort bits) => (float)BitConverter.UInt16BitsToHalf(bits);

        /// <summary>Converts a little-endian brain-float16 value to float.</summary>
        /// <param name="bits">Raw 16-bit value.</param>
        public static float Bf16ToFloat(ushort bits) => BitConverter.Int32BitsToSingle(bits << 16);

        private static ushort U16(ReadOnlySpan<byte> b, int offset) => (ushort)(b[offset] | (b[offset + 1] << 8));

        private static uint U32(ReadOnlySpan<byte> b, int offset) => (uint)(b[offset] | (b[offset + 1] << 8) | (b[offset + 2] << 16) | (b[offset + 3] << 24));

        private static void DecodeF32(ReadOnlySpan<byte> b, Span<float> y)
        {
            y[0] = BitConverter.Int32BitsToSingle((int)U32(b, 0));
        }

        private static void DecodeF16(ReadOnlySpan<byte> b, Span<float> y) => y[0] = HalfToFloat(U16(b, 0));

        private static void DecodeBf16(ReadOnlySpan<byte> b, Span<float> y) => y[0] = Bf16ToFloat(U16(b, 0));

        private static void DecodeF64(ReadOnlySpan<byte> b, Span<float> y)
        {
            ulong bits = (ulong)U32(b, 0) | ((ulong)U32(b, 4) << 32);
            y[0] = (float)BitConverter.UInt64BitsToDouble(bits);
        }

        private static void DecodeI8(ReadOnlySpan<byte> b, Span<float> y) => y[0] = (sbyte)b[0];

        private static void DecodeI16(ReadOnlySpan<byte> b, Span<float> y) => y[0] = (short)U16(b, 0);

        private static void DecodeI32(ReadOnlySpan<byte> b, Span<float> y) => y[0] = (int)U32(b, 0);

        private static void DecodeI64(ReadOnlySpan<byte> b, Span<float> y)
        {
            long v = (long)((ulong)U32(b, 0) | ((ulong)U32(b, 4) << 32));
            y[0] = v;
        }

        private static void DecodeQ4_0(ReadOnlySpan<byte> b, Span<float> y)
        {
            float d = HalfToFloat(U16(b, 0));
            for (int j = 0; j < 16; j++)
            {
                int x0 = (b[2 + j] & 0x0F) - 8;
                int x1 = (b[2 + j] >> 4) - 8;
                y[j] = x0 * d;
                y[j + 16] = x1 * d;
            }
        }

        private static void DecodeQ4_1(ReadOnlySpan<byte> b, Span<float> y)
        {
            float d = HalfToFloat(U16(b, 0));
            float m = HalfToFloat(U16(b, 2));
            for (int j = 0; j < 16; j++)
            {
                y[j] = (b[4 + j] & 0x0F) * d + m;
                y[j + 16] = (b[4 + j] >> 4) * d + m;
            }
        }

        private static void DecodeQ5_0(ReadOnlySpan<byte> b, Span<float> y)
        {
            float d = HalfToFloat(U16(b, 0));
            uint qh = U32(b, 2);
            for (int j = 0; j < 16; j++)
            {
                int h0 = (int)((qh >> j) & 1) << 4;
                int h1 = (int)((qh >> (j + 16)) & 1) << 4;
                y[j] = (((b[6 + j] & 0x0F) | h0) - 16) * d;
                y[j + 16] = (((b[6 + j] >> 4) | h1) - 16) * d;
            }
        }

        private static void DecodeQ5_1(ReadOnlySpan<byte> b, Span<float> y)
        {
            float d = HalfToFloat(U16(b, 0));
            float m = HalfToFloat(U16(b, 2));
            uint qh = U32(b, 4);
            for (int j = 0; j < 16; j++)
            {
                int h0 = (int)((qh >> j) & 1) << 4;
                int h1 = (int)((qh >> (j + 16)) & 1) << 4;
                y[j] = ((b[8 + j] & 0x0F) | h0) * d + m;
                y[j + 16] = ((b[8 + j] >> 4) | h1) * d + m;
            }
        }

        private static void DecodeQ8_0(ReadOnlySpan<byte> b, Span<float> y)
        {
            float d = HalfToFloat(U16(b, 0));
            for (int j = 0; j < 32; j++) y[j] = (sbyte)b[2 + j] * d;
        }

        private static void DecodeQ8_1(ReadOnlySpan<byte> b, Span<float> y)
        {
            float d = HalfToFloat(U16(b, 0));
            for (int j = 0; j < 32; j++) y[j] = (sbyte)b[4 + j] * d;
        }

        private static void DecodeQ2K(ReadOnlySpan<byte> b, Span<float> y)
        {
            const int scalesOffset = 0, qsOffset = 16, dOffset = 80, dminOffset = 82;
            float d = HalfToFloat(U16(b, dOffset));
            float min = HalfToFloat(U16(b, dminOffset));
            int is_ = 0;
            for (int n = 0; n < 256; n += 128)
            {
                int q = qsOffset + (n / 128) * 32;
                int shift = 0;
                for (int j = 0; j < 4; j++)
                {
                    byte sc = b[scalesOffset + is_++];
                    float dl = d * (sc & 0x0F);
                    float ml = min * (sc >> 4);
                    int yBase = n + j * 32;
                    for (int l = 0; l < 16; l++) y[yBase + l] = dl * ((b[q + l] >> shift) & 3) - ml;
                    sc = b[scalesOffset + is_++];
                    dl = d * (sc & 0x0F);
                    ml = min * (sc >> 4);
                    for (int l = 0; l < 16; l++) y[yBase + 16 + l] = dl * ((b[q + 16 + l] >> shift) & 3) - ml;
                    shift += 2;
                }
            }
        }

        private static void DecodeQ3K(ReadOnlySpan<byte> b, Span<float> y)
        {
            const int hmOffset = 0, qsOffset = 32, scalesOffset = 96, dOffset = 108;
            float d = HalfToFloat(U16(b, dOffset));

            uint a0 = U32(b, scalesOffset);
            uint a1 = U32(b, scalesOffset + 4);
            uint tmp = U32(b, scalesOffset + 8);
            const uint mask1 = 0x03030303, mask2 = 0x0f0f0f0f;
            uint aux0 = (a0 & mask2) | (((tmp >> 0) & mask1) << 4);
            uint aux1 = (a1 & mask2) | (((tmp >> 2) & mask1) << 4);
            uint aux2 = ((a0 >> 4) & mask2) | (((tmp >> 4) & mask1) << 4);
            uint aux3 = ((a1 >> 4) & mask2) | (((tmp >> 6) & mask1) << 4);

            Span<int> scales = stackalloc int[16];
            FillScales(aux0, scales, 0);
            FillScales(aux1, scales, 4);
            FillScales(aux2, scales, 8);
            FillScales(aux3, scales, 12);

            int is_ = 0;
            uint m = 1;
            for (int n = 0; n < 256; n += 128)
            {
                int q = qsOffset + (n / 128) * 32;
                int hm = hmOffset + (n / 128) * 32;
                int shift = 0;
                for (int j = 0; j < 4; j++)
                {
                    int yBase = n + j * 32;
                    float dl = d * (scales[is_++] - 32);
                    for (int l = 0; l < 16; l++)
                        y[yBase + l] = dl * (((b[q + l] >> shift) & 3) - ((b[hm + l] & m) != 0 ? 0 : 4));
                    dl = d * (scales[is_++] - 32);
                    for (int l = 0; l < 16; l++)
                        y[yBase + 16 + l] = dl * (((b[q + 16 + l] >> shift) & 3) - ((b[hm + 16 + l] & m) != 0 ? 0 : 4));
                    shift += 2;
                    m <<= 1;
                }
            }
        }

        private static void FillScales(uint packed, Span<int> scales, int offset)
        {
            scales[offset + 0] = (sbyte)(packed & 0xFF);
            scales[offset + 1] = (sbyte)((packed >> 8) & 0xFF);
            scales[offset + 2] = (sbyte)((packed >> 16) & 0xFF);
            scales[offset + 3] = (sbyte)((packed >> 24) & 0xFF);
        }

        private static void GetScaleMinK4(ReadOnlySpan<byte> q, int j, out int sc, out int m)
        {
            if (j < 4)
            {
                sc = q[j] & 63;
                m = q[j + 4] & 63;
            }
            else
            {
                sc = (q[j + 4] & 0xF) | ((q[j - 4] >> 6) << 4);
                m = (q[j + 4] >> 4) | ((q[j] >> 6) << 4);
            }
        }

        private static void DecodeQ4K(ReadOnlySpan<byte> b, Span<float> y)
        {
            const int dOffset = 0, dminOffset = 2, scalesOffset = 4, qsOffset = 16;
            float d = HalfToFloat(U16(b, dOffset));
            float min = HalfToFloat(U16(b, dminOffset));
            int is_ = 0;
            for (int j = 0; j < 256; j += 64)
            {
                int q = qsOffset + (j / 64) * 32;
                GetScaleMinK4(b.Slice(scalesOffset), is_ + 0, out int sc, out int m);
                float d1 = d * sc, m1 = min * m;
                GetScaleMinK4(b.Slice(scalesOffset), is_ + 1, out sc, out m);
                float d2 = d * sc, m2 = min * m;
                for (int l = 0; l < 32; l++) y[j + l] = d1 * (b[q + l] & 0xF) - m1;
                for (int l = 0; l < 32; l++) y[j + 32 + l] = d2 * (b[q + l] >> 4) - m2;
                is_ += 2;
            }
        }

        private static void DecodeQ5K(ReadOnlySpan<byte> b, Span<float> y)
        {
            const int dOffset = 0, dminOffset = 2, scalesOffset = 4, qhOffset = 16, qsOffset = 48;
            float d = HalfToFloat(U16(b, dOffset));
            float min = HalfToFloat(U16(b, dminOffset));
            int is_ = 0;
            uint u1 = 1, u2 = 2;
            for (int j = 0; j < 256; j += 64)
            {
                int q = qsOffset + (j / 64) * 32;
                int qh = qhOffset + (j / 64) * 32;
                GetScaleMinK4(b.Slice(scalesOffset), is_ + 0, out int sc, out int m);
                float d1 = d * sc, m1 = min * m;
                GetScaleMinK4(b.Slice(scalesOffset), is_ + 1, out sc, out m);
                float d2 = d * sc, m2 = min * m;
                for (int l = 0; l < 32; l++)
                    y[j + l] = d1 * ((b[q + l] & 0xF) + ((b[qh + l] & u1) != 0 ? 16 : 0)) - m1;
                for (int l = 0; l < 32; l++)
                    y[j + 32 + l] = d2 * ((b[q + l] >> 4) + ((b[qh + l] & u2) != 0 ? 16 : 0)) - m2;
                is_ += 2;
                u1 <<= 2;
                u2 <<= 2;
            }
        }

        private static void DecodeQ6K(ReadOnlySpan<byte> b, Span<float> y)
        {
            const int qlOffset = 0, qhOffset = 128, scOffset = 192, dOffset = 208;
            float d = HalfToFloat(U16(b, dOffset));
            for (int n = 0; n < 256; n += 128)
            {
                int ql = qlOffset + (n / 128) * 64;
                int qh = qhOffset + (n / 128) * 32;
                int sc = scOffset + (n / 128) * 8;
                for (int l = 0; l < 32; l++)
                {
                    int is_ = l / 16;
                    int q1 = (b[ql + l] & 0xF) | (((b[qh + l] >> 0) & 3) << 4);
                    int q2 = (b[ql + l + 32] & 0xF) | (((b[qh + l] >> 2) & 3) << 4);
                    int q3 = (b[ql + l] >> 4) | (((b[qh + l] >> 4) & 3) << 4);
                    int q4 = (b[ql + l + 32] >> 4) | (((b[qh + l] >> 6) & 3) << 4);
                    y[n + l + 0] = d * (sbyte)b[sc + is_ + 0] * (q1 - 32);
                    y[n + l + 32] = d * (sbyte)b[sc + is_ + 2] * (q2 - 32);
                    y[n + l + 64] = d * (sbyte)b[sc + is_ + 4] * (q3 - 32);
                    y[n + l + 96] = d * (sbyte)b[sc + is_ + 6] * (q4 - 32);
                }
            }
        }

        private static void DecodeQ8K(ReadOnlySpan<byte> b, Span<float> y)
        {
            float d = BitConverter.Int32BitsToSingle((int)U32(b, 0));
            for (int j = 0; j < 256; j++) y[j] = d * (sbyte)b[4 + j];
        }
    }
}
