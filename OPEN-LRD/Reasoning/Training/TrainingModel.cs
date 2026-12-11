using System;
using System.Threading.Tasks;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Reasoning.Training
{
    /// <summary>
    /// Reference fp64 forward/backward for C10. The int8 base weights are dequantized row by row and stay frozen;
    /// gradients are produced only for the LoRA factors. Set <c>checkpointed</c> to store only layer-boundary
    /// activations and recompute one layer at a time during backward.
    /// </summary>
    internal sealed class TrainingModel
    {
        private readonly DecoderWeights weights;
        private readonly ModelConfig config;
        private readonly double[] cos;
        private readonly double[] sin;
        private readonly bool checkpointed;
        private readonly bool fast;
        private Cache? cache;

        /// <summary>Creates a model over frozen int8 weights.</summary>
        /// <param name="weights">Int8 weights.</param>
        /// <param name="checkpointed">When true, do not retain per-layer activations between forward and backward.</param>
        /// <param name="fast">Use AVX2 fp32 kernels for the large matvecs and embedding-gradient path.</param>
        public TrainingModel(DecoderWeights weights, bool checkpointed = false, bool fast = false)
        {
            this.weights = weights ?? throw new ArgumentNullException(nameof(weights));
            weights.Config.Validate();
            config = weights.Config;
            this.checkpointed = checkpointed;
            this.fast = fast;
            int pairs = config.EffectiveRotaryDims / 2;
            cos = new double[config.MaxSeq * pairs];
            sin = new double[config.MaxSeq * pairs];
            double attentionFactor = weights.Rope.AttentionFactor;
            for (int position = 0; position < config.MaxSeq; position++)
            {
                for (int i = 0; i < pairs; i++)
                {
                    double inverse = Math.Pow(RopeSpec.Base, -2.0 * i / config.EffectiveRotaryDims);
                    if (weights.Rope.LongFactors is not null) inverse /= weights.Rope.LongFactors[i];
                    double angle = position * inverse;
                    cos[position * pairs + i] = Math.Cos(angle) * attentionFactor;
                    sin[position * pairs + i] = Math.Sin(angle) * attentionFactor;
                }
            }
        }

        /// <summary>Model shape.</summary>
        public ModelConfig Config => config;

        /// <summary>True when layer activations are recomputed during backward.</summary>
        public bool IsCheckpointed => checkpointed;

        /// <summary>
        /// Forward loss for one sequence. <paramref name="targets"/> has the same length as <paramref name="tokens"/>;
        /// a target of -1 is ignored and there must be at least one valid target.
        /// </summary>
        public double Forward(ReadOnlySpan<int> tokens, ReadOnlySpan<int> targets, LoraParameters parameters)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            if (!parameters.Config.Equals(config)) throw new ArgumentException("Adapter shape does not match the model.", nameof(parameters));
            if (tokens.IsEmpty) throw new ArgumentException("Sequence must contain at least one token.", nameof(tokens));
            if (tokens.Length != targets.Length) throw new ArgumentException("Targets must have one entry per token.", nameof(targets));
            int t = tokens.Length;
            if (t > config.MaxSeq) throw new ArgumentException("Sequence is longer than the model context.", nameof(tokens));
            foreach (int token in tokens)
                if ((uint)token >= (uint)config.Vocab) throw new ArgumentOutOfRangeException(nameof(tokens), "Token is outside the vocabulary.");
            foreach (int target in targets)
                if (target < -1 || target >= config.Vocab) throw new ArgumentOutOfRangeException(nameof(targets), "Target is outside the vocabulary.");

            int h = config.Hidden, f = config.Ffn, kvd = config.KvDim;
            var c = new Cache(t, config.Layers, h, f, kvd, checkpointed);
            c.Tokens = tokens.ToArray();
            c.Targets = targets.ToArray();

            for (int p = 0; p < t; p++)
            {
                ReadOnlySpan<sbyte> row = weights.Embedding.Row(tokens[p]);
                ReadOnlySpan<float> scales = weights.Embedding.RowScales(tokens[p]);
                for (int i = 0; i < h; i++)
                    c.Xs[0][p * h + i] = row[i] * (double)scales[i / QMat.GroupSize];
            }

            LayerActivations? scratch = checkpointed ? new LayerActivations(t, h, f, kvd) : null;
            for (int l = 0; l < config.Layers; l++)
            {
                LayerActivations a = scratch ?? c.Layers![l];
                ForwardLayer(l, c.Xs[l], c.Xs[l + 1], a, parameters);
            }

            for (int p = 0; p < t; p++)
                TrainingMath.RmsNorm(c.Xs[config.Layers].AsSpan(p * h, h), weights.NormF, weights.RmsEpsilon, c.Final.AsSpan(p * h, h));

            c.Loss = CrossEntropy(c.Final, c.Targets, t);
            cache = c;
            return c.Loss;
        }

        /// <summary>Returns the LM logits for the last forward, token-major (tokens * vocabulary).</summary>
        public double[] Logits()
        {
            Cache c = cache ?? throw new InvalidOperationException("Call Forward before Logits.");
            int t = c.Tokens.Length, h = config.Hidden;
            var logits = new double[t * config.Vocab];
            for (int p = 0; p < t; p++)
            {
                double[] row = LogitsFor(c.Final.AsSpan(p * h, h));
                Array.Copy(row, 0, logits, p * config.Vocab, config.Vocab);
            }
            return logits;
        }

        /// <summary>
        /// Computes adapter gradients for the last <see cref="Forward"/> call. Gradients are overwritten.
        /// </summary>
        public void Backward(LoraParameters parameters)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            Cache c = cache ?? throw new InvalidOperationException("Call Forward before Backward.");
            if (!parameters.Config.Equals(config)) throw new ArgumentException("Adapter shape does not match the model.", nameof(parameters));
            parameters.ClearGrad();
            int t = c.Tokens.Length, h = config.Hidden, f = config.Ffn, kvd = config.KvDim;
            int size = t * h;
            double[] dFinal = new double[size];

            int valid = 0;
            foreach (int target in c.Targets) if (target >= 0) valid++;
            if (valid == 0) throw new InvalidOperationException("At least one target must be valid.");
            var logits = new double[config.Vocab];
            var coefficients = new double[config.Vocab];
            for (int p = 0; p < t; p++)
            {
                int target = c.Targets[p];
                if (target < 0) continue;
                ReadOnlySpan<double> final = c.Final.AsSpan(p * h, h);
                double max = double.NegativeInfinity;
                logits = LogitsFor(final);
                for (int vocab = 0; vocab < config.Vocab; vocab++)
                    if (logits[vocab] > max) max = logits[vocab];
                double sum = 0;
                for (int vocab = 0; vocab < config.Vocab; vocab++)
                {
                    logits[vocab] = Math.Exp(logits[vocab] - max);
                    sum += logits[vocab];
                }
                double inv = 1.0 / sum / valid;
                for (int vocab = 0; vocab < config.Vocab; vocab++)
                {
                    double coefficient = logits[vocab] * inv;
                    if (vocab == target) coefficient -= 1.0 / valid;
                    coefficients[vocab] = coefficient;
                }
                if (fast)
                {
                    MatVecTranspose(weights.Embedding, coefficients, dFinal.AsSpan(p * h, h));
                    continue;
                }
                object reductionLock = new object();
                Parallel.For<double[]>(0, config.Vocab, () => new double[h],
                    (vocab, _, local) =>
                    {
                        double coefficient = coefficients[vocab];
                        if (coefficient != 0)
                        {
                            ReadOnlySpan<sbyte> row = weights.Embedding.Row(vocab);
                            ReadOnlySpan<float> scales = weights.Embedding.RowScales(vocab);
                            for (int i = 0; i < h; i++)
                                local[i] += coefficient * row[i] * (double)scales[i / QMat.GroupSize];
                        }
                        return local;
                    },
                    local =>
                    {
                        lock (reductionLock)
                        {
                            for (int i = 0; i < h; i++)
                                dFinal[p * h + i] += local[i];
                        }
                    });
            }

            double[] dX = new double[size];
            for (int p = 0; p < t; p++)
                TrainingMath.RmsNormBackward(c.Xs[config.Layers].AsSpan(p * h, h), weights.NormF, dFinal.AsSpan(p * h, h),
                    weights.RmsEpsilon, dX.AsSpan(p * h, h), Span<double>.Empty);

            LayerActivations? scratch = checkpointed ? new LayerActivations(t, h, f, kvd) : null;
            for (int l = config.Layers - 1; l >= 0; l--)
            {
                LayerActivations a = scratch ?? c.Layers![l];
                if (checkpointed) ForwardLayer(l, c.Xs[l], c.Xs[l + 1], a, parameters);
                dX = BackwardLayer(l, a, c.Xs[l], dX, parameters);
            }
        }

        private void ForwardLayer(int layer, double[] x, double[] output, LayerActivations a, LoraParameters parameters)
        {
            int t = x.Length / config.Hidden, h = config.Hidden, f = config.Ffn, kvd = config.KvDim;
            for (int p = 0; p < t; p++)
                TrainingMath.RmsNorm(x.AsSpan(p * h, h), weights.Norm1[layer], weights.RmsEpsilon, a.Xn1.AsSpan(p * h, h));

            for (int p = 0; p < t; p++)
            {
                ReadOnlySpan<double> input = a.Xn1.AsSpan(p * h, h);
                MatVec(weights.Wq[layer], input, a.Q.AsSpan(p * h, h));
                AddAdapter(parameters, layer, LoraProjection.Q, input, a.Q.AsSpan(p * h, h));
                MatVec(weights.Wk[layer], input, a.K.AsSpan(p * kvd, kvd));
                MatVec(weights.Wv[layer], input, a.V.AsSpan(p * kvd, kvd));
                AddAdapter(parameters, layer, LoraProjection.V, input, a.V.AsSpan(p * kvd, kvd));
            }

            int pairs = config.EffectiveRotaryDims / 2;
            for (int p = 0; p < t; p++)
            {
                TrainingMath.Rope(a.Q.AsSpan(p * h, h), config.Heads, config.HeadDim, config.EffectiveRotaryDims,
                    cos.AsSpan(p * pairs, pairs), sin.AsSpan(p * pairs, pairs), inverse: false);
                TrainingMath.Rope(a.K.AsSpan(p * kvd, kvd), config.KvHeads, config.HeadDim, config.EffectiveRotaryDims,
                    cos.AsSpan(p * pairs, pairs), sin.AsSpan(p * pairs, pairs), inverse: false);
            }

            TrainingMath.AttentionForward(a.Q, a.K, a.V, t, config.Heads, config.KvHeads, config.HeadDim, a.Context);

            var o = new double[h];
            for (int p = 0; p < t; p++)
            {
                ReadOnlySpan<double> context = a.Context.AsSpan(p * h, h);
                MatVec(weights.Wo[layer], context, o);
                AddAdapter(parameters, layer, LoraProjection.O, context, o);
                for (int i = 0; i < h; i++) a.XMid[p * h + i] = x[p * h + i] + o[i];
            }

            for (int p = 0; p < t; p++)
                TrainingMath.RmsNorm(a.XMid.AsSpan(p * h, h), weights.Norm2[layer], weights.RmsEpsilon, a.Xn2.AsSpan(p * h, h));

            for (int p = 0; p < t; p++)
            {
                ReadOnlySpan<double> input = a.Xn2.AsSpan(p * h, h);
                MatVec(weights.W1[layer], input, a.Gate.AsSpan(p * f, f));
                MatVec(weights.W3[layer], input, a.Up.AsSpan(p * f, f));
            }

            var hidden = new double[f];
            for (int p = 0; p < t; p++)
            {
                TrainingMath.SwiGlu(a.Gate.AsSpan(p * f, f), a.Up.AsSpan(p * f, f), hidden);
                MatVec(weights.W2[layer], hidden, output.AsSpan(p * h, h));
                AddAdapter(parameters, layer, LoraProjection.Down, hidden, output.AsSpan(p * h, h));
                for (int i = 0; i < h; i++) output[p * h + i] += a.XMid[p * h + i];
            }
        }

        private double[] BackwardLayer(int layer, LayerActivations a, double[] xIn, double[] dX, LoraParameters parameters)
        {
            int t = dX.Length / config.Hidden, h = config.Hidden, f = config.Ffn, kvd = config.KvDim;
            int size = t * h;
            double[] dMid = new double[size];
            Array.Copy(dX, dMid, size);

            double[] dHid = new double[t * f];
            for (int p = 0; p < t; p++)
                MatVecTranspose(weights.W2[layer], dX.AsSpan(p * h, h), dHid.AsSpan(p * f, f));
            var hidden = new double[f];
            for (int p = 0; p < t; p++)
            {
                TrainingMath.SwiGlu(a.Gate.AsSpan(p * f, f), a.Up.AsSpan(p * f, f), hidden);
                AdapterBackward(parameters, layer, LoraProjection.Down, hidden, dX.AsSpan(p * h, h), dHid.AsSpan(p * f, f));
            }

            double[] dGate = new double[t * f];
            double[] dUp = new double[t * f];
            for (int p = 0; p < t; p++)
                TrainingMath.SwiGluBackward(a.Gate.AsSpan(p * f, f), a.Up.AsSpan(p * f, f), dHid.AsSpan(p * f, f),
                    dGate.AsSpan(p * f, f), dUp.AsSpan(p * f, f));

            double[] dXn2 = new double[size];
            for (int p = 0; p < t; p++)
            {
                MatVecTranspose(weights.W1[layer], dGate.AsSpan(p * f, f), dXn2.AsSpan(p * h, h));
                MatVecTranspose(weights.W3[layer], dUp.AsSpan(p * f, f), dXn2.AsSpan(p * h, h));
            }
            var dTmp = new double[size];
            for (int p = 0; p < t; p++)
            {
                TrainingMath.RmsNormBackward(a.XMid.AsSpan(p * h, h), weights.Norm2[layer], dXn2.AsSpan(p * h, h),
                    weights.RmsEpsilon, dTmp.AsSpan(p * h, h), Span<double>.Empty);
                for (int i = 0; i < h; i++) dMid[p * h + i] += dTmp[p * h + i];
            }

            double[] dContext = new double[size];
            for (int p = 0; p < t; p++)
            {
                MatVecTranspose(weights.Wo[layer], dMid.AsSpan(p * h, h), dContext.AsSpan(p * h, h));
                AdapterBackward(parameters, layer, LoraProjection.O, a.Context.AsSpan(p * h, h),
                    dMid.AsSpan(p * h, h), dContext.AsSpan(p * h, h));
            }

            double[] dQ = new double[size];
            double[] dK = new double[t * kvd];
            double[] dV = new double[t * kvd];
            TrainingMath.AttentionBackward(a.Q, a.K, a.V, t, config.Heads, config.KvHeads, config.HeadDim, dContext, dQ, dK, dV);

            int pairs = config.EffectiveRotaryDims / 2;
            for (int p = 0; p < t; p++)
            {
                TrainingMath.Rope(dQ.AsSpan(p * h, h), config.Heads, config.HeadDim, config.EffectiveRotaryDims,
                    cos.AsSpan(p * pairs, pairs), sin.AsSpan(p * pairs, pairs), inverse: true);
                TrainingMath.Rope(dK.AsSpan(p * kvd, kvd), config.KvHeads, config.HeadDim, config.EffectiveRotaryDims,
                    cos.AsSpan(p * pairs, pairs), sin.AsSpan(p * pairs, pairs), inverse: true);
            }

            double[] dXn1 = new double[size];
            for (int p = 0; p < t; p++)
            {
                MatVecTranspose(weights.Wq[layer], dQ.AsSpan(p * h, h), dXn1.AsSpan(p * h, h));
                MatVecTranspose(weights.Wk[layer], dK.AsSpan(p * kvd, kvd), dXn1.AsSpan(p * h, h));
                MatVecTranspose(weights.Wv[layer], dV.AsSpan(p * kvd, kvd), dXn1.AsSpan(p * h, h));
                ReadOnlySpan<double> input = a.Xn1.AsSpan(p * h, h);
                AdapterBackward(parameters, layer, LoraProjection.Q, input, dQ.AsSpan(p * h, h), dXn1.AsSpan(p * h, h));
                AdapterBackward(parameters, layer, LoraProjection.V, input, dV.AsSpan(p * kvd, kvd), dXn1.AsSpan(p * h, h));
            }

            double[] dXNew = new double[size];
            for (int p = 0; p < t; p++)
            {
                TrainingMath.RmsNormBackward(xIn.AsSpan(p * h, h), weights.Norm1[layer], dXn1.AsSpan(p * h, h),
                    weights.RmsEpsilon, dTmp.AsSpan(p * h, h), Span<double>.Empty);
                for (int i = 0; i < h; i++)
                    dXNew[p * h + i] = dMid[p * h + i] + dTmp[p * h + i];
            }
            return dXNew;
        }

        private void MatVec(QMat matrix, ReadOnlySpan<double> input, Span<double> output)
        {
            if (fast) TrainingMath.MatVecFast(matrix, input, output);
            else TrainingMath.MatVec(matrix, input, output);
        }

        private void MatVecTranspose(QMat matrix, ReadOnlySpan<double> input, Span<double> output)
        {
            if (fast) TrainingMath.MatVecTransposeFast(matrix, input, output);
            else TrainingMath.MatVecTranspose(matrix, input, output);
        }

        private void AddAdapter(LoraParameters parameters, int layer, LoraProjection projection, ReadOnlySpan<double> input, Span<double> output)
        {
            Span<double> a = parameters.AOf(layer, projection);
            Span<double> b = parameters.BOf(layer, projection);
            (int inSize, int outSize) = parameters.TargetShape(layer, projection);
            int rank = parameters.Rank;
            Span<double> ax = stackalloc double[64];
            for (int k = 0; k < rank; k++)
            {
                double sum = 0;
                int row = k * inSize;
                for (int c = 0; c < inSize; c++) sum += a[row + c] * input[c];
                ax[k] = sum;
            }
            double scale = parameters.Alpha / rank;
            for (int r = 0; r < outSize; r++)
            {
                double sum = 0;
                int row = r * rank;
                for (int k = 0; k < rank; k++) sum += b[row + k] * ax[k];
                output[r] += sum * scale;
            }
        }

        private void AdapterBackward(LoraParameters parameters, int layer, LoraProjection projection, ReadOnlySpan<double> input,
            ReadOnlySpan<double> dOutput, Span<double> dInput)
        {
            Span<double> a = parameters.AOf(layer, projection);
            Span<double> b = parameters.BOf(layer, projection);
            Span<double> gradA = parameters.GradAOf(layer, projection);
            Span<double> gradB = parameters.GradBOf(layer, projection);
            (int inSize, int outSize) = parameters.TargetShape(layer, projection);
            int rank = parameters.Rank;
            Span<double> ax = stackalloc double[64];
            Span<double> dAx = stackalloc double[64];
            for (int k = 0; k < rank; k++)
            {
                double sum = 0;
                int row = k * inSize;
                for (int c = 0; c < inSize; c++) sum += a[row + c] * input[c];
                ax[k] = sum;
            }
            double scale = parameters.Alpha / rank;
            for (int k = 0; k < rank; k++)
            {
                double sum = 0;
                for (int r = 0; r < outSize; r++) sum += b[r * rank + k] * dOutput[r];
                dAx[k] = sum * scale;
            }
            for (int c = 0; c < inSize; c++)
            {
                double sum = 0;
                for (int k = 0; k < rank; k++) sum += a[k * inSize + c] * dAx[k];
                dInput[c] += sum;
            }
            for (int r = 0; r < outSize; r++)
            {
                int row = r * rank;
                for (int k = 0; k < rank; k++) gradB[row + k] += scale * dOutput[r] * ax[k];
            }
            for (int k = 0; k < rank; k++)
            {
                int row = k * inSize;
                for (int c = 0; c < inSize; c++) gradA[row + c] += dAx[k] * input[c];
            }
        }

        private double[] LogitsFor(ReadOnlySpan<double> final)
        {
            var logits = new double[config.Vocab];
            if (fast)
            {
                TrainingMath.MatVecFast(weights.Embedding, final, logits);
                return logits;
            }
            double[] input = final.ToArray();
            if (config.Vocab >= 4096)
            {
                Parallel.For(0, config.Vocab, vocab =>
                    logits[vocab] = TrainingMath.EmbeddingDot(weights.Embedding, vocab, input));
                return logits;
            }
            for (int vocab = 0; vocab < config.Vocab; vocab++)
                logits[vocab] = TrainingMath.EmbeddingDot(weights.Embedding, vocab, input);
            return logits;
        }

        private double CrossEntropy(ReadOnlySpan<double> final, ReadOnlySpan<int> targets, int t)
        {
            int h = config.Hidden;
            var logits = new double[config.Vocab];
            double loss = 0;
            int valid = 0;
            for (int p = 0; p < t; p++)
            {
                int target = targets[p];
                if (target < 0) continue;
                ReadOnlySpan<double> x = final.Slice(p * h, h);
                double max = double.NegativeInfinity;
                logits = LogitsFor(x);
                for (int vocab = 0; vocab < config.Vocab; vocab++)
                    if (logits[vocab] > max) max = logits[vocab];
                double sum = 0;
                for (int vocab = 0; vocab < config.Vocab; vocab++) sum += Math.Exp(logits[vocab] - max);
                loss += -(logits[target] - max - Math.Log(sum));
                valid++;
            }
            if (valid == 0) throw new InvalidOperationException("At least one target must be valid.");
            return loss / valid;
        }

        private sealed class LayerActivations
        {
            public LayerActivations(int tokens, int hidden, int ffn, int kvDim)
            {
                Xn1 = new double[tokens * hidden];
                Xn2 = new double[tokens * hidden];
                Q = new double[tokens * hidden];
                K = new double[tokens * kvDim];
                V = new double[tokens * kvDim];
                Context = new double[tokens * hidden];
                XMid = new double[tokens * hidden];
                Gate = new double[tokens * ffn];
                Up = new double[tokens * ffn];
            }

            public double[] Xn1 { get; }
            public double[] Xn2 { get; }
            public double[] Q { get; }
            public double[] K { get; }
            public double[] V { get; }
            public double[] Context { get; }
            public double[] XMid { get; }
            public double[] Gate { get; }
            public double[] Up { get; }
        }

        private sealed class Cache
        {
            public Cache(int tokens, int layers, int hidden, int ffn, int kvDim, bool checkpointed)
            {
                Tokens = Array.Empty<int>();
                Targets = Array.Empty<int>();
                Xs = new double[layers + 1][];
                for (int l = 0; l <= layers; l++) Xs[l] = new double[tokens * hidden];
                Final = new double[tokens * hidden];
                if (!checkpointed)
                {
                    Layers = new LayerActivations[layers];
                    for (int l = 0; l < layers; l++) Layers[l] = new LayerActivations(tokens, hidden, ffn, kvDim);
                }
            }

            public int[] Tokens;
            public int[] Targets;
            public double[][] Xs;
            public double[] Final;
            public LayerActivations[]? Layers;
            public double Loss;
        }
    }
}
