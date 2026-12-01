using System;
using System.IO;
using OPEN_LRD.Reasoning.Inference;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PrefixCacheLeakTests
    {
        internal static void RunAll()
        {
            Run("Prefix cache: malformed spill lookups never allocate a pool block", MalformedLookupDoesNotLeak());
            Run("Prefix cache: valid disk hits still restore exactly one block", ValidDiskHitStillRestores());
        }

        private static ModelConfig Shape =>
            new ModelConfig(Hidden: 128, Layers: 1, Heads: 8, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 50, MaxSeq: 64);

        private static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "prefix-leak-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void AssertSameBits(float[] actual, float[] expected, string message)
        {
            Assert(actual.Length == expected.Length, message + ": length");
            for (int i = 0; i < actual.Length; i++)
                Assert(BitConverter.SingleToInt32Bits(actual[i]) == BitConverter.SingleToInt32Bits(expected[i]),
                    message + $": logit {i} differs");
        }

        private static Action MalformedLookupDoesNotLeak()
        {
            return () =>
            {
                string dir = TempDir();
                try
                {
                    ModelConfig cfg = Shape;
                    PrefixCache spill = new PrefixCache(cfg, KvMode.Fp32, 4, 1 << 20, dir);
                    KvBlock malformed = new KvBlock(777, PrefixCache.Seed, KvMode.Fp32, cfg, count: 3);
                    for (int i = 0; i < malformed.Tokens.Length; i++) malformed.Tokens[i] = i + 1;
                    spill.Insert(malformed);

                    KvBlockPool pool = new KvBlockPool(cfg, KvMode.Fp32, 4, 2);
                    PagedPrefixIndex index = new PagedPrefixIndex(pool, 2, spill);
                    int before = pool.FreeCount;
                    void Lookup() => index.TryGet(777, new[] { 1, 2, 3 }, PrefixCache.Seed, out _, out _);

                    for (int attempt = 0; attempt < 5; attempt++)
                        AssertThrows<ArgumentException>(Lookup, "a short-token spill lookup should be rejected");
                    Assert(pool.FreeCount == before, "failed lookups must not consume pool blocks");
                }
                finally { Directory.Delete(dir, recursive: true); }
            };
        }

        private static Action ValidDiskHitStillRestores()
        {
            return () =>
            {
                string dir = TempDir();
                try
                {
                    ModelConfig cfg = Shape;
                    int[] tokens = { 9, 8, 7, 6 };
                    ulong hash = PrefixCache.ChainHash(PrefixCache.Seed, tokens);
                    PrefixCache spill = new PrefixCache(cfg, KvMode.Fp32, 4, 1 << 20, dir);
                    KvBlock block = new KvBlock(hash, PrefixCache.Seed, KvMode.Fp32, cfg, 4);
                    tokens.CopyTo(block.Tokens, 0);
                    for (int i = 0; i < block.Logits.Length; i++) block.Logits[i] = i * 0.25f;
                    spill.Insert(block);

                    KvBlockPool pool = new KvBlockPool(cfg, KvMode.Fp32, 4, 2);
                    PagedPrefixIndex index = new PagedPrefixIndex(pool, 2, spill);
                    int before = pool.FreeCount;
                    bool hit = index.TryGet(hash, tokens, PrefixCache.Seed, out int physical, out float[] logits);
                    Assert(hit && physical >= 0, "the valid spill entry should be restored");
                    Assert(pool.FreeCount == before - 1, "a restored block should be pinned by the index");
                    Assert(index.Stats.DiskHits == 1, "the hit should be counted as a disk hit");
                    AssertSameBits(logits, block.Logits, "restored logits");
                }
                finally { Directory.Delete(dir, recursive: true); }
            };
        }
    }
}
