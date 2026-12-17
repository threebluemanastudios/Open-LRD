using System;
using OPEN_LRD.Foundations;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>
    /// Seeded token sampler with temperature and nucleus (top-p) filtering. Uses an in-repo xoshiro256**
    /// generator, so output is reproducible on any runtime. Not thread-safe.
    /// </summary>
    public sealed class Sampler
    {
        /// <summary>Default temperature from the Reasoning Cache plan (D3).</summary>
        public const double DefaultTemperature = 0.7;

        /// <summary>Default nucleus probability from the Reasoning Cache plan (D3).</summary>
        public const double DefaultTopP = 0.8;

        private readonly SeededRandom _rng;

        /// <summary>Creates a sampler. The same seed always gives the same sequence.</summary>
        /// <param name="seed">Seed. Expanded with SplitMix64.</param>
        public Sampler(ulong seed)
        {
            _rng = new SeededRandom(seed);
        }

        /// <summary>Next raw 64-bit output (xoshiro256**).</summary>
        public ulong NextUInt64() => _rng.NextUInt64();

        /// <summary>Uniform double in [0, 1) with 53 bits of precision.</summary>
        public double NextDouble() => _rng.NextDouble();

        /// <summary>
        /// Samples a token from the logits. Probabilities are softmax(logits / temperature), restricted to the
        /// smallest set of highest-probability tokens whose mass reaches <paramref name="topP"/>, then renormalized.
        /// Ties in probability are broken by lower index, so the result is deterministic.
        /// </summary>
        /// <param name="logits">Unnormalized scores, at least one value, all finite.</param>
        /// <param name="temperature">Non-negative temperature. Zero selects the argmax greedily (ties choose the lowest index).</param>
        /// <param name="topP">Nucleus mass in (0, 1]. Ignored when temperature is zero.</param>
        /// <returns>The sampled token index.</returns>
        public int Sample(ReadOnlySpan<float> logits, double temperature = DefaultTemperature, double topP = DefaultTopP)
        {
            int best = TokenSamplingMath.ValidateAndFindBest(logits, temperature, topP);
            if (temperature == 0)
            {
                return best;
            }
            TokenSamplingMath.ComputeFiltered(logits, temperature, topP, best,
                out double[] prob, out int[] order, out int keep, out double cumulative);
            return TokenSamplingMath.DrawFromFiltered(order, prob, keep, cumulative, NextDouble());
        }

    }
}
