using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace OPEN_LRD.Reasoning
{
    /// <summary>Per-assertion path cost. Effective cost is min(Base + Penalty, MaxCost).</summary>
    public readonly struct LinkCost : IEquatable<LinkCost>
    {
        /// <summary>Base cost, finite and non-negative.</summary>
        public double Base { get; }
        /// <summary>Accumulated penalty, finite and non-negative.</summary>
        public double Penalty { get; }

        /// <summary>Creates a validated cost.</summary>
        public LinkCost(double baseCost, double penalty)
        {
            if (!double.IsFinite(baseCost) || baseCost < 0.0) throw new ArgumentOutOfRangeException(nameof(baseCost), "Base cost must be finite and non-negative.");
            if (!double.IsFinite(penalty) || penalty < 0.0) throw new ArgumentOutOfRangeException(nameof(penalty), "Penalty must be finite and non-negative.");
            Base = baseCost;
            Penalty = penalty;
        }

        /// <summary>Value equality.</summary>
        public bool Equals(LinkCost other) => Base == other.Base && Penalty == other.Penalty;
        /// <summary>Value equality.</summary>
        public override bool Equals(object? obj) => obj is LinkCost other && Equals(other);
        /// <summary>Hash code from both components.</summary>
        public override int GetHashCode() => HashCode.Combine(Base, Penalty);
    }

    /// <summary>Parameters for path search and outcome feedback. Required; there are no hidden defaults.</summary>
    public sealed class LinkLearningOptions
    {
        internal static readonly IReadOnlyList<string> DefaultExcludedLabelPrefixes = Array.AsReadOnly(new[]
        {
            "bpe_merge:",
            "lexicon_match:",
            "tokenizes_to:"
        });

        /// <summary>Creates validated options.</summary>
        /// <param name="costWeight">Lambda: score of a path is sum(log w) - lambda * sum(cost). Finite, non-negative.</param>
        /// <param name="maxCost">Cap on effective cost min(base + penalty, maxCost). Finite, positive.</param>
        /// <param name="penaltyThreshold">Outcome below this adds a penalty step; otherwise penalties decay. In [0, 1].</param>
        /// <param name="penaltyStep">Amount added to each path assertion's penalty on a low outcome. Finite, non-negative.</param>
        /// <param name="penaltyDecay">Multiplier applied to penalties on a high outcome. In [0, 1].</param>
        /// <param name="maxHops">Maximum number of links in a path. At least 1.</param>
        /// <param name="maxRelaxations">Budget of edge relaxations per search. Search throws rather than return a partial answer. At least 1.</param>
        /// <param name="labelRanking">Optional label-key to bonus table. Empty or null disables label ranking. Each bonus must be in (0, ln 2].</param>
        /// <param name="excludedLabelPrefixes">Optional prefixes excluded from path search and scoring. Null uses the default import-label exclusions; an empty list disables exclusions.</param>
        public LinkLearningOptions(double costWeight, double maxCost, double penaltyThreshold, double penaltyStep,
            double penaltyDecay, int maxHops, long maxRelaxations, IReadOnlyDictionary<string, double>? labelRanking = null,
            IReadOnlyList<string>? excludedLabelPrefixes = null)
        {
            if (!double.IsFinite(costWeight) || costWeight < 0.0) throw new ArgumentOutOfRangeException(nameof(costWeight));
            if (!double.IsFinite(maxCost) || maxCost <= 0.0) throw new ArgumentOutOfRangeException(nameof(maxCost));
            if (!double.IsFinite(penaltyThreshold) || penaltyThreshold < 0.0 || penaltyThreshold > 1.0) throw new ArgumentOutOfRangeException(nameof(penaltyThreshold));
            if (!double.IsFinite(penaltyStep) || penaltyStep < 0.0) throw new ArgumentOutOfRangeException(nameof(penaltyStep));
            if (!double.IsFinite(penaltyDecay) || penaltyDecay < 0.0 || penaltyDecay > 1.0) throw new ArgumentOutOfRangeException(nameof(penaltyDecay));
            if (maxHops < 1) throw new ArgumentOutOfRangeException(nameof(maxHops));
            if (maxRelaxations < 1) throw new ArgumentOutOfRangeException(nameof(maxRelaxations));
            CostWeight = costWeight;
            MaxCost = maxCost;
            PenaltyThreshold = penaltyThreshold;
            PenaltyStep = penaltyStep;
            PenaltyDecay = penaltyDecay;
            MaxHops = maxHops;
            MaxRelaxations = maxRelaxations;
            LabelRanking = CopyLabelRanking(labelRanking);
            ExcludedLabelPrefixes = CopyExcludedLabelPrefixes(excludedLabelPrefixes);
        }

        /// <summary>Largest allowed label bonus: ln 2, so a labeled edge counts as at most twice its weight.</summary>
        public static double MaximumLabelBonus => Math.Log(2.0);

        private static IReadOnlyDictionary<string, double> CopyLabelRanking(IReadOnlyDictionary<string, double>? ranking)
        {
            Dictionary<string, double> copy = new Dictionary<string, double>(StringComparer.Ordinal);
            if (ranking != null)
            {
                foreach (KeyValuePair<string, double> entry in ranking)
                {
                    if (string.IsNullOrWhiteSpace(entry.Key))
                        throw new ArgumentException("Label ranking keys cannot be null, empty, or whitespace.", nameof(ranking));
                    if (!double.IsFinite(entry.Value) || entry.Value <= 0.0 || entry.Value > MaximumLabelBonus)
                        throw new ArgumentOutOfRangeException(nameof(ranking), "Label bonuses must be finite and in (0, ln 2].");
                    copy[entry.Key] = entry.Value;
                }
            }
            return new ReadOnlyDictionary<string, double>(copy);
        }

        private static IReadOnlyList<string> CopyExcludedLabelPrefixes(IReadOnlyList<string>? prefixes)
        {
            if (prefixes == null) return DefaultExcludedLabelPrefixes;
            string[] copy = new string[prefixes.Count];
            for (int index = 0; index < prefixes.Count; index++)
            {
                string? prefix = prefixes[index];
                if (string.IsNullOrWhiteSpace(prefix))
                    throw new ArgumentException("Excluded label prefixes cannot be null, empty, or whitespace.", nameof(prefixes));
                copy[index] = prefix;
            }
            return Array.AsReadOnly(copy);
        }

        /// <summary>Lambda in the path score.</summary>
        public double CostWeight { get; }
        /// <summary>Cap on effective per-assertion cost.</summary>
        public double MaxCost { get; }
        /// <summary>Outcome threshold for penalty step versus decay.</summary>
        public double PenaltyThreshold { get; }
        /// <summary>Penalty added on a low outcome.</summary>
        public double PenaltyStep { get; }
        /// <summary>Penalty multiplier on a high outcome.</summary>
        public double PenaltyDecay { get; }
        /// <summary>Maximum links per path.</summary>
        public int MaxHops { get; }
        /// <summary>Edge relaxation budget per search.</summary>
        public long MaxRelaxations { get; }
        /// <summary>Optional label-key to bonus table. Empty means label ranking is off.</summary>
        public IReadOnlyDictionary<string, double> LabelRanking { get; }
        /// <summary>True when a non-empty label ranking table is configured.</summary>
        public bool LabelRankingEnabled => LabelRanking.Count > 0;
        /// <summary>Label prefixes ignored by path search and path scoring. Empty opts into every label.</summary>
        public IReadOnlyList<string> ExcludedLabelPrefixes { get; }

        internal bool ExcludesLabel(string? label) => IsLabelExcluded(label, ExcludedLabelPrefixes);

        internal static bool IsLabelExcluded(string? label, IReadOnlyList<string>? prefixes)
        {
            if (label == null || prefixes == null) return false;
            for (int index = 0; index < prefixes.Count; index++)
            {
                if (label.StartsWith(prefixes[index], StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }

    /// <summary>One simple path from source to target, with its aggregate values.</summary>
    public sealed class LinkPathCandidate
    {
        /// <summary>Creates a candidate. Assertion IDs and weights are in path order.</summary>
        public LinkPathCandidate(IReadOnlyList<Guid> assertionIds, IReadOnlyList<double> weights, IReadOnlyList<double> costs)
            : this(assertionIds, weights, costs, null, null)
        {
        }

        /// <summary>Creates a candidate, optionally carrying the exact search edge costs and edge labels.</summary>
        public LinkPathCandidate(IReadOnlyList<Guid> assertionIds, IReadOnlyList<double> weights, IReadOnlyList<double> costs,
            IReadOnlyList<double>? searchCosts, IReadOnlyList<string?>? labels)
        {
            if (assertionIds.Count == 0 || assertionIds.Count != weights.Count || assertionIds.Count != costs.Count)
                throw new ArgumentException("A path needs one assertion, weight, and cost per link.");
            if (searchCosts != null && searchCosts.Count != assertionIds.Count)
                throw new ArgumentException("A search-cost list needs one entry per link.", nameof(searchCosts));
            if (labels != null && labels.Count != assertionIds.Count)
                throw new ArgumentException("A label list needs one entry per link.", nameof(labels));
            AssertionIds = assertionIds.ToArray();
            Weights = weights.ToArray();
            Costs = costs.ToArray();
            SearchCosts = searchCosts?.ToArray();
            Labels = labels?.ToArray();
            LogConfidence = Weights.Sum(Math.Log);
            Cost = Costs.Sum();
        }

        /// <summary>Assertions in path order. Each appears once.</summary>
        public IReadOnlyList<Guid> AssertionIds { get; }
        /// <summary>Stored weights in path order, each in (0, 1].</summary>
        public IReadOnlyList<double> Weights { get; }
        /// <summary>Effective per-link costs in path order.</summary>
        public IReadOnlyList<double> Costs { get; }
        /// <summary>Exact search edge costs in path order, including label bonuses; null when ranking is off.</summary>
        public IReadOnlyList<double>? SearchCosts { get; }
        /// <summary>Link labels in path order; null when the candidate was built without labels.</summary>
        public IReadOnlyList<string?>? Labels { get; }
        /// <summary>Sum of log weights, which is the log of path confidence.</summary>
        public double LogConfidence { get; }
        /// <summary>Sum of effective costs.</summary>
        public double Cost { get; }
        /// <summary>Number of links.</summary>
        public int Hops => AssertionIds.Count;
    }

    /// <summary>Result of selecting the best path. Ties are sorted by the tie-break order and capped.</summary>
    public sealed class LinkPathSearchResult
    {
        /// <summary>Creates a result.</summary>
        public LinkPathSearchResult(LinkPathCandidate? best, IReadOnlyList<LinkPathCandidate> ties, bool truncated, double score)
        {
            Best = best;
            Ties = ties;
            Truncated = truncated;
            Score = score;
        }

        /// <summary>Selected path, or null when no path exists.</summary>
        public LinkPathCandidate? Best { get; }
        /// <summary>Paths tied with the best within tolerance, in tie-break order, up to the cap.</summary>
        public IReadOnlyList<LinkPathCandidate> Ties { get; }
        /// <summary>True when more paths tied than the cap allowed.</summary>
        public bool Truncated { get; }
        /// <summary>Best path score, sum(log w) - lambda * sum(cost).</summary>
        public double Score { get; }
    }

    /// <summary>Outcome of applying feedback to the selected path.</summary>
    public sealed class LinkFeedbackResult
    {
        /// <summary>Creates a result.</summary>
        public LinkFeedbackResult(bool applied, LinkPathSearchResult search, double confidence, double loss)
            : this(applied, search, confidence, loss, applied ? loss : 0.0, new Dictionary<Guid, double>())
        {
        }

        /// <summary>Creates a result including post-update predictions and assertion weights.</summary>
        public LinkFeedbackResult(bool applied, LinkPathSearchResult search, double confidence, double loss,
            double predictedLossAfter, IReadOnlyDictionary<Guid, double> newWeights)
        {
            ArgumentNullException.ThrowIfNull(search);
            ArgumentNullException.ThrowIfNull(newWeights);
            Applied = applied;
            Search = search;
            Confidence = confidence;
            Loss = loss;
            PredictedLossAfter = predictedLossAfter;
            NewWeights = new ReadOnlyDictionary<Guid, double>(new Dictionary<Guid, double>(newWeights));
        }

        /// <summary>True when a path existed and its weights and penalties were committed.</summary>
        public bool Applied { get; }
        /// <summary>Search result, including all tied paths.</summary>
        public LinkPathSearchResult Search { get; }
        /// <summary>Path confidence before the update.</summary>
        public double Confidence { get; }
        /// <summary>Loss before the update.</summary>
        public double Loss { get; }
        /// <summary>Loss predicted after updating the originally selected path; zero when no path was applied.</summary>
        public double PredictedLossAfter { get; }
        /// <summary>Updated weights for every changed assertion, keyed by assertion ID.</summary>
        public IReadOnlyDictionary<Guid, double> NewWeights { get; }
    }

    /// <summary>Pure path selection (BP-4 and BP-5). No graph access.</summary>
    public static class LinkPathSelection
    {
        /// <summary>Tolerance for treating two path scores as tied.</summary>
        public const double TieTolerance = 1e-9;

        /// <summary>
        /// Chooses the best candidate by score = log confidence - lambda * cost. Candidates within
        /// <see cref="TieTolerance"/> of the best are ties. Ties sort by fewest hops, then by lexicographic
        /// assertion IDs; the first one is Best. At most <paramref name="tieCap"/> ties are returned.
        /// </summary>
        /// <param name="candidates">Candidate paths to compare.</param>
        /// <param name="costWeight">Cost multiplier used when candidates do not carry search costs.</param>
        /// <param name="tieCap">Maximum number of tied candidates to return.</param>
        /// <param name="excludedLabelPrefixes">Prefixes whose candidates are ineligible; null applies the standard import-label exclusions.</param>
        public static LinkPathSearchResult Select(IReadOnlyList<LinkPathCandidate> candidates, double costWeight, int tieCap,
            IReadOnlyList<string>? excludedLabelPrefixes = null)
        {
            ArgumentNullException.ThrowIfNull(candidates);
            if (tieCap < 1) throw new ArgumentOutOfRangeException(nameof(tieCap));
            if (candidates.Count == 0) return new LinkPathSearchResult(null, Array.Empty<LinkPathCandidate>(), false, double.NegativeInfinity);

            List<LinkPathCandidate> eligible = candidates
                .Where(candidate => !HasExcludedLabel(candidate, excludedLabelPrefixes))
                .ToList();
            if (eligible.Count == 0)
                return new LinkPathSearchResult(null, Array.Empty<LinkPathCandidate>(), false, double.NegativeInfinity);

            double best = eligible.Max(c => Score(c, costWeight, excludedLabelPrefixes));
            List<LinkPathCandidate> ties = eligible
                .Where(c => Score(c, costWeight, excludedLabelPrefixes) >= best - TieTolerance)
                .ToList();
            ties.Sort(CompareTieBreak);
            bool truncated = ties.Count > tieCap;
            List<LinkPathCandidate> capped = ties.Take(tieCap).ToList();
            return new LinkPathSearchResult(capped[0], capped, truncated, best);
        }

        /// <summary>
        /// Score of one path. With label ranking the candidate carries the exact search edge costs, so the score is the
        /// negated sum of those costs and includes the bonus and clamp. Without ranking it is sum(log w) - lambda * sum(cost).
        /// A candidate containing an excluded label receives negative infinity.
        /// </summary>
        /// <param name="candidate">Path candidate to score.</param>
        /// <param name="costWeight">Cost multiplier when exact search costs are not available.</param>
        /// <param name="excludedLabelPrefixes">Prefixes excluded from scoring; null applies the standard import-label exclusions.</param>
        public static double Score(LinkPathCandidate candidate, double costWeight,
            IReadOnlyList<string>? excludedLabelPrefixes = null)
        {
            ArgumentNullException.ThrowIfNull(candidate);
            if (HasExcludedLabel(candidate, excludedLabelPrefixes)) return double.NegativeInfinity;
            if (candidate.SearchCosts != null)
            {
                double total = 0.0;
                foreach (double cost in candidate.SearchCosts) total -= cost;
                return total;
            }
            return candidate.LogConfidence - costWeight * candidate.Cost;
        }

        private static bool HasExcludedLabel(LinkPathCandidate candidate, IReadOnlyList<string>? excludedLabelPrefixes)
        {
            // A null list means the standard import-label exclusions; an explicit empty list opts in to all labels.
            IReadOnlyList<string> prefixes = excludedLabelPrefixes ?? LinkLearningOptions.DefaultExcludedLabelPrefixes;
            if (candidate.Labels == null || prefixes.Count == 0) return false;
            foreach (string? label in candidate.Labels)
            {
                if (LinkLearningOptions.IsLabelExcluded(label, prefixes)) return true;
            }
            return false;
        }

        private static int CompareTieBreak(LinkPathCandidate left, LinkPathCandidate right)
        {
            int byHops = left.Hops.CompareTo(right.Hops);
            if (byHops != 0) return byHops;
            for (int index = 0; index < left.Hops; index++)
            {
                int byId = left.AssertionIds[index].CompareTo(right.AssertionIds[index]);
                if (byId != 0) return byId;
            }
            return 0;
        }
    }

    /// <summary>
    /// Pure math for link-weight learning along a path (BP-3). No graph access.
    /// Path confidence c = product of weights w_i, loss L = 1/2 (c - y)^2, and
    /// weights are parameterized as w = sigmoid(z).
    /// </summary>
    public static class LinkLearningMath
    {
        /// <summary>Smallest distance from 0 or 1 used when converting a weight back to a logit.</summary>
        public const double WeightClamp = 1e-9;

        /// <summary>Path confidence c = product of all weights. An empty path has confidence 1.</summary>
        /// <param name="weights">Edge weights, each finite and in [0, 1].</param>
        /// <returns>The product of the weights.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="weights"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a weight is not finite or lies outside [0, 1].</exception>
        public static double PathConfidence(double[] weights)
        {
            ValidateWeights(weights);
            double c = 1.0;
            for (int i = 0; i < weights.Length; i++)
            {
                c *= weights[i];
            }
            return c;
        }

        /// <summary>Loss L = 1/2 (c - y)^2.</summary>
        /// <param name="confidence">Path confidence c.</param>
        /// <param name="observedOutcome">Observed outcome y.</param>
        /// <returns>The squared-error loss.</returns>
        public static double Loss(double confidence, double observedOutcome)
        {
            double d = confidence - observedOutcome;
            return 0.5 * d * d;
        }

        /// <summary>
        /// Gradient of the loss with respect to each logit z_i, where w_i = sigmoid(z_i):
        /// dL/dz_i = (c - y) * P_i * w_i * (1 - w_i), with P_i = product of w_j for j != i.
        /// Prefix and suffix products give P_i without division, so zero weights are safe.
        /// </summary>
        /// <param name="weights">Edge weights, each finite and in [0, 1].</param>
        /// <param name="observedOutcome">Observed outcome y.</param>
        /// <returns>An array of gradients, one per weight.</returns>
        public static double[] LogitGradients(double[] weights, double observedOutcome)
        {
            ValidateWeights(weights);
            ValidateFinite(observedOutcome, nameof(observedOutcome));

            int n = weights.Length;
            double[] prefix = new double[n + 1];
            double[] suffix = new double[n + 1];
            prefix[0] = 1.0;
            for (int i = 0; i < n; i++)
            {
                prefix[i + 1] = prefix[i] * weights[i];
            }
            suffix[n] = 1.0;
            for (int i = n - 1; i >= 0; i--)
            {
                suffix[i] = suffix[i + 1] * weights[i];
            }

            double c = prefix[n];
            double residual = c - observedOutcome;
            double[] gradients = new double[n];
            for (int i = 0; i < n; i++)
            {
                double others = prefix[i] * suffix[i + 1];
                double w = weights[i];
                gradients[i] = residual * others * w * (1.0 - w);
            }
            return gradients;
        }

        /// <summary>
        /// Label-ranking key: the text before the first ':', or the whole label when there is no ':'. Null, empty, and
        /// whitespace labels have no key and therefore get no bonus.
        /// </summary>
        /// <param name="label">Link label, or null.</param>
        /// <returns>The trimmed key, or null when the label has no key.</returns>
        public static string? LabelKey(string? label)
        {
            if (string.IsNullOrWhiteSpace(label)) return null;
            int colon = label.IndexOf(':');
            string key = (colon >= 0 ? label.Substring(0, colon) : label).Trim();
            return key.Length == 0 ? null : key;
        }

        /// <summary>Logistic function sigmoid(z) = 1 / (1 + exp(-z)).</summary>
        /// <param name="z">Unconstrained logit.</param>
        /// <returns>A weight in (0, 1).</returns>
        public static double Sigmoid(double z)
        {
            ValidateFinite(z, nameof(z));
            if (z >= 0)
            {
                return 1.0 / (1.0 + Math.Exp(-z));
            }
            double e = Math.Exp(z);
            return e / (1.0 + e);
        }

        /// <summary>Inverse of the sigmoid, after clamping the weight to [1e-9, 1 - 1e-9].</summary>
        /// <param name="weight">Weight in [0, 1].</param>
        /// <returns>The logit z such that sigmoid(z) is approximately <paramref name="weight"/>.</returns>
        public static double LogitFromWeight(double weight)
        {
            ValidateFinite(weight, nameof(weight));
            double w = Math.Clamp(weight, WeightClamp, 1.0 - WeightClamp);
            return Math.Log(w / (1.0 - w));
        }

        private static void ValidateWeights(double[] weights)
        {
            if (weights == null)
            {
                throw new ArgumentNullException(nameof(weights));
            }
            for (int i = 0; i < weights.Length; i++)
            {
                double w = weights[i];
                if (!double.IsFinite(w) || w < 0.0 || w > 1.0)
                {
                    throw new ArgumentOutOfRangeException(nameof(weights), $"Weight {i} must be finite and in [0, 1], got {w}.");
                }
            }
        }

        private static void ValidateFinite(double value, string name)
        {
            if (!double.IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(name, $"{name} must be finite, got {value}.");
            }
        }
    }
}
