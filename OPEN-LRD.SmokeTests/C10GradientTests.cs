using System;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Training;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    // C10 Step 4c: finite-difference checks for every backward block and for the full adapter loss.
    internal static class C10GradientTests
    {
        public static void RunAll()
        {
            Run("C10 gradient: RMSNorm input and gain", RmsNormGradient);
            Run("C10 gradient: RoPE forward/inverse", RopeGradient);
            Run("C10 gradient: causal GQA attention", AttentionGradient);
            Run("C10 gradient: SwiGLU", SwiGluGradient);
            Run("C10 gradient: dense linear", LinearGradient);
            Run("C10 forward: zero adapter matches the runtime decoder", ForwardMatchesDecoder);
            Run("C10 gradient: full adapter loss on the small shape", FullLossGradient);
            Run("C10 checkpointing: loss, logits, and gradients match the full cache", CheckpointedEqualsFull);
            Run("C10 fast kernels: loss, logits, and gradients match the reference", FastMatchesReference);
        }

        private static ModelConfig TrainingShape =>
            new ModelConfig(Hidden: 64, Layers: 1, Heads: 4, KvHeads: 2, HeadDim: 16, Ffn: 64, Vocab: 64, MaxSeq: 8, RotaryDims: 8);

        private static double[] RandomVector(int n, Random rng, double scale = 1.0)
        {
            var v = new double[n];
            for (int i = 0; i < n; i++) v[i] = (rng.NextDouble() * 2.0 - 1.0) * scale;
            return v;
        }

        private static float[] RandomGain(int n, Random rng)
        {
            var v = new float[n];
            for (int i = 0; i < n; i++) v[i] = (float)(0.5 + rng.NextDouble());
            return v;
        }

        private static void CheckGradient(string name, double analytic, double numeric, double tolerance = 1e-4)
        {
            double scale = Math.Max(Math.Abs(analytic), Math.Abs(numeric));
            double error = Math.Abs(analytic - numeric);
            Assert(error <= 1e-7 + tolerance * Math.Max(1.0, scale),
                $"{name}: analytic {analytic:G17} vs numeric {numeric:G17} (abs error {error:G6})");
        }

        private static void RmsNormGradient()
        {
            var rng = new Random(11);
            const int n = 6;
            double[] x = RandomVector(n, rng);
            float[] gain = RandomGain(n, rng);
            double[] dy = RandomVector(n, rng);
            const double epsilon = 1e-5;
            var y = new double[n];
            TrainingMath.RmsNorm(x, gain, epsilon, y);
            var dx = new double[n];
            var dGain = new double[n];
            TrainingMath.RmsNormBackward(x, gain, dy, epsilon, dx, dGain);

            double Loss()
            {
                var current = new double[n];
                TrainingMath.RmsNorm(x, gain, epsilon, current);
                double sum = 0;
                for (int i = 0; i < n; i++) sum += dy[i] * current[i];
                return sum;
            }

            const double step = 1e-6;
            for (int i = 0; i < n; i++)
            {
                double old = x[i];
                x[i] = old + step;
                double plus = Loss();
                x[i] = old - step;
                double minus = Loss();
                x[i] = old;
                CheckGradient($"RMSNorm dx[{i}]", dx[i], (plus - minus) / (2 * step));
            }
            const double gainStep = 1e-2;
            for (int i = 0; i < n; i++)
            {
                float old = gain[i];
                gain[i] = (float)(old + gainStep);
                double plus = Loss();
                gain[i] = (float)(old - gainStep);
                double minus = Loss();
                gain[i] = old;
                CheckGradient($"RMSNorm dGain[{i}]", dGain[i], (plus - minus) / (2 * gainStep), 2e-4);
            }
        }

        private static void RopeGradient()
        {
            var rng = new Random(12);
            const int heads = 2, headDim = 4, pairs = 2;
            double[] x = RandomVector(heads * headDim, rng);
            double[] dy = RandomVector(heads * headDim, rng);
            double[] cos = { 0.8, -0.3 };
            double[] sin = { 0.6, 0.95 };
            var d = (double[])dy.Clone();
            TrainingMath.Rope(d, heads, headDim, pairs * 2, cos, sin, inverse: true);

            double Loss()
            {
                var y = (double[])x.Clone();
                TrainingMath.Rope(y, heads, headDim, pairs * 2, cos, sin, inverse: false);
                double sum = 0;
                for (int i = 0; i < y.Length; i++) sum += dy[i] * y[i];
                return sum;
            }

            const double step = 1e-6;
            for (int i = 0; i < x.Length; i++)
            {
                double old = x[i];
                x[i] = old + step;
                double plus = Loss();
                x[i] = old - step;
                double minus = Loss();
                x[i] = old;
                CheckGradient($"RoPE dx[{i}]", d[i], (plus - minus) / (2 * step));
            }
        }

        private static void AttentionGradient()
        {
            var rng = new Random(13);
            const int t = 3, heads = 2, kvHeads = 1, headDim = 4;
            int hidden = heads * headDim, kvWidth = kvHeads * headDim;
            double[] q = RandomVector(t * hidden, rng);
            double[] k = RandomVector(t * kvWidth, rng);
            double[] v = RandomVector(t * kvWidth, rng);
            double[] dContext = RandomVector(t * hidden, rng);
            var dQ = new double[q.Length];
            var dK = new double[k.Length];
            var dV = new double[v.Length];
            TrainingMath.AttentionBackward(q, k, v, t, heads, kvHeads, headDim, dContext, dQ, dK, dV);

            double Loss()
            {
                var context = new double[t * hidden];
                TrainingMath.AttentionForward(q, k, v, t, heads, kvHeads, headDim, context);
                double sum = 0;
                for (int i = 0; i < context.Length; i++) sum += dContext[i] * context[i];
                return sum;
            }

            const double step = 1e-6;
            for (int i = 0; i < q.Length; i++)
            {
                double old = q[i];
                q[i] = old + step; double plus = Loss();
                q[i] = old - step; double minus = Loss();
                q[i] = old;
                CheckGradient($"attention dQ[{i}]", dQ[i], (plus - minus) / (2 * step));
            }
            for (int i = 0; i < k.Length; i++)
            {
                double old = k[i];
                k[i] = old + step; double plus = Loss();
                k[i] = old - step; double minus = Loss();
                k[i] = old;
                CheckGradient($"attention dK[{i}]", dK[i], (plus - minus) / (2 * step));
            }
            for (int i = 0; i < v.Length; i++)
            {
                double old = v[i];
                v[i] = old + step; double plus = Loss();
                v[i] = old - step; double minus = Loss();
                v[i] = old;
                CheckGradient($"attention dV[{i}]", dV[i], (plus - minus) / (2 * step));
            }
        }

        private static void SwiGluGradient()
        {
            var rng = new Random(14);
            const int n = 5;
            double[] gate = RandomVector(n, rng);
            double[] up = RandomVector(n, rng);
            double[] dHidden = RandomVector(n, rng);
            var dGate = new double[n];
            var dUp = new double[n];
            TrainingMath.SwiGluBackward(gate, up, dHidden, dGate, dUp);

            double Loss()
            {
                var hidden = new double[n];
                TrainingMath.SwiGlu(gate, up, hidden);
                double sum = 0;
                for (int i = 0; i < n; i++) sum += dHidden[i] * hidden[i];
                return sum;
            }

            const double step = 1e-6;
            for (int i = 0; i < n; i++)
            {
                double old = gate[i];
                gate[i] = old + step; double plus = Loss();
                gate[i] = old - step; double minus = Loss();
                gate[i] = old;
                CheckGradient($"SwiGLU dGate[{i}]", dGate[i], (plus - minus) / (2 * step));
            }
            for (int i = 0; i < n; i++)
            {
                double old = up[i];
                up[i] = old + step; double plus = Loss();
                up[i] = old - step; double minus = Loss();
                up[i] = old;
                CheckGradient($"SwiGLU dUp[{i}]", dUp[i], (plus - minus) / (2 * step));
            }
        }

        private static void LinearGradient()
        {
            var rng = new Random(15);
            const int rows = 3, cols = 4;
            double[] w = RandomVector(rows * cols, rng);
            double[] x = RandomVector(cols, rng);
            double[] dy = RandomVector(rows, rng);
            var dx = new double[cols];
            var dw = new double[w.Length];
            TrainingMath.LinearBackward(w, rows, cols, x, dy, dx, dw);

            double Loss()
            {
                var y = new double[rows];
                TrainingMath.Linear(w, rows, cols, x, y);
                double sum = 0;
                for (int i = 0; i < rows; i++) sum += dy[i] * y[i];
                return sum;
            }

            const double step = 1e-6;
            for (int i = 0; i < cols; i++)
            {
                double old = x[i];
                x[i] = old + step; double plus = Loss();
                x[i] = old - step; double minus = Loss();
                x[i] = old;
                CheckGradient($"linear dx[{i}]", dx[i], (plus - minus) / (2 * step));
            }
            for (int i = 0; i < w.Length; i++)
            {
                double old = w[i];
                w[i] = old + step; double plus = Loss();
                w[i] = old - step; double minus = Loss();
                w[i] = old;
                CheckGradient($"linear dW[{i}]", dw[i], (plus - minus) / (2 * step));
            }
        }

        private static void ForwardMatchesDecoder()
        {
            ModelConfig cfg = TrainingShape;
            DecoderWeights weights = DecoderWeights.Random(cfg, new Random(20261204));
            weights.RmsEpsilon = 1e-5f;
            var model = new TrainingModel(weights);
            var parameters = new LoraParameters(cfg, rank: 2, alpha: 4.0);
            parameters.Initialize(new Random(18), zeroB: true, scale: 0.05);
            int[] tokens = { 1, 7, 13, 29 };
            int[] targets = { 7, 13, 29, -1 };
            model.Forward(tokens, targets, parameters);
            double[] training = model.Logits();

            var decoder = new Decoder(weights, KvMode.Fp32);
            for (int p = 0; p < tokens.Length; p++)
            {
                float[] runtime = decoder.Forward(tokens[p], p);
                for (int v = 0; v < cfg.Vocab; v++)
                {
                    double expected = training[p * cfg.Vocab + v];
                    double error = Math.Abs(expected - runtime[v]);
                    double scale = Math.Max(1.0, Math.Max(Math.Abs(expected), Math.Abs(runtime[v])));
                    Assert(error <= 5e-3 * scale, $"logit {p},{v}: training {expected:G9} vs runtime {runtime[v]:G9}");
                }
            }
        }

        private static void CheckpointedEqualsFull()
        {
            ModelConfig cfg = TrainingShape;
            DecoderWeights weights = DecoderWeights.Random(cfg, new Random(20261205));
            weights.RmsEpsilon = 1e-5f;
            var parameters = new LoraParameters(cfg, rank: 2, alpha: 4.0);
            parameters.Initialize(new Random(19), zeroB: false, scale: 0.05);
            int[] tokens = { 1, 7, 13, 29 };
            int[] targets = { 7, 13, 29, -1 };

            var full = new TrainingModel(weights);
            double fullLoss = full.Forward(tokens, targets, parameters);
            double[] fullLogits = full.Logits();
            full.Backward(parameters);
            var fullGradients = new double[parameters.FlatCount];
            for (int i = 0; i < fullGradients.Length; i++) fullGradients[i] = parameters.GetGradFlat(i);

            var checkpointed = new TrainingModel(weights, checkpointed: true);
            double checkpointedLoss = checkpointed.Forward(tokens, targets, parameters);
            double[] checkpointedLogits = checkpointed.Logits();
            checkpointed.Backward(parameters);
            AssertEqual(checkpointedLoss, fullLoss, "checkpointed loss matches full cache", 1e-12);
            for (int i = 0; i < fullLogits.Length; i++)
                AssertEqual(checkpointedLogits[i], fullLogits[i], $"checkpointed logit {i} matches", 1e-12);
            for (int i = 0; i < fullGradients.Length; i++)
                AssertEqual(parameters.GetGradFlat(i), fullGradients[i], $"checkpointed gradient {i} matches", 1e-12);
        }

        private static void FastMatchesReference()
        {
            ModelConfig cfg = TrainingShape;
            DecoderWeights weights = DecoderWeights.Random(cfg, new Random(20261206));
            weights.RmsEpsilon = 1e-5f;
            var parameters = new LoraParameters(cfg, rank: 2, alpha: 4.0);
            parameters.Initialize(new Random(23), zeroB: false, scale: 0.05);
            int[] tokens = { 1, 7, 13, 29 };
            int[] targets = { 7, 13, 29, -1 };

            var reference = new TrainingModel(weights);
            double referenceLoss = reference.Forward(tokens, targets, parameters);
            double[] referenceLogits = reference.Logits();
            reference.Backward(parameters);
            var referenceGradients = new double[parameters.FlatCount];
            for (int i = 0; i < referenceGradients.Length; i++) referenceGradients[i] = parameters.GetGradFlat(i);

            var fast = new TrainingModel(weights, fast: true);
            double fastLoss = fast.Forward(tokens, targets, parameters);
            double[] fastLogits = fast.Logits();
            fast.Backward(parameters);

            AssertNear("fast loss matches reference", fastLoss, referenceLoss, 1e-5);
            for (int i = 0; i < referenceLogits.Length; i++)
                AssertNear($"fast logit {i} matches reference", fastLogits[i], referenceLogits[i], 1e-5);
            for (int i = 0; i < referenceGradients.Length; i++)
                AssertNear($"fast gradient {i} matches reference", parameters.GetGradFlat(i), referenceGradients[i], 1e-5);
        }

        private static void AssertNear(string name, double actual, double expected, double tolerance)
        {
            double scale = Math.Max(1.0, Math.Max(Math.Abs(actual), Math.Abs(expected)));
            Assert(Math.Abs(actual - expected) <= tolerance * scale,
                $"{name}: {actual:G17} vs {expected:G17} (tolerance {tolerance:G3})");
        }

        private static void FullLossGradient()
        {
            ModelConfig cfg = TrainingShape;
            DecoderWeights weights = DecoderWeights.Random(cfg, new Random(20261203));
            weights.RmsEpsilon = 1e-5f;
            var model = new TrainingModel(weights);
            var parameters = new LoraParameters(cfg, rank: 2, alpha: 4.0);
            parameters.Initialize(new Random(17), zeroB: false, scale: 0.05);
            int[] tokens = { 1, 7, 13, 29 };
            int[] targets = { 7, 13, 29, -1 };

            double loss = model.Forward(tokens, targets, parameters);
            Assert(double.IsFinite(loss), "full loss must be finite");
            model.Backward(parameters);

            const double step = 1e-6;
            for (int i = 0; i < parameters.FlatCount; i++)
            {
                double analytic = parameters.GetGradFlat(i);
                Assert(double.IsFinite(analytic), $"gradient {i} must be finite");
                double old = parameters.GetFlat(i);
                parameters.SetFlat(i, old + step);
                double plus = model.Forward(tokens, targets, parameters);
                parameters.SetFlat(i, old - step);
                double minus = model.Forward(tokens, targets, parameters);
                parameters.SetFlat(i, old);
                CheckGradient($"full loss parameter {i}", analytic, (plus - minus) / (2 * step));
            }
        }
    }
}
