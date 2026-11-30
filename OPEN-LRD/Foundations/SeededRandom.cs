using System;

namespace OPEN_LRD.Foundations
{
    /// <summary>
    /// Seeded pseudo-random generator (xoshiro256**, seeded with SplitMix64). Implemented in-repo so that
    /// output is identical on every runtime. The same seed always gives the same sequence. Not thread-safe.
    /// </summary>
    public sealed class SeededRandom
    {
        private ulong s0, s1, s2, s3;

        /// <summary>Creates a generator. The same seed always gives the same sequence.</summary>
        /// <param name="seed">Seed. Expanded with SplitMix64.</param>
        public SeededRandom(ulong seed)
        {
            ulong z = seed;
            s0 = SplitMix(ref z);
            s1 = SplitMix(ref z);
            s2 = SplitMix(ref z);
            s3 = SplitMix(ref z);
        }

        /// <summary>Next raw 64-bit output (xoshiro256**).</summary>
        public ulong NextUInt64()
        {
            ulong result = Rotl(s1 * 5, 7) * 9;
            ulong t = s1 << 17;
            s2 ^= s0;
            s3 ^= s1;
            s1 ^= s2;
            s0 ^= s3;
            s2 ^= t;
            s3 = Rotl(s3, 45);
            return result;
        }

        /// <summary>Uniform double in [0, 1) with 53 bits of precision.</summary>
        public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

        private static ulong Rotl(ulong x, int k) => (x << k) | (x >> (64 - k));

        private static ulong SplitMix(ref ulong state)
        {
            ulong z = state += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}
