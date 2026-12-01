using System;
using OPEN_LRD.Reasoning.Inference;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class BatchRopeTests
    {
        internal static void RunAll()
        {
            Run("Batch RoPE: partial rotary matches single decode", PartialRotaryMatchesSingle());
            Run("Batch RoPE: long positions stay inside the effective rotary table", LongPositionMatchesSingle());
            Run("Batch RoPE: dimensions past EffectiveRotaryDims pass through unchanged", PassThroughDimensionsUnchanged());
        }

        private static ModelConfig Shape(int rotary, int maxSeq = 64) =>
            new ModelConfig(Hidden: 128, Layers: 2, Heads: 8, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 50, MaxSeq: maxSeq, RotaryDims: rotary);

        private static int[] Tokens(ModelConfig cfg, int count, int seed)
        {
            Random random = new Random(seed);
            int[] tokens = new int[count];
            for (int i = 0; i < tokens.Length; i++) tokens[i] = random.Next(cfg.Vocab);
            return tokens;
        }

        private static float[] LastTokenViaBatch(DecoderWeights weights, ModelConfig cfg, int[] tokens, int blockSize)
        {
            PagedKvSequence sequence = new PagedKvSequence(new KvBlockPool(cfg, KvMode.Fp32, blockSize, 32));
            new Decoder(weights, sequence, blocks: 2).Prefill(tokens.AsSpan(0, tokens.Length - 1));
            return new BatchDecoder(weights, new[] { sequence }, blocks: 2)
                .Forward(new[] { tokens[tokens.Length - 1] })[0];
        }

        private static void AssertSameBits(float[] actual, float[] expected, string message)
        {
            Assert(actual.Length == expected.Length, message + ": length");
            for (int i = 0; i < actual.Length; i++)
                Assert(BitConverter.SingleToInt32Bits(actual[i]) == BitConverter.SingleToInt32Bits(expected[i]),
                    message + $": logit {i} differs");
        }

        private static Action PartialRotaryMatchesSingle()
        {
            return () =>
            {
                ModelConfig cfg = Shape(8); // 8 of 16 dims: the old HeadDim/2 loop rotated all of them.
                DecoderWeights weights = DecoderWeights.Random(cfg, new Random(201));
                int[] tokens = Tokens(cfg, 17, 202);
                float[] expected = new Decoder(weights).Prefill(tokens);
                AssertSameBits(LastTokenViaBatch(weights, cfg, tokens, blockSize: 8), expected,
                    "partial RoPE batch decode should match single decode");
            };
        }

        private static Action LongPositionMatchesSingle()
        {
            return () =>
            {
                ModelConfig cfg = Shape(8); // pairs = 4; the stale HeadDim/2 stride would read past the table at pos 40.
                DecoderWeights weights = DecoderWeights.Random(cfg, new Random(203));
                int[] tokens = Tokens(cfg, 41, 204);
                float[] expected = new Decoder(weights).Prefill(tokens);
                AssertSameBits(LastTokenViaBatch(weights, cfg, tokens, blockSize: 8), expected,
                    "position 40 must stay within the EffectiveRotaryDims table");
            };
        }

        private static Action PassThroughDimensionsUnchanged()
        {
            return () =>
            {
                ModelConfig cfg = Shape(8, maxSeq: 4);
                RopeSpec.Standard.BuildTables(cfg, out float[] cos, out float[] sin);
                const int heads = 2;
                float[] vector = new float[heads * cfg.HeadDim];
                for (int i = 0; i < vector.Length; i++) vector[i] = i + 1f;
                float[] before = (float[])vector.Clone();

                BatchDecoder.Rope(vector.AsSpan(), heads, pos: 2, cfg, cos, sin);

                bool rotated = false;
                for (int h = 0; h < heads; h++)
                {
                    int off = h * cfg.HeadDim;
                    for (int i = 0; i < cfg.EffectiveRotaryDims; i++)
                        if (BitConverter.SingleToInt32Bits(vector[off + i]) != BitConverter.SingleToInt32Bits(before[off + i]))
                            rotated = true;
                    for (int i = cfg.EffectiveRotaryDims; i < cfg.HeadDim; i++)
                        Assert(BitConverter.SingleToInt32Bits(vector[off + i]) == BitConverter.SingleToInt32Bits(before[off + i]),
                            $"head {h} dimension {i} should pass through RoPE unchanged");
                }
                Assert(rotated, "the leading rotary dimensions should change");
            };
        }
    }
}
