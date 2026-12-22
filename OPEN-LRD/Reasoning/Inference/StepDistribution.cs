using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>
    /// Immutable snapshot of the next-token distribution after one forward pass. Carries raw logits, temperature-1
    /// softmax probabilities, and the temperature/top-p filtered sampling probabilities used to pick the next token.
    /// Instances copy the logits they are built from, so they remain valid after the decoder advances.
    /// </summary>
    public sealed class StepDistribution
    {
        private readonly float[] logits;
        private readonly int[] order;
        private readonly int[] rankByToken;
        private readonly double[] filteredProbability;
        private readonly int keep;
        private readonly double cumulative;
        private readonly int greedyTokenId;
        private readonly double rawMax;
        private readonly double rawSum;
        private readonly IReadOnlyList<StepCandidate> topCandidates;

        private StepDistribution(float[] ownedLogits, double temperature, double topP, int requestedTopK, int best)
        {
            int n = ownedLogits.Length;
            logits = ownedLogits;
            greedyTokenId = best;
            TokenSamplingMath.ComputeFiltered(ownedLogits, temperature, topP, best,
                out filteredProbability, out order, out keep, out cumulative);

            rankByToken = new int[n];
            for (int rank = 0; rank < n; rank++) rankByToken[order[rank]] = rank;

            Temperature = temperature;
            TopP = topP;
            TopK = Math.Min(requestedTopK, n);

            rawMax = ownedLogits[best];
            rawSum = 0.0;
            for (int i = 0; i < n; i++) rawSum += Math.Exp((double)ownedLogits[i] - rawMax);
            double rawEntropy = 0.0;
            for (int i = 0; i < n; i++)
            {
                double p = Math.Exp((double)ownedLogits[i] - rawMax) / rawSum;
                if (p > 0.0) rawEntropy -= p * Math.Log(p);
            }
            RawEntropy = rawEntropy;

            double samplingEntropy = 0.0;
            if (temperature > 0.0)
            {
                for (int rank = 0; rank < keep; rank++)
                {
                    double p = filteredProbability[order[rank]] / cumulative;
                    if (p > 0.0) samplingEntropy -= p * Math.Log(p);
                }
            }
            SamplingEntropy = samplingEntropy;

            double topMass = 0.0;
            for (int rank = 0; rank < TopK; rank++) topMass += SamplingProbabilityAtRank(rank);
            double tail = 0.0;
            for (int rank = TopK; rank < n; rank++) tail += SamplingProbabilityAtRank(rank);
            TopKProbabilityMass = topMass;
            TailSamplingProbability = Math.Max(0.0, tail);

            var candidates = new StepCandidate[TopK];
            for (int rank = 0; rank < TopK; rank++) candidates[rank] = BuildCandidate(rank);
            topCandidates = new ReadOnlyCollection<StepCandidate>(candidates);
        }

        /// <summary>Vocabulary size (number of finite logits).</summary>
        public int VocabSize => logits.Length;

        /// <summary>Temperature used for sampling probabilities (0 selects greedy argmax).</summary>
        public double Temperature { get; }

        /// <summary>Nucleus mass used for sampling probabilities.</summary>
        public double TopP { get; }

        /// <summary>Effective top-K count (requested top-K clamped to the vocabulary size).</summary>
        public int TopK { get; }

        /// <summary>Argmax token id with ties broken by the lower id.</summary>
        public int GreedyTokenId => greedyTokenId;

        /// <summary>Number of tokens inside the top-p cutoff (1 for greedy sampling).</summary>
        public int IncludedCount => keep;

        /// <summary>Top candidates ordered by probability descending, ties broken by lower token id.</summary>
        public IReadOnlyList<StepCandidate> TopCandidates => topCandidates;

        /// <summary>Total sampling probability of the top-K candidates.</summary>
        public double TopKProbabilityMass { get; }

        /// <summary>Total sampling probability of tokens ranked at or below K.</summary>
        public double TailSamplingProbability { get; }

        /// <summary>Shannon entropy in nats of the temperature-1 softmax distribution.</summary>
        public double RawEntropy { get; }

        /// <summary>Shannon entropy in nats of the temperature/top-p filtered, renormalized sampling distribution.</summary>
        public double SamplingEntropy { get; }

        /// <summary>
        /// Builds an immutable distribution from logits. The logits are copied; probabilities and ordering follow the
        /// same algorithm as <see cref="Sampler.Sample(ReadOnlySpan{float}, double, double)"/>.
        /// </summary>
        /// <param name="logits">Unnormalized scores, at least one value, all finite.</param>
        /// <param name="temperature">Non-negative finite temperature. Zero selects greedy argmax.</param>
        /// <param name="topP">Nucleus mass in (0, 1]. Ignored for sampling probabilities when temperature is zero.</param>
        /// <param name="topK">Number of leading candidates to expose, at least 1.</param>
        public static StepDistribution Create(ReadOnlySpan<float> logits, double temperature = Sampler.DefaultTemperature,
            double topP = Sampler.DefaultTopP, int topK = 16)
        {
            if (topK < 1) throw new ArgumentOutOfRangeException(nameof(topK));
            int best = TokenSamplingMath.ValidateAndFindBest(logits, temperature, topP);
            return new StepDistribution(logits.ToArray(), temperature, topP, topK, best);
        }

        /// <summary>Returns the candidate at a zero-based rank.</summary>
        /// <param name="rank">Rank in [0, VocabSize).</param>
        public StepCandidate CandidateAtRank(int rank)
        {
            if ((uint)rank >= (uint)logits.Length) throw new ArgumentOutOfRangeException(nameof(rank));
            return BuildCandidate(rank);
        }

        /// <summary>Looks up a token's ranked candidate information.</summary>
        /// <param name="tokenId">Token id in [0, VocabSize).</param>
        /// <param name="candidate">Candidate information when the id is in the vocabulary.</param>
        /// <returns>True when the id is in the vocabulary.</returns>
        public bool TryGetCandidate(int tokenId, out StepCandidate candidate)
        {
            if ((uint)tokenId >= (uint)logits.Length)
            {
                candidate = default;
                return false;
            }
            candidate = BuildCandidate(rankByToken[tokenId]);
            return true;
        }

        /// <summary>Returns a page of the full ranked candidate list for inspector/search views.</summary>
        /// <param name="offset">Zero-based rank to start at, not negative.</param>
        /// <param name="count">Maximum number of candidates to return, not negative.</param>
        public IReadOnlyList<StepCandidate> GetCandidates(int offset, int count)
        {
            if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            if (offset >= logits.Length || count == 0) return Array.Empty<StepCandidate>();
            int take = Math.Min(count, logits.Length - offset);
            var page = new StepCandidate[take];
            for (int i = 0; i < take; i++) page[i] = BuildCandidate(offset + i);
            return page;
        }

        /// <summary>
        /// Draws a token using a caller-supplied uniform value in [0, 1), matching <see cref="Sampler.Sample"/>'s
        /// thresholding for the same ordered probabilities. Temperature zero returns the greedy argmax.
        /// </summary>
        /// <param name="uniform">Uniform random value in [0, 1), for example from a deterministic step hash.</param>
        public int SampleToken(double uniform)
        {
            if (!(uniform >= 0.0) || uniform >= 1.0 || !double.IsFinite(uniform))
                throw new ArgumentOutOfRangeException(nameof(uniform));
            if (Temperature == 0.0) return greedyTokenId;
            return TokenSamplingMath.DrawFromFiltered(order, filteredProbability, keep, cumulative, uniform);
        }

        /// <summary>
        /// Rebuilds this distribution's logits with different sampling parameters without rerunning the model.
        /// </summary>
        /// <param name="temperature">Non-negative finite temperature.</param>
        /// <param name="topP">Nucleus mass in (0, 1].</param>
        /// <param name="topK">Number of leading candidates to expose, at least 1.</param>
        public StepDistribution Redescribe(double temperature, double topP, int topK)
        {
            if (topK < 1) throw new ArgumentOutOfRangeException(nameof(topK));
            int best = TokenSamplingMath.ValidateAndFindBest(logits, temperature, topP);
            return new StepDistribution((float[])logits.Clone(), temperature, topP, topK, best);
        }

        /// <summary>
        /// Returns a new distribution built from the same logits with per-token logit biases added and suppressed
        /// tokens pushed to the bottom of the ranking with zero probability. Suppressed tokens remain in the ranking
        /// as finite entries so the full distribution stays well formed.
        /// </summary>
        /// <param name="logitBiases">Optional map of token id to finite logit delta.</param>
        /// <param name="suppressedTokens">Optional token ids to push to the bottom; at least one token must remain.</param>
        public StepDistribution WithLogitControls(
            IReadOnlyDictionary<int, double>? logitBiases,
            IReadOnlyCollection<int>? suppressedTokens)
        {
            bool hasBiases = logitBiases is not null && logitBiases.Count > 0;
            bool hasSuppressed = suppressedTokens is not null && suppressedTokens.Count > 0;
            if (!hasBiases && !hasSuppressed) return this;
            float[] adjusted = (float[])logits.Clone();
            if (hasBiases)
            {
                foreach (KeyValuePair<int, double> pair in logitBiases!)
                {
                    if ((uint)pair.Key >= (uint)adjusted.Length)
                        throw new ArgumentOutOfRangeException(nameof(logitBiases));
                    if (!double.IsFinite(pair.Value))
                        throw new ArgumentOutOfRangeException(nameof(logitBiases), "Logit bias must be finite.");
                    double value = (double)adjusted[pair.Key] + pair.Value;
                    if (!double.IsFinite(value) || value > float.MaxValue || value < float.MinValue)
                        throw new ArgumentOutOfRangeException(nameof(logitBiases), "Biased logit must fit in a finite float.");
                    adjusted[pair.Key] = (float)value;
                }
            }
            if (hasSuppressed)
            {
                var distinct = new HashSet<int>();
                foreach (int tokenId in suppressedTokens!)
                {
                    if ((uint)tokenId >= (uint)adjusted.Length)
                        throw new ArgumentOutOfRangeException(nameof(suppressedTokens));
                    distinct.Add(tokenId);
                }
                if (distinct.Count >= adjusted.Length)
                    throw new ArgumentException("At least one token must remain unsuppressed.", nameof(suppressedTokens));
                foreach (int tokenId in distinct) adjusted[tokenId] = float.MinValue;
            }
            int best = TokenSamplingMath.ValidateAndFindBest(adjusted, Temperature, TopP);
            return new StepDistribution(adjusted, Temperature, TopP, TopK, best);
        }

        private StepCandidate BuildCandidate(int rank)
        {
            int tokenId = order[rank];
            float logit = logits[tokenId];
            double raw = rawSum > 0.0 ? Math.Exp((double)logit - rawMax) / rawSum : 0.0;
            return new StepCandidate(tokenId, rank, logit, raw, SamplingProbabilityAtRank(rank), rank < keep);
        }

        private double SamplingProbabilityAtRank(int rank)
        {
            if (Temperature == 0.0 || cumulative <= 1e-300) return rank == 0 ? 1.0 : 0.0;
            if (rank >= keep) return 0.0;
            return filteredProbability[order[rank]] / cumulative;
        }
    }

    /// <summary>One ranked next-token candidate in a <see cref="StepDistribution"/>.</summary>
    public readonly record struct StepCandidate(
        int TokenId,
        int Rank,
        float Logit,
        double RawProbability,
        double SamplingProbability,
        bool IncludedInSampling);

    /// <summary>Shared sampling math used by <see cref="Sampler"/> and <see cref="StepDistribution"/> so both agree on ordering and top-p cutoffs.</summary>
    internal static class TokenSamplingMath
    {
        internal static int ValidateAndFindBest(ReadOnlySpan<float> logits, double temperature, double topP)
        {
            if (logits.IsEmpty) throw new ArgumentException("Logits must not be empty.", nameof(logits));
            if (!(temperature >= 0) || !double.IsFinite(temperature)) throw new ArgumentOutOfRangeException(nameof(temperature));
            if (!(topP > 0) || topP > 1) throw new ArgumentOutOfRangeException(nameof(topP));

            int best = 0;
            for (int i = 0; i < logits.Length; i++)
            {
                if (!float.IsFinite(logits[i])) throw new ArgumentException("Logits must be finite.", nameof(logits));
                if (logits[i] > logits[best]) best = i;
            }
            return best;
        }

        internal static void ComputeFiltered(ReadOnlySpan<float> logits, double temperature, double topP, int best,
            out double[] probability, out int[] order, out int keep, out double cumulative)
        {
            int n = logits.Length;
            double[] probs = new double[n];
            probability = probs;
            order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;

            if (temperature == 0.0)
            {
                probs[best] = 1.0;
                // Sort by negated logit so the array sort is ascending, then restore the "lower id first"
                // tie rule that the unstable array sort does not preserve.
                double[] keys = new double[n];
                for (int i = 0; i < n; i++) keys[i] = -(double)logits[i];
                Array.Sort(keys, order);
                SortTieRunsByIndex(keys, order);
                keep = 1;
                cumulative = 1.0;
                return;
            }

            double max = logits[best];
            double total = 0.0;
            for (int i = 0; i < n; i++)
            {
                probs[i] = Math.Exp((logits[i] - max) / temperature);
                total += probs[i];
            }
            for (int i = 0; i < n; i++) probs[i] /= total;

            // Same ordering as a comparison sort on (probability desc, id asc), but the key comparison runs
            // in native array-sort code instead of a per-comparison delegate call.
            double[] sortKeys = new double[n];
            for (int i = 0; i < n; i++) sortKeys[i] = -probs[i];
            Array.Sort(sortKeys, order);
            SortTieRunsByIndex(sortKeys, order);

            cumulative = 0.0;
            keep = 0;
            while (keep < n)
            {
                cumulative += probs[order[keep]];
                keep++;
                if (cumulative >= topP) break;
            }
        }

        // Array.Sort is unstable. Runs of equal keys are re-sorted by token id so the result matches the
        // documented "higher probability first, lower id on ties" rule exactly.
        private static void SortTieRunsByIndex(double[] keys, int[] order)
        {
            int n = keys.Length;
            int start = 0;
            while (start < n)
            {
                int end = start + 1;
                while (end < n && keys[end] == keys[start]) end++;
                if (end - start > 1) Array.Sort(order, start, end - start);
                start = end;
            }
        }

        internal static int DrawFromFiltered(int[] order, double[] probability, int keep, double cumulative, double uniform)
        {
            double r = uniform * cumulative;
            double acc = 0.0;
            for (int i = 0; i < keep; i++)
            {
                acc += probability[order[i]];
                if (r < acc) return order[i];
            }
            return order[keep - 1];
        }
    }
}
