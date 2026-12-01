using System;
using OPEN_LRD.Reasoning.Inference;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class BatchSequenceValidationTests
    {
        internal static void RunAll()
        {
            Run("Batch validation: null, empty, and mixed sequence lists are rejected", InvalidListsAreRejected());
        }

        private static Action InvalidListsAreRejected()
        {
            return () =>
            {
                ModelConfig cfg = new ModelConfig(Hidden: 128, Layers: 1, Heads: 8, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 50, MaxSeq: 32);
                DecoderWeights weights = DecoderWeights.Random(cfg, new Random(211));
                KvBlockPool pool = new KvBlockPool(cfg, KvMode.Fp32, 8, 4);
                KvBlockPool other = new KvBlockPool(cfg, KvMode.Fp32, 8, 4);
                PagedKvSequence valid = new PagedKvSequence(pool);

                AssertThrows<ArgumentNullException>(() => new BatchDecoder(weights, null!),
                    "a null sequence list should throw ArgumentNullException");
                AssertThrows<ArgumentException>(() => new BatchDecoder(weights, Array.Empty<PagedKvSequence>()),
                    "an empty sequence list should throw ArgumentException");
                AssertThrows<ArgumentException>(() => new BatchDecoder(weights, new PagedKvSequence[] { null!, valid }),
                    "a null first sequence should throw ArgumentException, not NullReferenceException");
                AssertThrows<ArgumentException>(() => new BatchDecoder(weights, new[] { valid, null! }),
                    "a null later sequence should throw ArgumentException, not NullReferenceException");
                AssertThrows<ArgumentException>(() => new BatchDecoder(weights, new[] { valid, new PagedKvSequence(other) }),
                    "sequences from different pools should throw ArgumentException");
            };
        }
    }
}
