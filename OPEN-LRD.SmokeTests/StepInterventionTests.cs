using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Safety;
using Decoder = OPEN_LRD.Reasoning.Inference.Decoder;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class StepInterventionTests
    {
        private static readonly ModelConfig Shape =
            new ModelConfig(Hidden: 64, Layers: 2, Heads: 4, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 50, MaxSeq: 32);

        private static readonly DecoderWeights Weights = DecoderWeights.Random(Shape, new Random(211));
        private static readonly OutputGate Gate = BuildGate();
        private static readonly CharTokenizer Tokenizer = new CharTokenizer(Shape.Vocab);

        public static void RunAll()
        {
            Run("Step steering: identity intervention and trace-only are bit-identical", TestIdentityParity);
            Run("Step steering: layer scales and head gates change logits", TestScalesAndHeadGates);
            Run("Step steering: residual vectors, directions, and embedding rows", TestResidualSteering);
            Run("Step steering: validation, reset, clear, clone, and shape mismatch", TestValidationAndClone);
            Run("Attention capture: fp32/int8/paged weights, entropy, and top-K match reference", TestAttentionCaptureReference);
            Run("Step trace: norms, head gate effect, and attention capture layer", TestTraceCapture);
            Run("Token step session: one-step intervention consumption and trace exposure", TestSessionOneStepIntervention);
            Run("Token step session: persistent intervention, blockers, and disabled trace", TestSessionPersistentAndDisabledTrace);
            Run("Token step session: logit bias, suppression, persistence, and sampling change", TestSessionTokenControls);
        }

        private sealed class CharTokenizer : IRcTokenizer
        {
            private readonly int vocab;

            public CharTokenizer(int vocab)
            {
                this.vocab = vocab;
            }

            public int[] Encode(string text)
            {
                var ids = new int[text.Length];
                for (int i = 0; i < text.Length; i++)
                {
                    int id = text[i] - 'a';
                    if (id < 0 || id >= vocab) throw new ArgumentException($"Character '{text[i]}' is outside the test vocabulary.");
                    ids[i] = id;
                }
                return ids;
            }

            public string Decode(IReadOnlyList<int> tokens)
            {
                var chars = new char[tokens.Count];
                for (int i = 0; i < tokens.Count; i++)
                {
                    if ((uint)tokens[i] >= (uint)vocab) throw new ArgumentOutOfRangeException(nameof(tokens));
                    chars[i] = (char)('a' + tokens[i]);
                }
                return new string(chars);
            }
        }

        private static int ToToken(char c) => c - 'a';

        private static OutputGate BuildGate()
        {
            byte[] bytes = Encoding.UTF8.GetBytes(@"{
  ""version"": 1, ""window"": 64, ""matchTimeoutMs"": 50,
  ""rules"": [ { ""id"": ""test-bad"", ""pattern"": ""bad"" } ]
}");
            string hash = Convert.ToHexString(SHA256.HashData(bytes));
            return OutputGate.Create(OutputGateConfig.Load(bytes, hash));
        }

        private static (KvBlockPool Pool, TokenStepSession Session) BuildSession(TokenStepOptions? options = null)
        {
            var pool = new KvBlockPool(Shape, KvMode.Fp32, 8, 8);
            var decoder = new Decoder(Weights, new PagedKvSequence(pool), blocks: 2);
            var session = new TokenStepSession(decoder, Tokenizer, "ab", Gate, options);
            return (pool, session);
        }

        private static float[] ForwardWith(int[] prefix, int token, StepIntervention? intervention, StepTrace? trace = null)
        {
            var decoder = new Decoder(Weights, KvMode.Fp32, blocks: 2);
            for (int p = 0; p < prefix.Length; p++) decoder.Forward(prefix[p], p);
            float[] logits = intervention is null && trace is null
                ? decoder.Forward(token, prefix.Length)
                : decoder.Forward(token, prefix.Length, intervention, trace);
            return (float[])logits.Clone();
        }

        private static float[] DistributionLogits(StepDistribution distribution)
        {
            var values = new float[distribution.VocabSize];
            for (int token = 0; token < values.Length; token++)
            {
                Assert(distribution.TryGetCandidate(token, out StepCandidate candidate), "candidate lookup");
                values[token] = candidate.Logit;
            }
            return values;
        }

        private static bool LogitsDiffer(float[] a, float[] b)
        {
            Assert(a.Length == b.Length, "logit arrays must have equal length");
            for (int i = 0; i < a.Length; i++)
            {
                if (BitConverter.SingleToInt32Bits(a[i]) != BitConverter.SingleToInt32Bits(b[i])) return true;
            }
            return false;
        }

        private static double MaxAbsDiff(float[] a, float[] b)
        {
            double maximum = 0.0;
            for (int i = 0; i < a.Length; i++) maximum = Math.Max(maximum, Math.Abs((double)a[i] - b[i]));
            return maximum;
        }

        private static void AssertNoGateEffect(StepTrace trace, string context)
        {
            int heads = trace.HeadCount;
            for (int layer = 0; layer < trace.LayerCount; layer++)
            {
                for (int head = 0; head < heads; head++)
                {
                    float before = trace.HeadNormsBeforeGates[layer * heads + head];
                    float after = trace.HeadNormsAfterGates[layer * heads + head];
                    Assert(before == after, $"{context}: layer {layer} head {head} gate effect should be absent");
                }
            }
        }

        private static void AssertAttentionCaptureShape(StepAttentionCapture? capture, int? expectedLayer, int position,
            int topK, string context)
        {
            if (expectedLayer is null)
            {
                Assert(capture is null, context + ": capture should be null");
                return;
            }
            Assert(capture is not null, context + ": capture expected");
            Assert(capture!.Layer == expectedLayer.Value, context + ": capture layer");
            Assert(capture.HeadCount == Shape.Heads && capture.Heads.Count == Shape.Heads, context + ": capture head count");
            int expectedCount = Math.Min(topK, position + 1);
            for (int head = 0; head < Shape.Heads; head++)
            {
                HeadAttentionSnapshot snapshot = capture.Heads[head];
                Assert(snapshot.Head == head, context + ": head index");
                Assert(snapshot.Entropy >= 0.0 && double.IsFinite(snapshot.Entropy), context + ": entropy finite");
                Assert(snapshot.TopPositions.Count == expectedCount, context + ": top position count");
                double sum = 0.0;
                for (int i = 0; i < snapshot.TopPositions.Count; i++)
                {
                    AttentionPositionWeight hit = snapshot.TopPositions[i];
                    Assert(hit.Position >= 0 && hit.Position <= position, context + ": position range");
                    Assert(hit.Weight >= 0.0 && hit.Weight <= 1.0 + 1e-12, context + ": weight range");
                    sum += hit.Weight;
                    if (i > 0)
                    {
                        AttentionPositionWeight previous = snapshot.TopPositions[i - 1];
                        Assert(previous.Weight > hit.Weight || (previous.Weight == hit.Weight && previous.Position < hit.Position),
                            context + ": top positions sorted");
                    }
                }
                Assert(sum <= 1.0 + 1e-9, context + ": top weights sum at most one");
            }
        }

        private static void FillKv(int position, float[] k, float[] v)
        {
            int hd = Shape.HeadDim;
            for (int g = 0; g < Shape.KvHeads; g++)
            {
                for (int d = 0; d < hd; d++)
                {
                    int index = g * hd + d;
                    k[index] = (float)(Math.Sin((position + 1) * 0.71 + g * 1.13 + d * 0.17) * 0.35);
                    v[index] = (float)(Math.Cos((position + 1) * 0.53 + g * 0.91 + d * 0.11) * 0.25);
                }
            }
        }

        private static void FillQuery(float[] q)
        {
            for (int i = 0; i < q.Length; i++)
                q[i] = (float)(Math.Cos((i + 1) * 0.37) * 0.5 + Math.Sin((i + 3) * 0.19) * 0.2);
        }

        private static void VerifyCapture(StepAttentionCapture capture, Func<int, float[]> scoresForHead, int pos, int topK,
            string context)
        {
            int expectedCount = Math.Min(topK, pos + 1);
            Assert(capture.HeadCount == Shape.Heads && capture.Heads.Count == Shape.Heads, context + ": head count");
            for (int head = 0; head < Shape.Heads; head++)
            {
                float[] scores = scoresForHead(head);
                Assert(scores.Length == pos + 1, context + ": score count");
                float max = float.NegativeInfinity;
                for (int t = 0; t < scores.Length; t++) if (scores[t] > max) max = scores[t];
                double sum = 0.0;
                for (int t = 0; t < scores.Length; t++) sum += Math.Exp((double)scores[t] - max);
                double entropy = 0.0;
                var weights = new double[scores.Length];
                for (int t = 0; t < scores.Length; t++)
                {
                    weights[t] = Math.Exp((double)scores[t] - max) / sum;
                    if (weights[t] > 0.0) entropy -= weights[t] * Math.Log(weights[t]);
                }
                int[] top = Enumerable.Range(0, scores.Length)
                    .OrderByDescending(t => weights[t])
                    .ThenBy(t => t)
                    .Take(expectedCount)
                    .ToArray();
                HeadAttentionSnapshot snapshot = capture.Heads[head];
                Assert(snapshot.Head == head, context + ": head index");
                AssertEqual(snapshot.Entropy, entropy, context + ": entropy head " + head, 1e-9);
                Assert(snapshot.TopPositions.Count == expectedCount, context + ": top count head " + head);
                for (int i = 0; i < expectedCount; i++)
                {
                    Assert(snapshot.TopPositions[i].Position == top[i], context + ": top position head " + head);
                    AssertEqual(snapshot.TopPositions[i].Weight, weights[top[i]],
                        context + ": top weight head " + head, 1e-9);
                }
            }
        }

        private static void TestIdentityParity()
        {
            int[] tokens = { 1, 7, 3, 9 };
            var baseline = new Decoder(Weights, KvMode.Fp32, blocks: 2);
            var traceOnly = new Decoder(Weights, KvMode.Fp32, blocks: 2);
            var identity = new Decoder(Weights, KvMode.Fp32, blocks: 2);
            StepTrace trace = new StepTrace(Shape, attentionCaptureLayer: 0, attentionTopK: 2);
            for (int position = 0; position < tokens.Length; position++)
            {
                float[] expected = (float[])baseline.Forward(tokens[position], position).Clone();
                var stepTrace = new StepTrace(Shape, attentionCaptureLayer: 0, attentionTopK: 2);
                float[] traced = (float[])traceOnly.Forward(tokens[position], position, null, stepTrace).Clone();
                float[] steered = (float[])identity.Forward(tokens[position], position, new StepIntervention(Shape), stepTrace).Clone();
                for (int i = 0; i < expected.Length; i++)
                {
                    int expectedBits = BitConverter.SingleToInt32Bits(expected[i]);
                    Assert(expectedBits == BitConverter.SingleToInt32Bits(traced[i]),
                        $"trace-only logit {i} differs at position {position}");
                    Assert(expectedBits == BitConverter.SingleToInt32Bits(steered[i]),
                        $"identity intervention logit {i} differs at position {position}");
                }
                trace = stepTrace;
            }

            Assert(trace.LayerCount == Shape.Layers && trace.HeadCount == Shape.Heads, "trace dimensions");
            Assert(trace.ResidualAfterAttention.Count == Shape.Layers, "residual attention count");
            Assert(trace.ResidualAfterMlp.Count == Shape.Layers, "residual MLP count");
            Assert(trace.HeadNormsBeforeGates.Count == Shape.Layers * Shape.Heads, "head norm count");
            for (int layer = 0; layer < Shape.Layers; layer++)
            {
                Assert(trace.ResidualAfterAttention[layer] > 0f && float.IsFinite(trace.ResidualAfterAttention[layer]),
                    "attention residual norm positive");
                Assert(trace.ResidualAfterMlp[layer] > 0f && float.IsFinite(trace.ResidualAfterMlp[layer]),
                    "MLP residual norm positive");
            }
            for (int index = 0; index < trace.HeadNormsBeforeGates.Count; index++)
            {
                Assert(trace.HeadNormsBeforeGates[index] > 0f && float.IsFinite(trace.HeadNormsBeforeGates[index]),
                    "head norm before positive");
            }
            AssertNoGateEffect(trace, "identity trace");
            AssertAttentionCaptureShape(trace.AttentionCapture, 0, tokens.Length - 1, 2, "identity trace capture");
        }

        private static void TestScalesAndHeadGates()
        {
            int[] prefix = { 2, 5, 8, 1 };
            int token = 4;
            float[] baseline = ForwardWith(prefix, token, null);

            var attentionZeroLayer0 = new StepIntervention(Shape);
            attentionZeroLayer0.SetAttentionScale(0, 0f);
            float[] attention0 = ForwardWith(prefix, token, attentionZeroLayer0);
            Assert(LogitsDiffer(baseline, attention0), "zero attention scale on layer 0 changes logits");

            var attentionZeroLayer1 = new StepIntervention(Shape);
            attentionZeroLayer1.SetAttentionScale(1, 0f);
            float[] attention1 = ForwardWith(prefix, token, attentionZeroLayer1);
            Assert(LogitsDiffer(baseline, attention1), "zero attention scale on layer 1 changes logits");
            Assert(LogitsDiffer(attention0, attention1), "attention scale layer 0 differs from layer 1");

            var mlpZeroLayer0 = new StepIntervention(Shape);
            mlpZeroLayer0.SetMlpScale(0, 0f);
            float[] mlp0 = ForwardWith(prefix, token, mlpZeroLayer0);
            Assert(LogitsDiffer(baseline, mlp0), "zero MLP scale on layer 0 changes logits");
            Assert(LogitsDiffer(attention0, mlp0), "attention scale differs from MLP scale");

            var gateHead0 = new StepIntervention(Shape);
            gateHead0.SetHeadGate(0, 0, 0f);
            var gateHead1 = new StepIntervention(Shape);
            gateHead1.SetHeadGate(0, 1, 0f);
            float[] head0 = ForwardWith(prefix, token, gateHead0);
            float[] head1 = ForwardWith(prefix, token, gateHead1);
            Assert(LogitsDiffer(baseline, head0), "suppressing head 0 changes logits");
            Assert(LogitsDiffer(baseline, head1), "suppressing head 1 changes logits");
            Assert(LogitsDiffer(head0, head1), "head gates target distinct heads");

            var gateAllHeads = new StepIntervention(Shape);
            for (int head = 0; head < Shape.Heads; head++) gateAllHeads.SetHeadGate(0, head, 0f);
            float[] allGated = ForwardWith(prefix, token, gateAllHeads);
            Assert(MaxAbsDiff(allGated, attention0) < 1e-5,
                "zeroing every head gate equals zero attention scale at the same layer");

            var toggledGate = new StepIntervention(Shape);
            toggledGate.SetHeadGate(0, 0, 0.5f);
            toggledGate.SetHeadGate(0, 0, 1f);
            float[] toggled = ForwardWith(prefix, token, toggledGate);
            Assert(!LogitsDiffer(baseline, toggled), "gate restored to one is bit-identical to baseline");

            var scaleRestored = new StepIntervention(Shape);
            scaleRestored.SetAttentionScale(0, 0f);
            scaleRestored.SetAttentionScale(0, 1f);
            scaleRestored.SetMlpScale(1, 0f);
            scaleRestored.SetMlpScale(1, 1f);
            float[] restored = ForwardWith(prefix, token, scaleRestored);
            Assert(!LogitsDiffer(baseline, restored), "layer scales restored to one are bit-identical to baseline");
        }

        private static void TestResidualSteering()
        {
            int[] prefix = { 2, 5, 8, 1 };
            int token = 4;
            float[] baseline = ForwardWith(prefix, token, null);

            var vector = new float[Shape.Hidden];
            for (int i = 0; i < vector.Length; i++) vector[i] = ((i % 11) - 5) * 0.02f;

            var postAttention = new StepIntervention(Shape);
            postAttention.SetResidual(0, ResidualSite.PostAttention, vector);
            Assert(postAttention.HasResidual(0, ResidualSite.PostAttention), "post-attention residual set");
            Assert(!postAttention.HasResidual(0, ResidualSite.PostMlp), "other site remains unset");
            ReadOnlySpan<float> stored = postAttention.GetResidual(0, ResidualSite.PostAttention);
            Assert(stored.Length == Shape.Hidden, "stored residual length");
            for (int i = 0; i < vector.Length; i++) Assert(stored[i] == vector[i], "stored residual value");
            float[] postAttentionLogits = ForwardWith(prefix, token, postAttention);
            Assert(LogitsDiffer(baseline, postAttentionLogits), "post-attention residual changes logits");

            var postMlp = new StepIntervention(Shape);
            postMlp.SetResidual(1, ResidualSite.PostMlp, vector);
            float[] postMlpLogits = ForwardWith(prefix, token, postMlp);
            Assert(LogitsDiffer(baseline, postMlpLogits), "post-MLP residual changes logits");
            Assert(LogitsDiffer(postAttentionLogits, postMlpLogits), "residual site/layer changes result");

            postAttention.ClearResidual(0, ResidualSite.PostAttention);
            Assert(!postAttention.HasResidual(0, ResidualSite.PostAttention), "residual cleared");
            Assert(postAttention.GetResidual(0, ResidualSite.PostAttention).Length == 0, "cleared residual span empty");
            Assert(!LogitsDiffer(baseline, ForwardWith(prefix, token, postAttention)), "cleared residual returns baseline");

            var direction = new float[Shape.Hidden];
            double sumSquares = 0.0;
            for (int i = 0; i < direction.Length; i++)
            {
                direction[i] = (i % 9) - 4;
                sumSquares += (double)direction[i] * direction[i];
            }
            const float strength = 0.25f;
            double scale = strength / Math.Sqrt(sumSquares);
            var expectedVector = new float[Shape.Hidden];
            for (int i = 0; i < direction.Length; i++) expectedVector[i] = (float)(direction[i] * scale);

            var directionIntervention = new StepIntervention(Shape);
            directionIntervention.SetResidualDirection(0, ResidualSite.PostAttention, direction, strength);
            var manualIntervention = new StepIntervention(Shape);
            manualIntervention.SetResidual(0, ResidualSite.PostAttention, expectedVector);
            ReadOnlySpan<float> directionStored = directionIntervention.GetResidual(0, ResidualSite.PostAttention);
            ReadOnlySpan<float> manualStored = manualIntervention.GetResidual(0, ResidualSite.PostAttention);
            Assert(directionStored.Length == Shape.Hidden, "direction residual length");
            for (int i = 0; i < Shape.Hidden; i++)
                AssertEqual(directionStored[i], manualStored[i], "normalized direction value", 1e-7);
            float[] directionLogits = ForwardWith(prefix, token, directionIntervention);
            float[] manualLogits = ForwardWith(prefix, token, manualIntervention);
            Assert(MaxAbsDiff(directionLogits, manualLogits) < 1e-6, "direction residual matches manual normalized vector");
            Assert(LogitsDiffer(baseline, directionLogits), "residual direction changes logits");

            directionIntervention.SetResidualDirection(0, ResidualSite.PostAttention, direction, 0f);
            Assert(!directionIntervention.HasResidual(0, ResidualSite.PostAttention), "zero strength clears residual");

            var embeddingIntervention = new StepIntervention(Shape);
            int embeddingToken = 5;
            embeddingIntervention.SetEmbeddingResidualDirection(1, ResidualSite.PostMlp, Weights.Embedding, embeddingToken, 0.15f);
            ReadOnlySpan<sbyte> row = Weights.Embedding.Row(embeddingToken);
            ReadOnlySpan<float> scales = Weights.Embedding.RowScales(embeddingToken);
            var embeddingDirection = new float[Shape.Hidden];
            for (int column = 0; column < Shape.Hidden; column++)
                embeddingDirection[column] = row[column] * scales[column / QMat.GroupSize];
            var expectedEmbedding = new StepIntervention(Shape);
            expectedEmbedding.SetResidualDirection(1, ResidualSite.PostMlp, embeddingDirection, 0.15f);
            ReadOnlySpan<float> embeddingStored = embeddingIntervention.GetResidual(1, ResidualSite.PostMlp);
            ReadOnlySpan<float> expectedStored = expectedEmbedding.GetResidual(1, ResidualSite.PostMlp);
            Assert(embeddingStored.Length == Shape.Hidden, "embedding residual length");
            for (int i = 0; i < Shape.Hidden; i++)
                AssertEqual(embeddingStored[i], expectedStored[i], "embedding residual value", 1e-7);
            float[] embeddingLogits = ForwardWith(prefix, token, embeddingIntervention);
            float[] expectedEmbeddingLogits = ForwardWith(prefix, token, expectedEmbedding);
            Assert(MaxAbsDiff(embeddingLogits, expectedEmbeddingLogits) < 1e-6,
                "embedding residual matches manual dequantized direction");
        }

        private static void TestValidationAndClone()
        {
            var intervention = new StepIntervention(Shape);
            AssertThrows<ArgumentNullException>(() => new StepIntervention(null!), "null config rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.SetAttentionScale(-1, 1f), "negative layer rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.SetAttentionScale(Shape.Layers, 1f), "layer at limit rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.SetAttentionScale(0, -0.1f), "negative attention scale rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.SetAttentionScale(0, float.NaN), "NaN attention scale rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.SetMlpScale(0, float.PositiveInfinity), "infinite MLP scale rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.SetHeadGate(0, -1, 1f), "negative head rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.SetHeadGate(0, Shape.Heads, 1f), "head at limit rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.SetHeadGate(0, 0, -1f), "negative head gate rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.GetHeadGate(Shape.Layers, 0), "getter layer range");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.ResetHeadGates(-1), "reset head gate range");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.GetAttentionScale(Shape.Layers), "attention getter range");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.GetMlpScale(-1), "MLP getter range");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.HasResidual(Shape.Layers, ResidualSite.PostMlp),
                "residual query layer range");

            var wrongLength = new float[Shape.Hidden - 1];
            var badVector = new float[Shape.Hidden];
            badVector[3] = float.NaN;
            var vector = new float[Shape.Hidden];
            vector[0] = 0.5f;
            var direction = new float[Shape.Hidden];
            direction[0] = 1f;
            AssertThrows<ArgumentException>(() => intervention.SetResidual(0, ResidualSite.PostAttention, wrongLength),
                "residual wrong length rejected");
            AssertThrows<ArgumentException>(() => intervention.SetResidual(0, ResidualSite.PostAttention, badVector),
                "non-finite residual rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => intervention.SetResidual(Shape.Layers, ResidualSite.PostAttention, vector),
                "residual layer range");
            AssertThrows<ArgumentOutOfRangeException>(() =>
                intervention.SetResidual(0, (ResidualSite)99, vector), "invalid residual site rejected");
            AssertThrows<ArgumentException>(() => intervention.SetResidualDirection(0, ResidualSite.PostAttention, wrongLength, 1f),
                "direction wrong length rejected");
            AssertThrows<ArgumentException>(() => intervention.SetResidualDirection(0, ResidualSite.PostAttention, badVector, 1f),
                "non-finite direction rejected");
            AssertThrows<ArgumentException>(() => intervention.SetResidualDirection(0, ResidualSite.PostAttention, new float[Shape.Hidden], 1f),
                "zero direction rejected");
            AssertThrows<ArgumentOutOfRangeException>(() =>
                intervention.SetResidualDirection(0, ResidualSite.PostAttention, direction, float.NaN), "NaN strength rejected");
            AssertThrows<ArgumentOutOfRangeException>(() =>
                intervention.SetResidualDirection(0, ResidualSite.PostAttention, direction, float.PositiveInfinity),
                "infinite strength rejected");
            AssertThrows<ArgumentNullException>(() =>
                intervention.SetEmbeddingResidualDirection(0, ResidualSite.PostMlp, null!, 0, 1f), "null embedding rejected");
            var narrowEmbedding = new QMat(1, 32, new sbyte[32], new float[1]);
            AssertThrows<ArgumentException>(() =>
                intervention.SetEmbeddingResidualDirection(0, ResidualSite.PostMlp, narrowEmbedding, 0, 1f),
                "embedding width mismatch rejected");
            var smallEmbedding = new QMat(1, Shape.Hidden, new sbyte[Shape.Hidden], new float[Shape.Hidden / QMat.GroupSize]);
            AssertThrows<ArgumentOutOfRangeException>(() =>
                intervention.SetEmbeddingResidualDirection(0, ResidualSite.PostMlp, smallEmbedding, 1, 1f),
                "embedding token out of range rejected");

            var configured = new StepIntervention(Shape);
            configured.SetAttentionScale(0, 0.25f);
            configured.SetMlpScale(0, 0.5f);
            configured.SetHeadGate(0, 1, 0.25f);
            configured.SetResidualDirection(0, ResidualSite.PostAttention, direction, 0.2f);
            configured.SetMlpScale(1, 0.75f);
            configured.SetHeadGate(1, 2, 0.5f);
            configured.SetResidual(1, ResidualSite.PostMlp, vector);
            float[] originalAttentionResidual = configured.GetResidual(0, ResidualSite.PostAttention).ToArray();
            float[] originalMlpResidual = configured.GetResidual(1, ResidualSite.PostMlp).ToArray();
            StepIntervention clone = configured.Clone();
            Assert(!ReferenceEquals(configured, clone), "clone is a separate instance");
            Assert(clone.Config.Equals(configured.Config), "clone shares shape");
            Assert(configured.GetAttentionScale(0) == 0.25f, "attention scale getter");
            Assert(configured.GetMlpScale(1) == 0.75f, "MLP scale getter");
            Assert(configured.GetHeadGate(1, 2) == 0.5f, "head gate getter");
            Assert(clone.GetAttentionScale(0) == 0.25f && clone.GetMlpScale(0) == 0.5f &&
                   clone.GetHeadGate(0, 1) == 0.25f && clone.GetHeadGate(1, 2) == 0.5f, "clone copied scalars");
            Assert(clone.HasResidual(0, ResidualSite.PostAttention) && clone.HasResidual(1, ResidualSite.PostMlp),
                "clone copied residuals");
            for (int i = 0; i < Shape.Hidden; i++)
            {
                AssertEqual(clone.GetResidual(0, ResidualSite.PostAttention)[i], originalAttentionResidual[i],
                    "clone attention residual", 0);
                AssertEqual(clone.GetResidual(1, ResidualSite.PostMlp)[i], originalMlpResidual[i], "clone MLP residual", 0);
            }

            clone.SetAttentionScale(0, 0.9f);
            clone.SetMlpScale(0, 0.9f);
            clone.SetMlpScale(1, 0.9f);
            clone.SetHeadGate(0, 1, 0.9f);
            clone.SetHeadGate(1, 2, 0.9f);
            clone.SetResidualDirection(0, ResidualSite.PostAttention, direction, 0.4f);
            clone.ClearResidual(1, ResidualSite.PostMlp);
            Assert(configured.GetAttentionScale(0) == 0.25f && configured.GetMlpScale(0) == 0.5f &&
                   configured.GetHeadGate(0, 1) == 0.25f && configured.GetHeadGate(1, 2) == 0.5f,
                "clone mutation leaves original scalars");
            Assert(configured.HasResidual(1, ResidualSite.PostMlp), "original residual survives clone clear");
            for (int i = 0; i < Shape.Hidden; i++)
            {
                AssertEqual(configured.GetResidual(0, ResidualSite.PostAttention)[i], originalAttentionResidual[i],
                    "original attention residual independent", 0);
                AssertEqual(configured.GetResidual(1, ResidualSite.PostMlp)[i], originalMlpResidual[i],
                    "original MLP residual independent", 0);
            }
            configured.SetMlpScale(1, 0.1f);
            Assert(clone.GetMlpScale(1) == 0.9f, "original mutation leaves clone");

            configured.ResetLayer(0);
            Assert(configured.GetAttentionScale(0) == 1f && configured.GetMlpScale(0) == 1f &&
                   configured.GetHeadGate(0, 1) == 1f && !configured.HasResidual(0, ResidualSite.PostAttention),
                "reset layer 0 cleared all controls");
            Assert(configured.GetMlpScale(1) == 0.1f && configured.GetHeadGate(1, 2) == 0.5f &&
                   configured.HasResidual(1, ResidualSite.PostMlp), "reset layer 0 left layer 1");
            configured.SetHeadGate(1, 0, 0.25f);
            configured.Clear();
            Assert(configured.GetAttentionScale(1) == 1f && configured.GetMlpScale(1) == 1f &&
                   configured.GetHeadGate(1, 2) == 1f && configured.GetHeadGate(1, 0) == 1f &&
                   !configured.HasResidual(1, ResidualSite.PostMlp), "clear resets every layer");

            AssertThrows<ArgumentNullException>(() => new StepTrace(null!), "null trace config rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => new StepTrace(Shape, -1), "negative capture layer rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => new StepTrace(Shape, Shape.Layers), "capture layer at limit rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => new StepTrace(Shape, 0, 0), "zero capture topK rejected");
            var decoder = new Decoder(Weights, KvMode.Fp32, blocks: 2);
            Assert(decoder.Config.Equals(Shape), "decoder config exposed");
            ModelConfig wrongConfig = Shape with { Layers = 1 };
            var wrongIntervention = new StepIntervention(wrongConfig);
            AssertThrows<ArgumentException>(() => decoder.Forward(0, 0, wrongIntervention), "wrong intervention shape rejected");
            var wrongTrace = new StepTrace(wrongConfig);
            AssertThrows<ArgumentException>(() => decoder.Forward(0, 0, null, wrongTrace), "wrong trace shape rejected");
            AssertEqual(decoder.Length, 0, "failed forward leaves length unchanged");
            float[] logits = decoder.Forward(0, 0);
            Assert(logits.Length == Shape.Vocab && decoder.Length == 1, "valid forward after rejected shapes");
        }

        private static void TestAttentionCaptureReference()
        {
            int pos = 3;
            int hd = Shape.HeadDim;
            int group = Shape.Heads / Shape.KvHeads;
            float softScale = 1f / MathF.Sqrt(hd);
            var keys = new float[pos + 1][];
            var values = new float[pos + 1][];
            for (int t = 0; t <= pos; t++)
            {
                keys[t] = new float[Shape.KvDim];
                values[t] = new float[Shape.KvDim];
                FillKv(t, keys[t], values[t]);
            }
            var q = new float[Shape.Heads * hd];
            FillQuery(q);
            var attention = new Attention(Shape);

            var cache = new KvCache(Shape, KvMode.Fp32);
            for (int t = 0; t <= pos; t++) cache.Write(0, t, keys[t], values[t]);
            StepAttentionCapture capture = new StepTrace(Shape, 0, 2).AttentionCapture!;
            attention.Capture(cache, 0, pos, q, capture);
            Assert(capture.Layer == 0 && capture.HeadCount == Shape.Heads, "fp32 capture shape");
            VerifyCapture(capture, head =>
            {
                int g = head / group;
                var scores = new float[pos + 1];
                for (int t = 0; t <= pos; t++)
                {
                    float dot = 0f;
                    for (int d = 0; d < hd; d++) dot += q[head * hd + d] * keys[t][g * hd + d];
                    scores[t] = dot * softScale;
                }
                return scores;
            }, pos, 2, "fp32 contiguous");

            var cache8 = new KvCache(Shape, KvMode.Int8);
            for (int t = 0; t <= pos; t++) cache8.Write(0, t, keys[t], values[t]);
            StepAttentionCapture capture8 = new StepTrace(Shape, 0, 2).AttentionCapture!;
            attention.Capture(cache8, 0, pos, q, capture8);
            VerifyCapture(capture8, head =>
            {
                int g = head / group;
                int rowBase = g * Shape.MaxSeq;
                var scores = new float[pos + 1];
                for (int t = 0; t <= pos; t++)
                {
                    ReadOnlySpan<sbyte> kr = cache8.Keys8(0).AsSpan((rowBase + t) * hd, hd);
                    float dot = 0f;
                    for (int d = 0; d < hd; d++) dot += q[head * hd + d] * kr[d];
                    scores[t] = dot * cache8.KeyScale(0)[rowBase + t] * softScale;
                }
                return scores;
            }, pos, 2, "int8 contiguous");

            var pagedPool = new KvBlockPool(Shape, KvMode.Fp32, 2, 8);
            var seq = new PagedKvSequence(pagedPool);
            for (int t = 0; t <= pos; t++) seq.Write(0, t, keys[t], values[t]);
            StepAttentionCapture capturePaged = new StepTrace(Shape, 0, 2).AttentionCapture!;
            attention.CapturePaged(seq, 0, pos, q, capturePaged);
            VerifyCapture(capturePaged, head =>
            {
                int g = head / group;
                var scores = new float[pos + 1];
                for (int t = 0; t <= pos; t++)
                {
                    float dot = 0f;
                    for (int d = 0; d < hd; d++) dot += q[head * hd + d] * keys[t][g * hd + d];
                    scores[t] = dot * softScale;
                }
                return scores;
            }, pos, 2, "fp32 paged");

            var singleCache = new KvCache(Shape, KvMode.Fp32);
            singleCache.Write(0, 0, keys[0], values[0]);
            StepAttentionCapture capture0 = new StepTrace(Shape, 0, 4).AttentionCapture!;
            attention.Capture(singleCache, 0, 0, q, capture0);
            VerifyCapture(capture0, head =>
            {
                int g = head / group;
                float dot = 0f;
                for (int d = 0; d < hd; d++) dot += q[head * hd + d] * keys[0][g * hd + d];
                return new[] { dot * softScale };
            }, 0, 4, "position 0 capture");
            foreach (HeadAttentionSnapshot snapshot in capture0.Heads)
            {
                Assert(snapshot.TopPositions.Count == 1 && snapshot.TopPositions[0].Position == 0,
                    "single position capture has position 0");
                AssertEqual(snapshot.TopPositions[0].Weight, 1.0, "single position weight is 1", 1e-12);
                AssertEqual(snapshot.Entropy, 0.0, "single position entropy is 0", 1e-12);
            }

            StepAttentionCapture reusable = new StepTrace(Shape, 0, 2).AttentionCapture!;
            AssertThrows<ArgumentNullException>(() => attention.Capture(null!, 0, 0, q, reusable), "null cache rejected");
            AssertThrows<ArgumentNullException>(() => attention.Capture(cache, 0, 0, q, null!), "null capture rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => attention.Capture(cache, Shape.Layers, 0, q, reusable),
                "capture layer range");
            AssertThrows<ArgumentOutOfRangeException>(() => attention.Capture(cache, 0, -1, q, reusable),
                "capture negative position");
            AssertThrows<ArgumentOutOfRangeException>(() => attention.Capture(cache, 0, Shape.MaxSeq, q, reusable),
                "capture position past max");
            AssertThrows<ArgumentException>(() => attention.Capture(cache, 0, 0, new float[3], reusable),
                "capture query length");
            var otherShape = new ModelConfig(Hidden: 32, Layers: 1, Heads: 2, KvHeads: 1, HeadDim: 16, Ffn: 64, Vocab: 50, MaxSeq: 16);
            StepAttentionCapture wrongCapture = new StepTrace(otherShape, 0, 2).AttentionCapture!;
            AssertThrows<ArgumentException>(() => attention.Capture(cache, 0, 0, q, wrongCapture),
                "capture head count mismatch");
            AssertThrows<ArgumentNullException>(() => attention.CapturePaged(null!, 0, 0, q, reusable),
                "null paged sequence rejected");
        }

        private static void TestTraceCapture()
        {
            int[] prefix = { 2, 5, 8, 1 };
            int token = 4;
            float[] plain = ForwardWith(prefix, token, null);
            var baselineTrace = new StepTrace(Shape, attentionCaptureLayer: 1, attentionTopK: 3);
            float[] tracedLogits = ForwardWith(prefix, token, null, baselineTrace);
            Assert(!LogitsDiffer(plain, tracedLogits), "trace-only preserves logits exactly");
            Assert(baselineTrace.LayerCount == Shape.Layers && baselineTrace.HeadCount == Shape.Heads, "trace dimensions");
            Assert(baselineTrace.AttentionCaptureLayer == 1 && baselineTrace.AttentionCapture is not null &&
                   baselineTrace.AttentionCapture!.Layer == 1, "attention capture layer 1");
            AssertAttentionCaptureShape(baselineTrace.AttentionCapture, 1, prefix.Length, 3, "baseline trace capture");
            for (int layer = 0; layer < Shape.Layers; layer++)
            {
                Assert(baselineTrace.ResidualAfterAttention[layer] > 0f &&
                       float.IsFinite(baselineTrace.ResidualAfterAttention[layer]), "baseline attention residual norm");
                Assert(baselineTrace.ResidualAfterMlp[layer] > 0f &&
                       float.IsFinite(baselineTrace.ResidualAfterMlp[layer]), "baseline MLP residual norm");
            }
            AssertNoGateEffect(baselineTrace, "baseline trace");

            var gateIntervention = new StepIntervention(Shape);
            gateIntervention.SetHeadGate(0, 0, 0f);
            var gateTrace = new StepTrace(Shape);
            float[] gatedLogits = ForwardWith(prefix, token, gateIntervention, gateTrace);
            Assert(LogitsDiffer(plain, gatedLogits), "head gate changes logits");
            Assert(gateTrace.AttentionCapture is null && gateTrace.AttentionCaptureLayer is null,
                "no attention capture requested on gate trace");
            for (int layer = 0; layer < Shape.Layers; layer++)
            {
                for (int head = 0; head < Shape.Heads; head++)
                {
                    int index = layer * Shape.Heads + head;
                    float before = gateTrace.HeadNormsBeforeGates[index];
                    float after = gateTrace.HeadNormsAfterGates[index];
                    Assert(before > 0f && float.IsFinite(before), "head norm before positive");
                    if (layer == 0 && head == 0) Assert(after == 0f, "suppressed head norm is zero");
                    else Assert(after == before, "ungated head norm unchanged");
                }
            }

            var vector = new float[Shape.Hidden];
            for (int i = 0; i < vector.Length; i++) vector[i] = ((i % 9) - 4) * 0.01f;
            var plainTrace = new StepTrace(Shape);
            ForwardWith(prefix, token, null, plainTrace);
            var mlpIntervention = new StepIntervention(Shape);
            mlpIntervention.SetResidual(0, ResidualSite.PostMlp, vector);
            var mlpTrace = new StepTrace(Shape);
            float[] mlpLogits = ForwardWith(prefix, token, mlpIntervention, mlpTrace);
            Assert(LogitsDiffer(plain, mlpLogits), "post-MLP residual changes logits");
            Assert(mlpTrace.ResidualAfterAttention[0] == plainTrace.ResidualAfterAttention[0],
                "post-MLP steering leaves layer 0 attention residual norm unchanged");
            Assert(mlpTrace.ResidualAfterMlp[0] != plainTrace.ResidualAfterMlp[0],
                "post-MLP steering changes layer 0 MLP residual norm");

            var attentionIntervention = new StepIntervention(Shape);
            attentionIntervention.SetResidual(0, ResidualSite.PostAttention, vector);
            var attentionTrace = new StepTrace(Shape);
            ForwardWith(prefix, token, attentionIntervention, attentionTrace);
            Assert(attentionTrace.ResidualAfterAttention[0] != plainTrace.ResidualAfterAttention[0],
                "post-attention steering changes layer 0 attention residual norm");
        }

        private static void TestSessionOneStepIntervention()
        {
            var sessionBuilt = BuildSession(new TokenStepOptions
            {
                Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 21, AttentionCaptureLayer = 0, AttentionCaptureTopK = 3,
            });
            var controlBuilt = BuildSession(new TokenStepOptions
            {
                Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 21,
            });
            try
            {
                TokenStepSession session = sessionBuilt.Session;
                TokenStepSession control = controlBuilt.Session;
                Assert(session.CapturesStepTrace, "trace capture defaults on");
                Assert(session.AttentionCaptureLayer == 0, "capture layer from options");
                Assert(session.PendingIntervention is null && !session.IsInterventionPersistent,
                    "no pending intervention initially");

                var intervention = new StepIntervention(Shape);
                intervention.SetHeadGate(0, 0, 0f);
                session.SetIntervention(intervention);
                Assert(ReferenceEquals(session.PendingIntervention, intervention) && !session.IsInterventionPersistent,
                    "pending one-step intervention registered");

                TokenStepResult result = session.Commit(5);
                TokenStepResult controlResult = control.Commit(5);
                Assert(result.Trace is not null, "first step trace captured");
                StepTrace trace = result.Trace!;
                Assert(ReferenceEquals(session.ActiveBranch.LastTrace, trace), "branch stores last trace");
                Assert(trace.HeadNormsBeforeGates[0] > 0f && trace.HeadNormsAfterGates[0] == 0f,
                    "head gate suppressed in trace");
                for (int layer = 0; layer < Shape.Layers; layer++)
                {
                    for (int head = 0; head < Shape.Heads; head++)
                    {
                        if (layer == 0 && head == 0) continue;
                        int index = layer * Shape.Heads + head;
                        Assert(trace.HeadNormsBeforeGates[index] == trace.HeadNormsAfterGates[index],
                            "other head norms unchanged by gate");
                    }
                }
                AssertAttentionCaptureShape(trace.AttentionCapture, 0, 2, 3, "session first step capture");
                Assert(controlResult.Trace is not null, "control trace captured");
                AssertNoGateEffect(controlResult.Trace!, "control first step");
                Assert(session.PendingIntervention is null && !session.IsInterventionPersistent,
                    "one-step intervention consumed after forward");
                Assert(LogitsDiffer(DistributionLogits(result.NextDistribution!), DistributionLogits(controlResult.NextDistribution!)),
                    "steering changes first next-token distribution");

                TokenStepResult second = session.Commit(6);
                Assert(second.Trace is not null && ReferenceEquals(session.ActiveBranch.LastTrace, second.Trace),
                    "second step trace attached");
                AssertNoGateEffect(second.Trace!, "second step after consumption");
                AssertAttentionCaptureShape(second.Trace!.AttentionCapture, 0, 3, 3, "second step capture");

                session.AttentionCaptureLayer = 1;
                TokenStepResult third = session.Commit(4);
                Assert(third.Trace is not null && third.Trace!.AttentionCaptureLayer == 1 &&
                       third.Trace.AttentionCapture is not null && third.Trace.AttentionCapture!.Layer == 1,
                    "capture layer switched to 1");
                AssertAttentionCaptureShape(third.Trace!.AttentionCapture, 1, 4, 3, "third step capture");

                session.AttentionCaptureLayer = null;
                TokenStepResult fourth = session.Commit(7);
                Assert(fourth.Trace is not null && fourth.Trace!.AttentionCapture is null &&
                       fourth.Trace.AttentionCaptureLayer is null, "capture disabled when layer is null");
                AssertThrows<ArgumentOutOfRangeException>(() => session.AttentionCaptureLayer = Shape.Layers,
                    "capture layer above range rejected");
                AssertThrows<ArgumentOutOfRangeException>(() => session.AttentionCaptureLayer = -1,
                    "negative capture layer rejected");
                Assert(session.AttentionCaptureLayer is null, "rejected capture layer leaves previous value");

                var validPending = new StepIntervention(Shape);
                session.SetIntervention(validPending);
                var wrongIntervention = new StepIntervention(Shape with { Layers = 1 });
                AssertThrows<ArgumentException>(() => session.SetIntervention(wrongIntervention),
                    "wrong intervention shape rejected");
                Assert(ReferenceEquals(session.PendingIntervention, validPending),
                    "rejected intervention leaves pending unchanged");
                session.ClearIntervention();
                Assert(session.PendingIntervention is null && !session.IsInterventionPersistent, "clear intervention");

                session.SetIntervention(new StepIntervention(Shape));
                session.Dispose();
                AssertThrows<ObjectDisposedException>(() => session.SetIntervention(null), "disposed set intervention rejected");
                AssertThrows<ObjectDisposedException>(() => session.ClearIntervention(), "disposed clear intervention rejected");
                AssertThrows<ObjectDisposedException>(() => session.AttentionCaptureLayer = 0, "disposed capture layer rejected");
            }
            finally
            {
                sessionBuilt.Session.Dispose();
                controlBuilt.Session.Dispose();
            }
        }

        private static void TestSessionTokenControls()
        {
            TokenStepOptions options = new TokenStepOptions { Temperature = 0.7, TopP = 0.8, TopK = 5, Seed = 41 };
            var built = BuildSession(options);
            try
            {
                TokenStepSession session = built.Session;
                TokenStepBranch root = session.ActiveBranch;
                StepDistribution initial = root.CurrentDistribution!;
                int topToken = initial.TopCandidates[0].TokenId;
                int secondToken = initial.TopCandidates[1].TokenId;
                double topLogit = initial.TopCandidates[0].Logit;
                double secondLogit = initial.TopCandidates[1].Logit;
                double delta = (secondLogit - topLogit) + 2.0;

                session.SetTokenControls(new Dictionary<int, double> { [secondToken] = delta }, null);
                Assert(session.HasTokenControls && !session.IsTokenControlsPersistent, "token controls active");
                StepDistribution biased = root.CurrentDistribution!;
                Assert(biased.TopCandidates[0].TokenId == secondToken, "bias moves token to rank 0");
                AssertEqual(biased.TopCandidates[0].Logit, secondLogit + delta, "biased logit", 1e-4);
                Assert(biased.TopCandidates[0].SamplingProbability > 0.5, "strong bias raises sampling probability");

                session.ConfigureSampling(0.7, 0.8, 5);
                session.ConfigureSampling(0.7, 0.8, 5);
                AssertEqual(root.CurrentDistribution!.TopCandidates[0].Logit, secondLogit + delta,
                    "sampling reconfigure preserves a single bias application", 1e-4);
                Assert(root.CurrentDistribution.TopCandidates[0].TokenId == secondToken, "biased rank persists");

                StepDistribution beforeInvalid = root.CurrentDistribution;
                AssertThrows<ArgumentOutOfRangeException>(() =>
                    session.SetTokenControls(new Dictionary<int, double> { [Shape.Vocab] = 1.0 }, null),
                    "out-of-range bias token rejected");
                AssertThrows<ArgumentOutOfRangeException>(() =>
                    session.SetTokenControls(new Dictionary<int, double> { [topToken] = double.NaN }, null),
                    "NaN bias rejected");
                Assert(ReferenceEquals(root.CurrentDistribution, beforeInvalid) && session.HasTokenControls,
                    "invalid bias leaves distribution and controls unchanged");

                var controlBuilt = BuildSession(options);
                try
                {
                    TokenStepResult forced = session.Commit(secondToken);
                    TokenStepResult controlResult = controlBuilt.Session.Commit(secondToken);
                    Assert(!session.HasTokenControls && !session.IsTokenControlsPersistent,
                        "one-step token controls consumed by the forward");
                    Assert(forced.NextDistribution is not null, "post-step distribution present");
                    AssertEqual(MaxAbsDiff(DistributionLogits(forced.NextDistribution!), DistributionLogits(controlResult.NextDistribution!)),
                        0.0, "post-step logits match control", 0.0);
                    AssertEqual(forced.NextDistribution!.TopCandidates[0].TokenId,
                        controlResult.NextDistribution!.TopCandidates[0].TokenId, "post-step rank matches control");
                    AssertEqual(forced.NextDistribution.TopCandidates[0].SamplingProbability,
                        controlResult.NextDistribution.TopCandidates[0].SamplingProbability,
                        "post-step sampling probability matches control", 1e-12);
                }
                finally
                {
                    controlBuilt.Session.Dispose();
                }

                int newTop = session.ActiveBranch.CurrentDistribution!.TopCandidates[0].TokenId;
                session.SetTokenControls(null, new[] { newTop });
                Assert(session.HasTokenControls, "suppression control recorded");
                StepDistribution suppressed = session.ActiveBranch.CurrentDistribution!;
                Assert(suppressed.GreedyTokenId != newTop, "suppressed token leaves greedy id");
                Assert(suppressed.TopCandidates[0].TokenId != newTop, "suppressed token leaves rank 0");
                Assert(suppressed.TryGetCandidate(newTop, out StepCandidate suppressedCandidate) &&
                       suppressedCandidate.SamplingProbability == 0.0 && !suppressedCandidate.IncludedInSampling,
                    "suppressed token has zero sampling mass");
                session.ConfigureSampling(0.0, 0.8, 5);
                StepDistribution greedySuppressed = session.ActiveBranch.CurrentDistribution!;
                Assert(greedySuppressed.Temperature == 0.0, "greedy temperature applied");
                Assert(greedySuppressed.GreedyTokenId != newTop, "greedy id avoids suppressed token");
                Assert(greedySuppressed.TopCandidates[0].TokenId != newTop, "greedy rank avoids suppressed token");
                TokenStepResult sampled = session.SampleAndCommit();
                Assert(sampled.WasSampled && sampled.TokenId != newTop, "greedy sampling skips suppressed token");
                Assert(!session.HasTokenControls, "suppressed controls consumed after sample");

                int persistentToken = session.ActiveBranch.CurrentDistribution!.TopCandidates[0].TokenId;
                session.SetTokenControls(new Dictionary<int, double> { [persistentToken] = 5.0 }, null, persistent: true);
                Assert(session.HasTokenControls && session.IsTokenControlsPersistent, "persistent controls active");
                TokenStepResult persistentResult = session.SampleAndCommit();
                AssertEqual(persistentResult.TokenId, persistentToken, "persistent bias chooses biased token");
                Assert(session.HasTokenControls && session.IsTokenControlsPersistent, "persistent controls retained after commit");
                Assert(session.ActiveBranch.CurrentDistribution!.TopCandidates[0].TokenId == persistentToken,
                    "persistent bias applies to the next distribution");
                Assert(session.ActiveBranch.CurrentDistribution.TryGetCandidate(persistentToken, out StepCandidate beforeClear),
                    "biased candidate lookup");
                session.ClearTokenControls();
                Assert(!session.HasTokenControls && !session.IsTokenControlsPersistent, "token controls cleared");
                Assert(session.ActiveBranch.CurrentDistribution!.TryGetCandidate(persistentToken, out StepCandidate afterClear),
                    "unbiased candidate lookup");
                AssertEqual(beforeClear.Logit - afterClear.Logit, 5.0, "clear removes exactly the applied bias", 1e-4);
                AssertThrows<ArgumentException>(() =>
                    session.SetTokenControls(null, Enumerable.Range(0, Shape.Vocab).ToArray()),
                    "suppressing every token rejected");
                Assert(!session.HasTokenControls, "rejected suppression leaves controls clear");
            }
            finally
            {
                built.Session.Dispose();
            }
        }

        private static void TestSessionPersistentAndDisabledTrace()
        {
            var built = BuildSession(new TokenStepOptions { Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 31 });
            try
            {
                TokenStepSession session = built.Session;
                var intervention = new StepIntervention(Shape);
                intervention.SetHeadGate(1, 2, 0f);
                session.SetIntervention(intervention, persistent: true);
                TokenStepResult first = session.Commit(4);
                Assert(first.Trace is not null, "persistent first trace");
                Assert(first.Trace!.HeadNormsBeforeGates[Shape.Heads + 2] > 0f &&
                       first.Trace.HeadNormsAfterGates[Shape.Heads + 2] == 0f, "persistent gate applied step 1");
                Assert(ReferenceEquals(session.PendingIntervention, intervention) && session.IsInterventionPersistent,
                    "persistent pending kept after first step");
                TokenStepResult second = session.Commit(5);
                Assert(second.Trace is not null && second.Trace!.HeadNormsAfterGates[Shape.Heads + 2] == 0f,
                    "persistent gate applied step 2");
                session.ClearIntervention();
                Assert(session.PendingIntervention is null && !session.IsInterventionPersistent, "clear persistent intervention");
                TokenStepResult third = session.Commit(6);
                Assert(third.Trace is not null, "post-clear trace");
                AssertNoGateEffect(third.Trace!, "post-clear step");
            }
            finally
            {
                built.Session.Dispose();
            }

            var blockedBuilt = BuildSession(new TokenStepOptions { Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 32 });
            try
            {
                TokenStepSession session = blockedBuilt.Session;
                session.Commit(ToToken('b'));
                session.Commit(ToToken('a'));
                var pending = new StepIntervention(Shape);
                pending.SetHeadGate(0, 0, 0f);
                session.SetIntervention(pending);
                AssertThrows<OutputBlockedException>(() => session.Commit(ToToken('d')), "gate blocks forbidden token");
                Assert(ReferenceEquals(session.PendingIntervention, pending), "blocked commit leaves pending intervention");
                Assert(session.ActiveBranch.Text == "ba" && session.ActiveBranch.GeneratedTokens.Count == 2,
                    "blocked commit leaves branch state unchanged");
                TokenStepResult allowed = session.Commit(ToToken('c'));
                Assert(allowed.Trace is not null, "allowed commit traced");
                Assert(allowed.Trace!.HeadNormsBeforeGates[0] > 0f && allowed.Trace.HeadNormsAfterGates[0] == 0f,
                    "allowed commit applies pending gate");
                Assert(session.PendingIntervention is null, "allowed commit consumes pending intervention");
            }
            finally
            {
                blockedBuilt.Session.Dispose();
            }

            var disabledBuilt = BuildSession(new TokenStepOptions
            {
                CaptureStepTrace = false, Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 33,
            });
            var disabledControlBuilt = BuildSession(new TokenStepOptions
            {
                CaptureStepTrace = false, Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 33,
            });
            try
            {
                TokenStepSession disabled = disabledBuilt.Session;
                TokenStepSession control = disabledControlBuilt.Session;
                Assert(!disabled.CapturesStepTrace, "trace capture disabled by option");
                var intervention = new StepIntervention(Shape);
                intervention.SetHeadGate(0, 0, 0f);
                disabled.SetIntervention(intervention);
                TokenStepResult result = disabled.Commit(4);
                Assert(result.Trace is null && disabled.ActiveBranch.LastTrace is null,
                    "disabled trace leaves result and branch trace null");
                Assert(disabled.PendingIntervention is null, "intervention consumed even without trace");
                TokenStepResult controlResult = control.Commit(4);
                Assert(LogitsDiffer(DistributionLogits(result.NextDistribution!), DistributionLogits(controlResult.NextDistribution!)),
                    "steering still applied when trace capture is disabled");
            }
            finally
            {
                disabledBuilt.Session.Dispose();
                disabledControlBuilt.Session.Dispose();
            }

            var stopBuilt = BuildSession(new TokenStepOptions
            {
                StopTokens = new[] { 25 }, Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 34,
            });
            try
            {
                TokenStepResult stopResult = stopBuilt.Session.Commit(25);
                Assert(stopResult.IsCompleted && stopResult.StopReason == "stop-token" && stopResult.Trace is null &&
                       stopBuilt.Session.ActiveBranch.LastTrace is null, "stop-token completion has no trace");
            }
            finally
            {
                stopBuilt.Session.Dispose();
            }

            AssertThrows<ArgumentOutOfRangeException>(() =>
                BuildSession(new TokenStepOptions { AttentionCaptureTopK = 0 }), "zero attention capture topK rejected");
            AssertThrows<ArgumentOutOfRangeException>(() =>
                BuildSession(new TokenStepOptions { AttentionCaptureLayer = Shape.Layers }),
                "attention capture layer at limit rejected");
            AssertThrows<ArgumentOutOfRangeException>(() =>
                BuildSession(new TokenStepOptions { AttentionCaptureLayer = -1 }),
                "negative attention capture layer rejected");
        }
    }
}
