using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Threading.Tasks;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Reasoning.Training
{
    /// <summary>
    /// Reference fp64 math for the C10 backward pass. Each function mirrors the inference formula but
    /// accumulates in double so finite-difference checks are meaningful. Not optimized; callers may
    /// later replace these with blocked fp32 kernels after the gradient check passes.
    /// </summary>
    internal static class TrainingMath
    {
        /// <summary>Forward RMSNorm over one token: y = x * inv * gain.</summary>
        public static double RmsNorm(ReadOnlySpan<double> x, ReadOnlySpan<float> gain, double epsilon, Span<double> y)
        {
            if (x.Length != gain.Length || y.Length < x.Length) throw new ArgumentException("RMSNorm shape mismatch.");
            double sum = 0;
            for (int i = 0; i < x.Length; i++) sum += x[i] * x[i];
            double inv = 1.0 / Math.Sqrt(sum / x.Length + epsilon);
            for (int i = 0; i < x.Length; i++) y[i] = x[i] * inv * gain[i];
            return inv;
        }

        /// <summary>Backward RMSNorm for one token.</summary>
        public static void RmsNormBackward(ReadOnlySpan<double> x, ReadOnlySpan<float> gain, ReadOnlySpan<double> dy, double epsilon,
            Span<double> dx, Span<double> dGain)
        {
            if (x.Length != gain.Length || x.Length != dy.Length || dx.Length < x.Length) throw new ArgumentException("RMSNorm shape mismatch.");
            if (!dGain.IsEmpty && dGain.Length < x.Length) throw new ArgumentException("RMSNorm gain gradient is too short.");
            double sumSquares = 0, sum = 0;
            for (int i = 0; i < x.Length; i++) sumSquares += x[i] * x[i];
            double inv = 1.0 / Math.Sqrt(sumSquares / x.Length + epsilon);
            for (int i = 0; i < x.Length; i++) sum += gain[i] * x[i] * dy[i];
            double correction = inv * inv * inv * sum / x.Length;
            for (int i = 0; i < x.Length; i++)
            {
                dx[i] = inv * gain[i] * dy[i] - correction * x[i];
                if (!dGain.IsEmpty) dGain[i] = dy[i] * x[i] * inv;
            }
        }

        /// <summary>Applies or inverts RoPE for one position in place. cos/sin hold one value per rotated pair.</summary>
        public static void Rope(Span<double> vector, int heads, int headDim, int rotaryDims, ReadOnlySpan<double> cos,
            ReadOnlySpan<double> sin, bool inverse)
        {
            int pairs = rotaryDims / 2;
            if (cos.Length != pairs || sin.Length != pairs) throw new ArgumentException("RoPE table length must equal rotary pairs.");
            for (int head = 0; head < heads; head++)
            {
                int offset = head * headDim;
                for (int i = 0; i < pairs; i++)
                {
                    double c = cos[i], s = sin[i];
                    double a = vector[offset + i], b = vector[offset + i + pairs];
                    if (inverse)
                    {
                        vector[offset + i] = a * c + b * s;
                        vector[offset + i + pairs] = -a * s + b * c;
                    }
                    else
                    {
                        vector[offset + i] = a * c - b * s;
                        vector[offset + i + pairs] = a * s + b * c;
                    }
                }
            }
        }

        /// <summary>Causal grouped-query attention for a whole sequence.</summary>
        public static void AttentionForward(ReadOnlySpan<double> q, ReadOnlySpan<double> k, ReadOnlySpan<double> v,
            int tokens, int heads, int kvHeads, int headDim, Span<double> context)
        {
            int group = heads / kvHeads;
            int hidden = heads * headDim;
            int kvWidth = kvHeads * headDim;
            if (q.Length != tokens * hidden || k.Length != tokens * kvWidth || v.Length != tokens * kvWidth ||
                context.Length < tokens * hidden)
                throw new ArgumentException("Attention shape mismatch.");
            double scale = 1.0 / Math.Sqrt(headDim);
            var scores = new double[tokens];
            for (int p = 0; p < tokens; p++)
            {
                for (int head = 0; head < heads; head++)
                {
                    int kvHead = head / group;
                    int qBase = p * hidden + head * headDim;
                    double max = double.NegativeInfinity;
                    for (int j = 0; j <= p; j++)
                    {
                        int kBase = j * kvWidth + kvHead * headDim;
                        double sum = 0;
                        for (int d = 0; d < headDim; d++) sum += q[qBase + d] * k[kBase + d];
                        scores[j] = sum * scale;
                        if (scores[j] > max) max = scores[j];
                    }
                    double total = 0;
                    for (int j = 0; j <= p; j++)
                    {
                        scores[j] = Math.Exp(scores[j] - max);
                        total += scores[j];
                    }
                    double inv = 1.0 / total;
                    int outBase = p * hidden + head * headDim;
                    for (int d = 0; d < headDim; d++)
                    {
                        double sum = 0;
                        for (int j = 0; j <= p; j++)
                            sum += scores[j] * v[j * kvWidth + kvHead * headDim + d];
                        context[outBase + d] = sum * inv;
                    }
                }
            }
        }

        /// <summary>Backward causal grouped-query attention. Gradients are overwritten, not accumulated.</summary>
        public static void AttentionBackward(ReadOnlySpan<double> q, ReadOnlySpan<double> k, ReadOnlySpan<double> v,
            int tokens, int heads, int kvHeads, int headDim, ReadOnlySpan<double> dContext,
            Span<double> dQ, Span<double> dK, Span<double> dV)
        {
            int group = heads / kvHeads;
            int hidden = heads * headDim;
            int kvWidth = kvHeads * headDim;
            if (q.Length != tokens * hidden || k.Length != tokens * kvWidth || v.Length != tokens * kvWidth ||
                dContext.Length != tokens * hidden || dQ.Length < tokens * hidden || dK.Length < tokens * kvWidth ||
                dV.Length < tokens * kvWidth)
                throw new ArgumentException("Attention shape mismatch.");
            dQ.Clear();
            dK.Clear();
            dV.Clear();
            double scale = 1.0 / Math.Sqrt(headDim);
            var scores = new double[tokens];
            var dScores = new double[tokens];
            var probabilities = new double[tokens];
            for (int p = 0; p < tokens; p++)
            {
                for (int head = 0; head < heads; head++)
                {
                    int kvHead = head / group;
                    int qBase = p * hidden + head * headDim;
                    double max = double.NegativeInfinity;
                    for (int j = 0; j <= p; j++)
                    {
                        int kBase = j * kvWidth + kvHead * headDim;
                        double sum = 0;
                        for (int d = 0; d < headDim; d++) sum += q[qBase + d] * k[kBase + d];
                        scores[j] = sum * scale;
                        if (scores[j] > max) max = scores[j];
                    }
                    double total = 0;
                    for (int j = 0; j <= p; j++)
                    {
                        probabilities[j] = Math.Exp(scores[j] - max);
                        total += probabilities[j];
                    }
                    double inv = 1.0 / total;
                    for (int j = 0; j <= p; j++) probabilities[j] *= inv;

                    double dot = 0;
                    for (int j = 0; j <= p; j++)
                    {
                        int vBase = j * kvWidth + kvHead * headDim;
                        double sum = 0;
                        for (int d = 0; d < headDim; d++)
                            sum += dContext[p * hidden + head * headDim + d] * v[vBase + d];
                        dScores[j] = sum;
                        dot += probabilities[j] * sum;
                    }

                    for (int j = 0; j <= p; j++)
                    {
                        double dScore = probabilities[j] * (dScores[j] - dot);
                        int kBase = j * kvWidth + kvHead * headDim;
                        int vBase = kBase;
                        int dqBase = qBase;
                        for (int d = 0; d < headDim; d++)
                        {
                            dQ[dqBase + d] += dScore * k[kBase + d] * scale;
                            dK[kBase + d] += dScore * q[qBase + d] * scale;
                            dV[vBase + d] += probabilities[j] * dContext[p * hidden + head * headDim + d];
                        }
                    }
                }
            }
        }

        /// <summary>SwiGLU activation: hid = silu(gate) * up.</summary>
        public static void SwiGlu(ReadOnlySpan<double> gate, ReadOnlySpan<double> up, Span<double> hidden)
        {
            if (gate.Length != up.Length || hidden.Length < gate.Length) throw new ArgumentException("SwiGLU shape mismatch.");
            for (int i = 0; i < gate.Length; i++)
            {
                double g = gate[i];
                hidden[i] = g / (1.0 + Math.Exp(-g)) * up[i];
            }
        }

        /// <summary>Backward SwiGLU.</summary>
        public static void SwiGluBackward(ReadOnlySpan<double> gate, ReadOnlySpan<double> up, ReadOnlySpan<double> dHidden,
            Span<double> dGate, Span<double> dUp)
        {
            if (gate.Length != up.Length || gate.Length != dHidden.Length || dGate.Length < gate.Length || dUp.Length < gate.Length)
                throw new ArgumentException("SwiGLU shape mismatch.");
            for (int i = 0; i < gate.Length; i++)
            {
                double g = gate[i];
                double sigmoid = 1.0 / (1.0 + Math.Exp(-g));
                double silu = g * sigmoid;
                double derivative = sigmoid * (1.0 + g * (1.0 - sigmoid));
                dGate[i] = dHidden[i] * up[i] * derivative;
                dUp[i] = dHidden[i] * silu;
            }
        }

        /// <summary>Dense linear forward: y = W x, row-major W.</summary>
        public static void Linear(ReadOnlySpan<double> w, int rows, int cols, ReadOnlySpan<double> x, Span<double> y)
        {
            if (w.Length != rows * cols || x.Length != cols || y.Length < rows) throw new ArgumentException("Linear shape mismatch.");
            for (int r = 0; r < rows; r++)
            {
                double sum = 0;
                int row = r * cols;
                for (int c = 0; c < cols; c++) sum += w[row + c] * x[c];
                y[r] = sum;
            }
        }

        /// <summary>Dense linear backward. dW and dX are overwritten when provided.</summary>
        public static void LinearBackward(ReadOnlySpan<double> w, int rows, int cols, ReadOnlySpan<double> x,
            ReadOnlySpan<double> dy, Span<double> dx, Span<double> dw)
        {
            if (w.Length != rows * cols || x.Length != cols || dy.Length != rows) throw new ArgumentException("Linear shape mismatch.");
            if (!dx.IsEmpty) dx.Slice(0, cols).Clear();
            if (!dw.IsEmpty) dw.Slice(0, rows * cols).Clear();
            for (int r = 0; r < rows; r++)
            {
                int row = r * cols;
                for (int c = 0; c < cols; c++)
                {
                    if (!dx.IsEmpty) dx[c] += w[row + c] * dy[r];
                    if (!dw.IsEmpty) dw[row + c] += dy[r] * x[c];
                }
            }
        }


        /// <summary>Fast AVX2 forward matvec used by the optimized training path.</summary>
        public static void MatVecFast(QMat matrix, ReadOnlySpan<double> x, Span<double> y)
        {
            if (matrix is null) throw new ArgumentNullException(nameof(matrix));
            if (x.Length != matrix.Cols || y.Length < matrix.Rows) throw new ArgumentException("Matvec shape mismatch.");
            if (!Kernels.SimdSupported) { MatVec(matrix, x, y); return; }
            int cols = matrix.Cols, rows = matrix.Rows;
            float[] input = ArrayPool<float>.Shared.Rent(cols);
            for (int c = 0; c < cols; c++) input[c] = (float)x[c];
            if (rows >= 512)
            {
                double[] buffer = ArrayPool<double>.Shared.Rent(rows);
                Parallel.For(0, rows, r =>
                    buffer[r] = Kernels.DotRowAvx2(matrix.Row(r), matrix.RowScales(r), input.AsSpan(0, cols)));
                buffer.AsSpan(0, rows).CopyTo(y);
                ArrayPool<double>.Shared.Return(buffer);
            }
            else
            {
                for (int r = 0; r < rows; r++)
                    y[r] = Kernels.DotRowAvx2(matrix.Row(r), matrix.RowScales(r), input.AsSpan(0, cols));
            }
            ArrayPool<float>.Shared.Return(input);
        }

        /// <summary>Fast AVX2 transpose matvec used by the optimized training path.</summary>
        public static void MatVecTransposeFast(QMat matrix, ReadOnlySpan<double> dy, Span<double> dx)
        {
            if (matrix is null) throw new ArgumentNullException(nameof(matrix));
            if (dy.Length != matrix.Rows || dx.Length < matrix.Cols) throw new ArgumentException("Matvec transpose shape mismatch.");
            if (!Kernels.SimdSupported) { MatVecTranspose(matrix, dy, dx); return; }
            int cols = matrix.Cols, rows = matrix.Rows;
            int blocks = Math.Min(Environment.ProcessorCount, Math.Max(1, rows / 64));
            float[] gradient = ArrayPool<float>.Shared.Rent(rows);
            for (int r = 0; r < rows; r++) gradient[r] = (float)dy[r];
            float[][] partials = new float[blocks][];
            Parallel.For(0, blocks, b =>
            {
                float[] local = ArrayPool<float>.Shared.Rent(cols);
                Array.Clear(local, 0, cols);
                int r0 = (int)((long)rows * b / blocks);
                int r1 = (int)((long)rows * (b + 1) / blocks);
                for (int r = r0; r < r1; r++)
                {
                    float g = gradient[r];
                    if (g == 0f) continue;
                    ReadOnlySpan<sbyte> row = matrix.Row(r);
                    ReadOnlySpan<float> scales = matrix.RowScales(r);
                    ref byte wb = ref Unsafe.As<sbyte, byte>(ref MemoryMarshal.GetReference(row));
                    for (int group = 0; group < matrix.Groups; group++)
                    {
                        Vector256<float> factor = Vector256.Create(g * scales[group]);
                        int c0 = group * QMat.GroupSize;
                        for (int offset = 0; offset < QMat.GroupSize; offset += 8)
                        {
                            Vector256<float> w = Kernels.WidenInt8(ref Unsafe.Add(ref wb, (nuint)(c0 + offset)));
                            ref float target = ref local[c0 + offset];
                            Vector256<float> acc = Vector256.LoadUnsafe(ref target);
                            Vector256.StoreUnsafe(Fma.MultiplyAdd(w, factor, acc), ref target);
                        }
                    }
                }
                partials[b] = local;
            });
            for (int b = 0; b < blocks; b++)
            {
                float[] local = partials[b];
                for (int c = 0; c < cols; c++) dx[c] += local[c];
                ArrayPool<float>.Shared.Return(local);
            }
            ArrayPool<float>.Shared.Return(gradient);
        }

        /// <summary>y = W x for runtime int8 group-quantized weights.</summary>
        public static void MatVec(QMat matrix, ReadOnlySpan<double> x, Span<double> y)
        {
            if (matrix is null) throw new ArgumentNullException(nameof(matrix));
            if (x.Length != matrix.Cols || y.Length < matrix.Rows) throw new ArgumentException("Matvec shape mismatch.");
            if (matrix.Rows >= 512 && matrix.Cols >= 512)
            {
                double[] buffer = ArrayPool<double>.Shared.Rent(matrix.Rows);
                double[] input = x.ToArray();
                try
                {
                    Parallel.For(0, matrix.Rows, r =>
                    {
                        ReadOnlySpan<sbyte> row = matrix.Row(r);
                        ReadOnlySpan<float> scales = matrix.RowScales(r);
                        double sum = 0;
                        for (int c = 0; c < row.Length; c++)
                            sum += row[c] * (double)scales[c / QMat.GroupSize] * input[c];
                        buffer[r] = sum;
                    });
                    buffer.AsSpan(0, matrix.Rows).CopyTo(y);
                }
                finally
                {
                    ArrayPool<double>.Shared.Return(buffer);
                }
                return;
            }
            for (int r = 0; r < matrix.Rows; r++)
            {
                ReadOnlySpan<sbyte> row = matrix.Row(r);
                ReadOnlySpan<float> scales = matrix.RowScales(r);
                double sum = 0;
                for (int c = 0; c < row.Length; c++)
                    sum += row[c] * (double)scales[c / QMat.GroupSize] * x[c];
                y[r] = sum;
            }
        }

        /// <summary>dx += W^T dy for runtime int8 group-quantized weights.</summary>
        public static void MatVecTranspose(QMat matrix, ReadOnlySpan<double> dy, Span<double> dx)
        {
            if (matrix is null) throw new ArgumentNullException(nameof(matrix));
            if (dy.Length != matrix.Rows || dx.Length < matrix.Cols) throw new ArgumentException("Matvec transpose shape mismatch.");
            if (matrix.Rows >= 512 && matrix.Cols >= 512)
            {
                double[] output = dx.ToArray();
                double[] gradient = dy.ToArray();
                Parallel.For(0, matrix.Cols, c =>
                {
                    double sum = output[c];
                    for (int r = 0; r < matrix.Rows; r++)
                    {
                        double scale = gradient[r];
                        if (scale == 0) continue;
                        sum += matrix.Row(r)[c] * (double)matrix.RowScales(r)[c / QMat.GroupSize] * scale;
                    }
                    output[c] = sum;
                });
                output.AsSpan(0, matrix.Cols).CopyTo(dx);
                return;
            }
            for (int r = 0; r < matrix.Rows; r++)
            {
                ReadOnlySpan<sbyte> row = matrix.Row(r);
                ReadOnlySpan<float> scales = matrix.RowScales(r);
                double scale = dy[r];
                if (scale == 0) continue;
                for (int c = 0; c < row.Length; c++)
                    dx[c] += row[c] * (double)scales[c / QMat.GroupSize] * scale;
            }
        }

        /// <summary>Dot of one embedding row with a vector, used for the tied LM head.</summary>
        public static double EmbeddingDot(QMat embedding, int row, ReadOnlySpan<double> x)
        {
            if (embedding is null) throw new ArgumentNullException(nameof(embedding));
            if ((uint)row >= (uint)embedding.Rows || x.Length != embedding.Cols) throw new ArgumentException("Embedding shape mismatch.");
            ReadOnlySpan<sbyte> weights = embedding.Row(row);
            ReadOnlySpan<float> scales = embedding.RowScales(row);
            double sum = 0;
            for (int c = 0; c < weights.Length; c++)
                sum += weights[c] * (double)scales[c / QMat.GroupSize] * x[c];
            return sum;
        }
    }
}
