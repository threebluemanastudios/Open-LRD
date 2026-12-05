using System;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Tools;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class IncrementalReferenceTests
    {
        public static void RunAll()
        {
            Run("Reference: incremental logits equal the full forward for 1..64 tokens", MatchesFullForward());
            Run("Reference: captured prefix replays the same suffix logits", PrefixReplayMatchesColdPrefill());
            Run("Reference: incremental logits match the runtime fp32 cache", MatchesRuntime());
        }

        private static ModelConfig TinyConfig() =>
            new ModelConfig(Hidden: 64, Layers: 2, Heads: 4, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 128, MaxSeq: 64, RotaryDims: 8);

        private static DecoderWeights TinyWeights(int seed = 1234) =>
            DecoderWeights.Random(TinyConfig(), new Random(seed));

        private static Action MatchesFullForward()
        {
            return () =>
            {
                DecoderWeights weights = TinyWeights();
                var reference = new IncrementalReference(weights, TinyConfig().MaxSeq);
                var rng = new Random(99);
                for (int n = 1; n <= 64; n++)
                {
                    var tokens = new int[n];
                    for (int i = 0; i < n; i++) tokens[i] = rng.Next(weights.Config.Vocab);

                    float[][] full = IncrementalReference.FullForward(weights, tokens);
                    reference.Reset();
                    for (int p = 0; p < n; p++)
                    {
                        float[] incremental = (float[])reference.Forward(tokens[p], p).Clone();
                        double error = RelativeError(full[p], incremental);
                        Assert(error <= 1e-4, $"Token {p} of {n}: relative error {error:E3} exceeds 1e-4.");
                    }
                }
            };
        }

        private static Action PrefixReplayMatchesColdPrefill()
        {
            return () =>
            {
                DecoderWeights weights = TinyWeights(7);
                var reference = new IncrementalReference(weights);
                var rng = new Random(11);
                var prefix = new int[16];
                var suffix = new int[12];
                var all = new int[prefix.Length + suffix.Length];
                for (int i = 0; i < prefix.Length; i++) prefix[i] = rng.Next(weights.Config.Vocab);
                for (int i = 0; i < suffix.Length; i++) suffix[i] = rng.Next(weights.Config.Vocab);
                prefix.CopyTo(all, 0);
                suffix.CopyTo(all, prefix.Length);

                float[] cold = reference.Prefill(all);
                ReferencePrefix snapshot = reference.CapturePrefix(prefix);
                Assert(snapshot.Length == prefix.Length, "The snapshot must cover exactly the prefix.");
                Assert(snapshot.Tokens.Count == prefix.Length, "The snapshot must retain the prefix token ids.");
                for (int i = 0; i < prefix.Length; i++)
                    Assert(snapshot.Tokens[i] == prefix[i], "The snapshot token ids must match the prefix.");

                float[] warm = reference.PrefillWithPrefix(snapshot, suffix);
                Assert(reference.Length == all.Length, "The warm run must end at the full prompt length.");
                double error = RelativeError(cold, warm);
                Assert(error <= 1e-6, $"Prefix replay changed the logits (relative error {error:E3}).");
            };
        }

        private static Action MatchesRuntime()
        {
            return () =>
            {
                DecoderWeights weights = TinyWeights(42);
                var reference = new IncrementalReference(weights);
                var runtime = new Decoder(weights, KvMode.Fp32, 1);
                var rng = new Random(5);
                var tokens = new int[32];
                for (int i = 0; i < tokens.Length; i++) tokens[i] = rng.Next(weights.Config.Vocab);

                reference.Reset();
                for (int p = 0; p < tokens.Length; p++)
                {
                    float[] expected = (float[])runtime.Forward(tokens[p], p).Clone();
                    float[] actual = (float[])reference.Forward(tokens[p], p).Clone();
                    double error = RelativeError(expected, actual);
                    Assert(error <= 1e-3, $"Token {p}: reference/runtime relative error {error:E3} exceeds 1e-3.");
                }
            };
        }

        private static double RelativeError(float[] expected, float[] actual)
        {
            double diff = 0, scale = 0;
            for (int i = 0; i < expected.Length; i++)
            {
                double d = (double)actual[i] - expected[i];
                diff += d * d;
                scale += (double)expected[i] * expected[i];
            }
            return Math.Sqrt(diff) / Math.Max(Math.Sqrt(scale), 1e-6);
        }
    }
}
