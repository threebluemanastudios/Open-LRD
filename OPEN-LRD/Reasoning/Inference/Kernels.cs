using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Threading.Tasks;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>Matvec implementation selector.</summary>
    public enum MatVecKernel
    {
        /// <summary>Plain loops. Reference for tests.</summary>
        Scalar,
        /// <summary>AVX2/FMA, single thread.</summary>
        Avx2Serial,
        /// <summary>AVX2/FMA, row blocks in parallel through a <see cref="MatVecEngine"/>.</summary>
        Avx2Parallel,
    }

    /// <summary>
    /// int8 matrix-vector kernels with group scales (D22, group size QMat.GroupSize). Each group is reduced in a fixed order, and the group
    /// sums are combined in group order, so results do not change with thread count or batch size.
    /// </summary>
    public static class Kernels
    {
        /// <summary>True when the AVX2 and FMA kernels can run on this machine.</summary>
        public static bool SimdSupported => Avx2.IsSupported && Fma.IsSupported;

        /// <summary>Scalar reference: y[r] = sum_g Scale[r,g] * sum_{c in g} W[r,c] * x[c].</summary>
        /// <param name="m">Weight matrix.</param>
        /// <param name="x">Input, length m.Cols.</param>
        /// <param name="y">Output, length at least m.Rows.</param>
        public static void MatVecScalar(QMat m, ReadOnlySpan<float> x, Span<float> y)
        {
            CheckShape(m, x, y);
            int g0 = QMat.GroupSize;
            for (int r = 0; r < m.Rows; r++)
            {
                ReadOnlySpan<sbyte> row = m.Row(r);
                ReadOnlySpan<float> sc = m.RowScales(r);
                float total = 0f;
                for (int g = 0; g < m.Groups; g++)
                {
                    float acc = 0f;
                    for (int c = g * g0; c < (g + 1) * g0; c++) acc += row[c] * x[c];
                    total += acc * sc[g];
                }
                y[r] = total;
            }
        }

        /// <summary>AVX2/FMA matvec on the calling thread.</summary>
        /// <param name="m">Weight matrix.</param>
        /// <param name="x">Input, length m.Cols.</param>
        /// <param name="y">Output, length at least m.Rows.</param>
        public static void MatVecAvx2(QMat m, ReadOnlySpan<float> x, Span<float> y)
        {
            CheckShape(m, x, y);
            RequireSimd();
            for (int r = 0; r < m.Rows; r++)
            {
                y[r] = DotRowAvx2(m.Row(r), m.RowScales(r), x);
            }
        }

        /// <summary>
        /// Batched matvec: Y[b] = m * X[b] for each of <paramref name="batch"/> inputs stored contiguously.
        /// Rows are the outer loop, so each int8 row is read once and reused from cache for every input.
        /// Each output uses <see cref="DotRowAvx2"/>, so a batch of B gives the same bits as B single matvecs.
        /// </summary>
        /// <param name="m">Weight matrix.</param>
        /// <param name="x">Inputs, batch * m.Cols values, row-major.</param>
        /// <param name="batch">Number of inputs, positive.</param>
        /// <param name="y">Outputs, batch * m.Rows values, row-major.</param>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public static void MatMat(QMat m, ReadOnlySpan<float> x, int batch, Span<float> y)
        {
            CheckBatch(m, x, batch, y);
            RequireSimd();
            int cols = m.Cols, rows = m.Rows;
            for (int r = 0; r < rows; r++)
            {
                ReadOnlySpan<sbyte> row = m.Row(r);
                ReadOnlySpan<float> sc = m.RowScales(r);
                for (int b0 = 0; b0 < batch; b0 += 4)
                {
                    int last = batch - 1;
                    DotRowAvx2Group4(row, sc,
                        x.Slice(Math.Min(b0, last) * cols, cols), x.Slice(Math.Min(b0 + 1, last) * cols, cols),
                        x.Slice(Math.Min(b0 + 2, last) * cols, cols), x.Slice(Math.Min(b0 + 3, last) * cols, cols),
                        out float s0, out float s1, out float s2, out float s3);
                    y[b0 * rows + r] = s0;
                    if (b0 + 1 < batch) y[(b0 + 1) * rows + r] = s1;
                    if (b0 + 2 < batch) y[(b0 + 2) * rows + r] = s2;
                    if (b0 + 3 < batch) y[(b0 + 3) * rows + r] = s3;
                }
            }
        }

        internal static void CheckBatch(QMat m, ReadOnlySpan<float> x, int batch, Span<float> y)
        {
            if (m is null) throw new ArgumentNullException(nameof(m));
            if (batch < 1) throw new ArgumentOutOfRangeException(nameof(batch));
            if (x.Length != batch * m.Cols) throw new ArgumentException("Input length must be batch * Cols.", nameof(x));
            if (y.Length < batch * m.Rows) throw new ArgumentException("Output too short.", nameof(y));
        }

        /// <summary>
        /// Dot product of one int8 row with a float vector, using group scales. Each group runs two independent
        /// accumulator chains (even and odd 8-column steps), which hides FMA latency. The group sum is scaled as a
        /// vector and added into one row total, so there is one horizontal reduction per row. The order is fixed by
        /// the column count, so the result does not depend on thread count or batch size.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
        internal static float DotRowAvx2(ReadOnlySpan<sbyte> row, ReadOnlySpan<float> scales, ReadOnlySpan<float> x)
        {
            int groups = row.Length / QMat.GroupSize;
            ref byte wb = ref Unsafe.As<sbyte, byte>(ref MemoryMarshal.GetReference(row));
            ref float xr = ref MemoryMarshal.GetReference(x);
            if (Avx512F.IsSupported)
            {
                Vector512<float> total = Vector512<float>.Zero;
                for (int g = 0; g < groups; g++)
                {
                    Vector512<float> a0 = Vector512<float>.Zero, a1 = a0;
                    int end = (g + 1) * QMat.GroupSize;
                    for (int c = g * QMat.GroupSize; c < end; c += 32)
                    {
                        a0 = Avx512F.FusedMultiplyAdd(WidenInt8x16(ref Unsafe.Add(ref wb, (nuint)c)),
                            Vector512.LoadUnsafe(ref xr, (nuint)c), a0);
                        a1 = Avx512F.FusedMultiplyAdd(WidenInt8x16(ref Unsafe.Add(ref wb, (nuint)(c + 16))),
                            Vector512.LoadUnsafe(ref xr, (nuint)(c + 16)), a1);
                    }
                    total = Avx512F.FusedMultiplyAdd(a0 + a1, Vector512.Create(scales[g]), total);
                }
                return Vector512.Sum(total);
            }
            Vector256<float> total256 = Vector256<float>.Zero;
            for (int g = 0; g < groups; g++)
            {
                Vector256<float> a0 = Vector256<float>.Zero, a1 = a0;
                int end = (g + 1) * QMat.GroupSize;
                for (int c = g * QMat.GroupSize; c < end; c += 16)
                {
                    // 8 int8 weights per half: one 64-bit load, widen to int32, then to float.
                    Vector256<float> w0 = WidenInt8(ref Unsafe.Add(ref wb, (nuint)c));
                    Vector256<float> w1 = WidenInt8(ref Unsafe.Add(ref wb, (nuint)(c + 8)));
                    a0 = Fma.MultiplyAdd(w0, Vector256.LoadUnsafe(ref xr, (nuint)c), a0);
                    a1 = Fma.MultiplyAdd(w1, Vector256.LoadUnsafe(ref xr, (nuint)(c + 8)), a1);
                }
                total256 = Fma.MultiplyAdd(a0 + a1, Vector256.Create(scales[g]), total256);
            }
            return HorizontalSum(total256);
        }

        /// <summary>
        /// Four dot products of one int8 row with four inputs, using group scales. The row is widened once per
        /// 8-column step and fed to four output accumulators, each with the same two-chain order as
        /// <see cref="DotRowAvx2"/>. Each result has the same bits as a single call.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
        internal static void DotRowAvx2Group4(ReadOnlySpan<sbyte> row, ReadOnlySpan<float> scales,
            ReadOnlySpan<float> x0, ReadOnlySpan<float> x1, ReadOnlySpan<float> x2, ReadOnlySpan<float> x3,
            out float s0, out float s1, out float s2, out float s3)
        {
            int groups = row.Length / QMat.GroupSize;
            ref byte wb = ref Unsafe.As<sbyte, byte>(ref MemoryMarshal.GetReference(row));
            ref float r0 = ref MemoryMarshal.GetReference(x0);
            ref float r1 = ref MemoryMarshal.GetReference(x1);
            ref float r2 = ref MemoryMarshal.GetReference(x2);
            ref float r3 = ref MemoryMarshal.GetReference(x3);
            if (Avx512F.IsSupported)
            {
                Vector512<float> u0 = Vector512<float>.Zero, u1 = u0, u2 = u0, u3 = u0;
                for (int g = 0; g < groups; g++)
                {
                    Vector512<float> a0 = Vector512<float>.Zero, a1 = a0, a2 = a0, a3 = a0;
                    Vector512<float> b0 = a0, b1 = a0, b2 = a0, b3 = a0;
                    int end = (g + 1) * QMat.GroupSize;
                    for (int c = g * QMat.GroupSize; c < end; c += 32)
                    {
                        Vector512<float> w0 = WidenInt8x16(ref Unsafe.Add(ref wb, (nuint)c));
                        Vector512<float> w1 = WidenInt8x16(ref Unsafe.Add(ref wb, (nuint)(c + 16)));
                        a0 = Avx512F.FusedMultiplyAdd(w0, Vector512.LoadUnsafe(ref r0, (nuint)c), a0);
                        a1 = Avx512F.FusedMultiplyAdd(w0, Vector512.LoadUnsafe(ref r1, (nuint)c), a1);
                        a2 = Avx512F.FusedMultiplyAdd(w0, Vector512.LoadUnsafe(ref r2, (nuint)c), a2);
                        a3 = Avx512F.FusedMultiplyAdd(w0, Vector512.LoadUnsafe(ref r3, (nuint)c), a3);
                        b0 = Avx512F.FusedMultiplyAdd(w1, Vector512.LoadUnsafe(ref r0, (nuint)(c + 16)), b0);
                        b1 = Avx512F.FusedMultiplyAdd(w1, Vector512.LoadUnsafe(ref r1, (nuint)(c + 16)), b1);
                        b2 = Avx512F.FusedMultiplyAdd(w1, Vector512.LoadUnsafe(ref r2, (nuint)(c + 16)), b2);
                        b3 = Avx512F.FusedMultiplyAdd(w1, Vector512.LoadUnsafe(ref r3, (nuint)(c + 16)), b3);
                    }
                    Vector512<float> sc = Vector512.Create(scales[g]);
                    u0 = Avx512F.FusedMultiplyAdd(a0 + b0, sc, u0);
                    u1 = Avx512F.FusedMultiplyAdd(a1 + b1, sc, u1);
                    u2 = Avx512F.FusedMultiplyAdd(a2 + b2, sc, u2);
                    u3 = Avx512F.FusedMultiplyAdd(a3 + b3, sc, u3);
                }
                s0 = Vector512.Sum(u0); s1 = Vector512.Sum(u1); s2 = Vector512.Sum(u2); s3 = Vector512.Sum(u3);
                return;
            }
            Vector256<float> t0 = Vector256<float>.Zero, t1 = t0, t2 = t0, t3 = t0;
            for (int g = 0; g < groups; g++)
            {
                Vector256<float> a0 = Vector256<float>.Zero, a1 = a0, a2 = a0, a3 = a0;
                Vector256<float> b0 = a0, b1 = a0, b2 = a0, b3 = a0;
                int end = (g + 1) * QMat.GroupSize;
                for (int c = g * QMat.GroupSize; c < end; c += 16)
                {
                    Vector256<float> w0 = WidenInt8(ref Unsafe.Add(ref wb, (nuint)c));
                    Vector256<float> w1 = WidenInt8(ref Unsafe.Add(ref wb, (nuint)(c + 8)));
                    a0 = Fma.MultiplyAdd(w0, Vector256.LoadUnsafe(ref r0, (nuint)c), a0);
                    a1 = Fma.MultiplyAdd(w0, Vector256.LoadUnsafe(ref r1, (nuint)c), a1);
                    a2 = Fma.MultiplyAdd(w0, Vector256.LoadUnsafe(ref r2, (nuint)c), a2);
                    a3 = Fma.MultiplyAdd(w0, Vector256.LoadUnsafe(ref r3, (nuint)c), a3);
                    b0 = Fma.MultiplyAdd(w1, Vector256.LoadUnsafe(ref r0, (nuint)(c + 8)), b0);
                    b1 = Fma.MultiplyAdd(w1, Vector256.LoadUnsafe(ref r1, (nuint)(c + 8)), b1);
                    b2 = Fma.MultiplyAdd(w1, Vector256.LoadUnsafe(ref r2, (nuint)(c + 8)), b2);
                    b3 = Fma.MultiplyAdd(w1, Vector256.LoadUnsafe(ref r3, (nuint)(c + 8)), b3);
                }
                Vector256<float> sc = Vector256.Create(scales[g]);
                t0 = Fma.MultiplyAdd(a0 + b0, sc, t0);
                t1 = Fma.MultiplyAdd(a1 + b1, sc, t1);
                t2 = Fma.MultiplyAdd(a2 + b2, sc, t2);
                t3 = Fma.MultiplyAdd(a3 + b3, sc, t3);
            }
            s0 = HorizontalSum(t0); s1 = HorizontalSum(t1); s2 = HorizontalSum(t2); s3 = HorizontalSum(t3);
        }

        /// <summary>Widens 16 int8 values at <paramref name="p"/> to 16 floats.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector512<float> WidenInt8x16(ref byte p)
        {
            Vector128<sbyte> b16 = Vector128.LoadUnsafe(ref Unsafe.As<byte, sbyte>(ref p));
            return Avx512F.ConvertToVector512Single(Avx512F.ConvertToVector512Int32(b16));
        }

        /// <summary>Widens 8 int8 values at <paramref name="p"/> to 8 floats.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<float> WidenInt8(ref byte p)
        {
            long packed = Unsafe.ReadUnaligned<long>(ref p);
            Vector128<sbyte> b8 = Vector128.CreateScalarUnsafe(packed).AsSByte();
            return Avx.ConvertToVector256Single(Avx2.ConvertToVector256Int32(b8));
        }

        private static float HorizontalSum(Vector256<float> v)
        {
            Vector128<float> s = Sse.Add(v.GetLower(), v.GetUpper());
            s = Sse.Add(s, Sse.MoveHighToLow(s, s));
            s = Sse.Add(s, Sse.Shuffle(s, s, 0x55));
            return s.ToScalar();
        }

        internal static void CheckShape(QMat m, ReadOnlySpan<float> x, Span<float> y)
        {
            if (m is null) throw new ArgumentNullException(nameof(m));
            if (m.Cols % QMat.GroupSize != 0) throw new ArgumentException($"Column count must be a multiple of {QMat.GroupSize}.", nameof(m));
            if (x.Length != m.Cols) throw new ArgumentException($"Input length must be {m.Cols}.", nameof(x));
            if (y.Length < m.Rows) throw new ArgumentException($"Output length must be at least {m.Rows}.", nameof(y));
        }

        internal static void RequireSimd()
        {
            if (!SimdSupported) throw new PlatformNotSupportedException("AVX2 and FMA are required for this kernel.");
        }
    }

    /// <summary>
    /// Row-parallel AVX2 matvec. Owns its input and output buffers, so a call allocates nothing.
    /// Not reentrant: use one engine per thread of control.
    /// </summary>
    public sealed class MatVecEngine
    {
        /// <summary>Default row-block count: every logical processor.</summary>
        public static int DefaultBlocks => Environment.ProcessorCount;

        private readonly int blocks;
        private readonly Action<int> body;
        private float[] inBuf = Array.Empty<float>();
        private float[] outBuf = Array.Empty<float>();
        private QMat? current;
        private int rows;
        private int blockRows;
        private int batch = 1;

        /// <summary>Creates an engine that splits each matvec into <paramref name="blocks"/> row blocks.</summary>
        /// <param name="blocks">Row blocks per call, positive. Usually the processor count.</param>
        public MatVecEngine(int blocks)
        {
            if (blocks < 1) throw new ArgumentOutOfRangeException(nameof(blocks));
            this.blocks = blocks;
            body = RunBlock;
        }

        /// <summary>Computes y = m * x. The result is bit-identical to <see cref="Kernels.MatVecAvx2"/>.</summary>
        /// <param name="m">Weight matrix.</param>
        /// <param name="x">Input, length m.Cols.</param>
        /// <param name="y">Output, length at least m.Rows.</param>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void Run(QMat m, ReadOnlySpan<float> x, Span<float> y)
        {
            Kernels.CheckShape(m, x, y);
            RunBatch(m, 1, x, y);
        }

        /// <summary>
        /// Batched form: Y[b] = m * X[b] for <paramref name="batch"/> inputs. Row blocks run in parallel, and each
        /// row is read once for all inputs. Output for each input is bit-identical to <see cref="Run"/>.
        /// </summary>
        /// <param name="m">Weight matrix.</param>
        /// <param name="batch">Number of inputs, positive.</param>
        /// <param name="x">Inputs, batch * m.Cols values.</param>
        /// <param name="y">Outputs, batch * m.Rows values.</param>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public void RunBatch(QMat m, int batch, ReadOnlySpan<float> x, Span<float> y)
        {
            Kernels.CheckBatch(m, x, batch, y);
            Kernels.RequireSimd();
            if (inBuf.Length < batch * m.Cols) inBuf = new float[batch * m.Cols];
            if (outBuf.Length < batch * m.Rows) outBuf = new float[batch * m.Rows];
            x.Slice(0, batch * m.Cols).CopyTo(inBuf);
            current = m;
            rows = m.Rows;
            this.batch = batch;
            if (blocks == 1 || rows < 256)
            {
                blockRows = rows;   // one block covers every row
                RunBlock(0);
            }
            else
            {
                blockRows = (rows + blocks - 1) / blocks;
                Parallel.For(0, blocks, body);
            }
            outBuf.AsSpan(0, batch * rows).CopyTo(y);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void RunBlock(int block)
        {
            int r0 = block * blockRows;
            int r1 = Math.Min(rows, r0 + blockRows);
            if (r0 >= r1) return;
            QMat m = current!;
            int cols = m.Cols;
            if (batch == 1)
            {
                // Single-input decode: one dot per row. The four-input kernel would compute the same product
                // four times because every input slot points at the same vector.
                ReadOnlySpan<float> x0 = inBuf.AsSpan(0, cols);
                for (int r = r0; r < r1; r++)
                {
                    outBuf[r] = Kernels.DotRowAvx2(m.Row(r), m.RowScales(r), x0);
                }
                return;
            }
            for (int r = r0; r < r1; r++)
            {
                ReadOnlySpan<sbyte> row = m.Row(r);
                ReadOnlySpan<float> sc = m.RowScales(r);
                for (int b0 = 0; b0 < batch; b0 += 4)
                {
                    int last = batch - 1;
                    ReadOnlySpan<float> x0 = inBuf.AsSpan(Math.Min(b0, last) * cols, cols);
                    ReadOnlySpan<float> x1 = inBuf.AsSpan(Math.Min(b0 + 1, last) * cols, cols);
                    ReadOnlySpan<float> x2 = inBuf.AsSpan(Math.Min(b0 + 2, last) * cols, cols);
                    ReadOnlySpan<float> x3 = inBuf.AsSpan(Math.Min(b0 + 3, last) * cols, cols);
                    Kernels.DotRowAvx2Group4(row, sc, x0, x1, x2, x3, out float s0, out float s1, out float s2, out float s3);
                    outBuf[b0 * rows + r] = s0;
                    if (b0 + 1 < batch) outBuf[(b0 + 1) * rows + r] = s1;
                    if (b0 + 2 < batch) outBuf[(b0 + 2) * rows + r] = s2;
                    if (b0 + 3 < batch) outBuf[(b0 + 3) * rows + r] = s3;
                }
            }
        }
    }
}
