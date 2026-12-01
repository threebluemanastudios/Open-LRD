using System;
using OPEN_LRD.Reasoning.Inference;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PagedKvSequenceTests
    {
        internal static void RunAll()
        {
            Run("Paged KV: shared appends cross block boundaries with balanced refcounts", SharedAppendsAreBalanced());
            Run("Paged KV: appended blocks copy on write and release exactly once", SharedAppendCopyOnWriteIsBalanced());
            Run("Paged KV: shared append past the context is rejected without retaining", AppendPastContextRejected());
        }

        private static ModelConfig Shape(int maxSeq) =>
            new ModelConfig(Hidden: 128, Layers: 1, Heads: 8, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 50, MaxSeq: maxSeq);

        private static Action SharedAppendsAreBalanced()
        {
            return () =>
            {
                ModelConfig cfg = Shape(64);
                KvBlockPool pool = new KvBlockPool(cfg, KvMode.Fp32, 8, 8);
                int freeAtStart = pool.FreeCount;
                int first = pool.Allocate();
                int second = pool.Allocate();
                PagedKvSequence sequence = new PagedKvSequence(pool);

                sequence.AppendShared(first);
                sequence.AppendShared(second);
                Assert(sequence.Length == 16 && sequence.Table.Count == 2, "two full blocks were appended");

                float[] kv = new float[cfg.KvDim];
                sequence.Write(0, 16, kv, kv);
                Assert(sequence.Length == 17 && sequence.Table.Count == 3, "writing after the shared blocks allocates a fresh block");
                Assert(pool.RefCount(first) == 2 && pool.RefCount(second) == 2, "sequence and donor both hold a reference");

                PagedKvSequence fork = sequence.Fork();
                sequence.Clear();
                fork.Clear();
                Assert(pool.RefCount(first) == 1 && pool.RefCount(second) == 1, "only the donor references remain");
                pool.Release(first);
                pool.Release(second);
                Assert(pool.FreeCount == freeAtStart, "all borrowed blocks are free again");
            };
        }

        private static Action AppendPastContextRejected()
        {
            return () =>
            {
                ModelConfig cfg = Shape(16);
                KvBlockPool pool = new KvBlockPool(cfg, KvMode.Fp32, 8, 4);
                int freeAtStart = pool.FreeCount;
                int first = pool.Allocate();
                int spare = pool.Allocate();
                PagedKvSequence sequence = new PagedKvSequence(pool);
                sequence.AppendShared(first);
                sequence.AppendShared(spare);
                Assert(sequence.Length == 16, "the sequence fills the context");

                int extra = pool.Allocate();
                AssertThrows<InvalidOperationException>(() => sequence.AppendShared(extra),
                    "an append past MaxSeq should be rejected");
                Assert(pool.RefCount(extra) == 1, "the rejected append must not retain the block");
                Assert(sequence.Length == 16 && sequence.Table.Count == 2, "the sequence is unchanged");

                sequence.Clear();
                pool.Release(first);
                pool.Release(spare);
                pool.Release(extra);
                Assert(pool.FreeCount == freeAtStart, "refcounts remain balanced");
            };
        }

        private static Action SharedAppendCopyOnWriteIsBalanced()
        {
            return () =>
            {
                ModelConfig cfg = Shape(32);
                KvBlockPool pool = new KvBlockPool(cfg, KvMode.Fp32, 8, 4);
                int freeAtStart = pool.FreeCount;
                PagedKvSequence donor = new PagedKvSequence(pool);
                float[] originalKey = new float[cfg.KvDim];
                float[] originalValue = new float[cfg.KvDim];
                Array.Fill(originalKey, 1.25f);
                Array.Fill(originalValue, -2.5f);
                for (int position = 0; position < pool.BlockSize; position++)
                    donor.Write(0, position, originalKey, originalValue);
                int sharedBlock = donor.Table[0];

                PagedKvSequence branch = new PagedKvSequence(pool);
                branch.AppendShared(sharedBlock);
                Assert(pool.RefCount(sharedBlock) == 2, "the donor and appended sequence share one physical block");

                float[] replacementKey = new float[cfg.KvDim];
                float[] replacementValue = new float[cfg.KvDim];
                Array.Fill(replacementKey, 8.0f);
                Array.Fill(replacementValue, 9.0f);
                branch.Write(0, 0, replacementKey, replacementValue);

                int branchBlock = branch.Table[0];
                Assert(branchBlock != sharedBlock, "writing into an appended shared block must copy on write");
                Assert(pool.RefCount(sharedBlock) == 1 && pool.RefCount(branchBlock) == 1,
                    "copy-on-write leaves one owner for each block");
                int firstKeyIndex(int block) => block * cfg.KvHeads * pool.BlockSize * cfg.HeadDim;
                Assert(pool.KeysF[0][firstKeyIndex(sharedBlock)] == 1.25f &&
                       pool.KeysF[0][firstKeyIndex(branchBlock)] == 8.0f,
                    "copy-on-write preserves the donor data and updates only the branch");

                branch.Clear();
                donor.Clear();
                Assert(pool.FreeCount == freeAtStart, "both blocks return to the pool exactly once");
            };
        }
    }
}
