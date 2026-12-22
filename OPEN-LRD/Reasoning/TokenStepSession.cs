using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Safety;
using Decoder = OPEN_LRD.Reasoning.Inference.Decoder;

namespace OPEN_LRD.Reasoning
{
    /// <summary>
    /// Raised when a step cannot advance because the KV block pool has no free block for the next write.
    /// The branch state is left unchanged so the caller can discard another branch or session and retry.
    /// </summary>
    public sealed class TokenStepCapacityException : InvalidOperationException
    {
        /// <summary>Creates the exception.</summary>
        /// <param name="message">Capacity failure description.</param>
        public TokenStepCapacityException(string message) : base(message) { }
    }

    /// <summary>Configuration for a <see cref="TokenStepSession"/>.</summary>
    public sealed record TokenStepOptions
    {
        /// <summary>Sampling temperature; zero selects greedy argmax. Defaults to <see cref="Sampler.DefaultTemperature"/>.</summary>
        public double Temperature { get; init; } = Sampler.DefaultTemperature;

        /// <summary>Nucleus mass in (0, 1]. Defaults to <see cref="Sampler.DefaultTopP"/>.</summary>
        public double TopP { get; init; } = Sampler.DefaultTopP;

        /// <summary>Number of leading candidates exposed per step, at least 1. Defaults to 16.</summary>
        public int TopK { get; init; } = 16;

        /// <summary>Deterministic seed mixed with the prompt and committed token history.</summary>
        public ulong Seed { get; init; } = 1;

        /// <summary>Token ids that end the branch without being recorded or forwarded.</summary>
        public IReadOnlyCollection<int>? StopTokens { get; init; }

        /// <summary>Text stop sequences that truncate and end the branch.</summary>
        public IReadOnlyList<string>? StopSequences { get; init; }

        /// <summary>OutputGate path label used for token checks. Defaults to "live-step".</summary>
        public string GatePath { get; init; } = "live-step";

        /// <summary>Maximum live branches including the root, at least 1. Defaults to 16.</summary>
        public int MaxBranches { get; init; } = 16;

        /// <summary>True to fill a cheap <see cref="StepTrace"/> (residual and head norms) on every committed forward pass.</summary>
        public bool CaptureStepTrace { get; init; } = true;

        /// <summary>Layer whose per-head attention weights are captured in the trace, or null for norms only.</summary>
        public int? AttentionCaptureLayer { get; init; }

        /// <summary>Top attended positions recorded per head when attention capture is enabled, at least 1. Defaults to 4.</summary>
        public int AttentionCaptureTopK { get; init; } = 4;
    }

    /// <summary>Outcome of sampling or forcing one token on the active branch.</summary>
    /// <param name="TokenId">Chosen token id.</param>
    /// <param name="WasSampled">True when the token came from sampling; false when the caller forced it.</param>
    /// <param name="GeneratedTokenCount">Generated tokens recorded on the branch after the commit.</param>
    /// <param name="Text">Branch completion text after the commit.</param>
    /// <param name="IsCompleted">True when the branch ended and has no next distribution.</param>
    /// <param name="StopReason">Completion reason ("stop-token", "stop-sequence", "repetition", or "context-full"), or null.</param>
    /// <param name="NextDistribution">The next-step distribution when the branch is still open; otherwise null.</param>
    public sealed record TokenStepResult(
        int TokenId,
        bool WasSampled,
        int GeneratedTokenCount,
        string Text,
        bool IsCompleted,
        string? StopReason,
        StepDistribution? NextDistribution)
    {
        /// <summary>Trace captured for the committed forward pass, or null when tracing is disabled or no forward ran.</summary>
        public StepTrace? Trace { get; init; }
    }

    /// <summary>
    /// One live branch of a <see cref="TokenStepSession"/>: its decoder sequence, generated token history, text,
    /// current candidate distribution, and completion state. Obtained from the session; not created directly.
    /// </summary>
    public sealed class TokenStepBranch
    {
        private StepDistribution? distribution;
        private string? stopReason;

        internal TokenStepBranch(int id, Decoder decoder, StepDistribution? initialDistribution, ulong sampleState)
        {
            Id = id;
            ParentBranchId = null;
            ForkGeneratedCount = 0;
            Decoder = decoder;
            distribution = initialDistribution;
            BaseDistribution = initialDistribution;
            SampleState = sampleState;
            Generated = new List<int>();
            Completion = new StringBuilder();
            Window = new StringBuilder();
            Repetition = new RepetitionGuard();
        }

        internal TokenStepBranch(int id, TokenStepBranch source, Decoder forkedDecoder)
        {
            Id = id;
            ParentBranchId = source.Id;
            ForkGeneratedCount = source.Generated.Count;
            Decoder = forkedDecoder;
            distribution = source.distribution;
            BaseDistribution = source.BaseDistribution;
            stopReason = source.stopReason;
            SampleState = source.SampleState;
            Generated = new List<int>(source.Generated);
            Completion = new StringBuilder(source.Completion.ToString());
            Window = new StringBuilder(source.Window.ToString());
            Repetition = source.Repetition.Clone();
            LastTrace = source.LastTrace;
        }

        /// <summary>Unique branch id within the session.</summary>
        public int Id { get; }

        /// <summary>Branch this branch was forked from, or null for the root branch.</summary>
        public int? ParentBranchId { get; }

        /// <summary>Generated token count inherited from the parent when this branch was forked (0 for the root).</summary>
        public int ForkGeneratedCount { get; }

        /// <summary>Snapshot of generated token ids on this branch, in order.</summary>
        public IReadOnlyList<int> GeneratedTokens => Generated.Count == 0 ? Array.Empty<int>() : Generated.ToArray();

        /// <summary>Decoded completion text accumulated from committed tokens; truncated at a matched stop sequence.</summary>
        public string Text => Completion.ToString();

        /// <summary>Current candidate distribution snapshot; null when the branch is completed.</summary>
        public StepDistribution? CurrentDistribution => distribution;

        /// <summary>True when the branch has ended and cannot accept further tokens.</summary>
        public bool IsCompleted => stopReason is not null;

        /// <summary>Completion reason, or null while the branch is open.</summary>
        public string? StopReason => stopReason;

        /// <summary>Trace of the branch's most recent committed forward pass, or null when tracing was disabled or no forward ran.</summary>
        public StepTrace? LastTrace { get; internal set; }

        internal Decoder Decoder { get; }

        internal List<int> Generated { get; }

        internal StringBuilder Completion { get; }

        internal StringBuilder Window { get; }

        internal RepetitionGuard Repetition { get; }

        internal ulong SampleState { get; set; }

        internal StepDistribution? Distribution
        {
            get => distribution;
            set => distribution = value;
        }

        internal StepDistribution? BaseDistribution { get; set; }

        internal int GeneratedCount => Generated.Count;

        internal void MarkCompleted(string reason)
        {
            stopReason = reason;
            distribution = null;
            BaseDistribution = null;
        }
    }

    /// <summary>
    /// Interactive token-by-token generation session over a paged decoder. Exposes the full next-token distribution
    /// per step, supports forcing or deterministically sampling a token, forking a copy-on-write branch, and keeps
    /// Direct Prompt's OutputGate, stop-token/stop-sequence, and repetition semantics. Not thread-safe; callers must
    /// serialize access and keep the root decoder out of other generation while the session lives.
    /// </summary>
    public sealed class TokenStepSession : IDisposable
    {
        private const double InverseTwoTo53 = 1.0 / 9007199254740992.0;

        private readonly IRcTokenizer tokenizer;
        private readonly OutputGate gate;
        private readonly string gatePath;
        private readonly HashSet<int> stopTokens;
        private readonly StopSequenceMatcher stopMatcher;
        private readonly int maxBranches;
        private readonly int[] promptTokens;
        private readonly ulong seed;
        private readonly List<TokenStepBranch> branches = new List<TokenStepBranch>();
        private TokenStepBranch active;
        private double temperature;
        private double topP;
        private int topK;
        private int nextBranchId;
        private bool disposed;
        private readonly bool captureStepTrace;
        private readonly int attentionCaptureTopK;
        private int? attentionCaptureLayer;
        private StepIntervention? pendingIntervention;
        private bool interventionPersistent;
        private Dictionary<int, double>? tokenLogitBiases;
        private HashSet<int>? suppressedTokenIds;
        private bool tokenControlsPersistent;

        /// <summary>
        /// Encodes and prefills <paramref name="prompt"/> on the paged <paramref name="rootDecoder"/>, then captures the
        /// first next-token distribution. The session owns the root decoder for its lifetime: prefill resets it, and
        /// disposal resets every branch decoder (including the root), returning their KV blocks to the pool.
        /// </summary>
        /// <param name="rootDecoder">Paged decoder over the loaded model's weights and KV pool.</param>
        /// <param name="tokenizer">Tokenizer used to encode the prompt and decode committed token pieces.</param>
        /// <param name="prompt">Formatted prompt text, non-empty after encoding.</param>
        /// <param name="gate">Output gate checked for every committed token.</param>
        /// <param name="options">Session sampling, stop, seed, gate path, and branch options; null uses defaults.</param>
        /// <param name="cancellationToken">Checked before and during prompt prefill.</param>
        public TokenStepSession(
            Decoder rootDecoder,
            IRcTokenizer tokenizer,
            string prompt,
            OutputGate gate,
            TokenStepOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(rootDecoder);
            ArgumentNullException.ThrowIfNull(tokenizer);
            ArgumentNullException.ThrowIfNull(prompt);
            ArgumentNullException.ThrowIfNull(gate);
            if (string.IsNullOrWhiteSpace(prompt))
                throw new ArgumentException("Prompt cannot be empty or whitespace.", nameof(prompt));
            if (rootDecoder.Sequence is null)
                throw new ArgumentException("TokenStepSession requires a paged decoder.", nameof(rootDecoder));

            TokenStepOptions opt = options ?? new TokenStepOptions();
            ValidateSampling(opt.Temperature, opt.TopP, opt.TopK);
            if (string.IsNullOrWhiteSpace(opt.GatePath))
                throw new ArgumentException("GatePath cannot be empty or whitespace.", nameof(options));
            if (opt.MaxBranches < 1)
                throw new ArgumentOutOfRangeException(nameof(options), "MaxBranches must be at least 1.");
            if (opt.AttentionCaptureTopK < 1)
                throw new ArgumentOutOfRangeException(nameof(options), "AttentionCaptureTopK must be at least 1.");
            if (opt.AttentionCaptureLayer is int captureLayer && (uint)captureLayer >= (uint)rootDecoder.Config.Layers)
                throw new ArgumentOutOfRangeException(nameof(options), "AttentionCaptureLayer is outside the model layers.");

            this.tokenizer = tokenizer;
            this.gate = gate;
            gatePath = opt.GatePath;
            temperature = opt.Temperature;
            topP = opt.TopP;
            topK = opt.TopK;
            seed = opt.Seed;
            maxBranches = opt.MaxBranches;
            stopTokens = opt.StopTokens is null ? new HashSet<int>() : new HashSet<int>(opt.StopTokens);
            stopMatcher = new StopSequenceMatcher(opt.StopSequences);
            captureStepTrace = opt.CaptureStepTrace;
            attentionCaptureTopK = opt.AttentionCaptureTopK;
            attentionCaptureLayer = opt.AttentionCaptureLayer;

            int[] tokens = tokenizer.Encode(prompt);
            if (tokens.Length == 0) throw new InvalidOperationException("Encoded prompt produced zero tokens.");
            if (tokens.Length > rootDecoder.MaxContext)
                throw new ArgumentException($"Prompt ({tokens.Length} tok) exceeds MaxContext ({rootDecoder.MaxContext}).", nameof(prompt));
            promptTokens = tokens;

            PagedKvSequence sequence = rootDecoder.Sequence!;
            rootDecoder.Reset();
            int blocksNeeded = (tokens.Length + sequence.Pool.BlockSize - 1) / sequence.Pool.BlockSize;
            if (blocksNeeded > sequence.Pool.FreeCount)
            {
                throw new TokenStepCapacityException(
                    $"KV block pool is exhausted: prompt needs {blocksNeeded} block(s) but only {sequence.Pool.FreeCount} are free.");
            }

            TokenStepBranch root;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                float[] logits;
                if (rootDecoder.CanPrefillBatched)
                {
                    logits = rootDecoder.PrefillBatched(tokens, 64, null, cancellationToken);
                }
                else
                {
                    float[] last = Array.Empty<float>();
                    foreach (int token in tokens)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        last = rootDecoder.Forward(token, rootDecoder.Length);
                    }
                    logits = last;
                }

                StepDistribution initialDistribution = StepDistribution.Create(logits, temperature, topP, topK);
                root = new TokenStepBranch(0, rootDecoder, initialDistribution, InitialSampleState(seed, tokens));
            }
            catch
            {
                rootDecoder.Reset();
                throw;
            }

            branches.Add(root);
            active = root;
            nextBranchId = 1;
        }

        /// <summary>Prompt token ids prefilled on the root branch.</summary>
        public IReadOnlyList<int> PromptTokens => Array.AsReadOnly(promptTokens);

        /// <summary>Currently selected branch.</summary>
        public TokenStepBranch ActiveBranch
        {
            get
            {
                ThrowIfDisposed();
                return active;
            }
        }

        /// <summary>Snapshot of live branches; discarded branches are removed.</summary>
        public IReadOnlyList<TokenStepBranch> Branches
        {
            get
            {
                ThrowIfDisposed();
                return branches.ToArray();
            }
        }

        /// <summary>Current sampling temperature.</summary>
        public double Temperature => temperature;

        /// <summary>Current nucleus mass.</summary>
        public double TopP => topP;

        /// <summary>Current top-K candidate count.</summary>
        public int TopK => topK;

        /// <summary>Session seed used with the prompt and committed history for deterministic sampling.</summary>
        public ulong Seed => seed;

        /// <summary>True when every committed forward pass fills a <see cref="StepTrace"/>.</summary>
        public bool CapturesStepTrace => captureStepTrace;

        /// <summary>Layer whose attention weights are summarized in each captured trace, or null for norms only.</summary>
        public int? AttentionCaptureLayer
        {
            get => attentionCaptureLayer;
            set
            {
                ThrowIfDisposed();
                if (value is int layer && (uint)layer >= (uint)active.Decoder.Config.Layers)
                    throw new ArgumentOutOfRangeException(nameof(value));
                attentionCaptureLayer = value;
            }
        }

        /// <summary>Intervention applied to the next committed forward pass, or null when none is pending.</summary>
        public StepIntervention? PendingIntervention => pendingIntervention;

        /// <summary>True when the pending intervention remains active across commits until cleared.</summary>
        public bool IsInterventionPersistent => interventionPersistent;

        /// <summary>
        /// Sets or clears the session-level steering intervention. By default it applies only to the next committed
        /// forward pass that runs and is then cleared; persistent interventions stay active until cleared. Completed
        /// commits that do not run a forward pass and failed commits leave the pending intervention unchanged.
        /// </summary>
        /// <param name="intervention">Controls to apply, or null to clear.</param>
        /// <param name="persistent">True to keep applying the intervention until cleared.</param>
        public void SetIntervention(StepIntervention? intervention, bool persistent = false)
        {
            ThrowIfDisposed();
            if (intervention is not null && !intervention.Config.Equals(active.Decoder.Config))
                throw new ArgumentException("Intervention shape does not match the loaded model.", nameof(intervention));
            pendingIntervention = intervention;
            interventionPersistent = intervention is not null && persistent;
        }

        /// <summary>Clears the pending intervention and its persistence flag.</summary>
        public void ClearIntervention()
        {
            ThrowIfDisposed();
            pendingIntervention = null;
            interventionPersistent = false;
        }

        /// <summary>True when candidate logit biases or suppressed token ids are active on the session.</summary>
        public bool HasTokenControls => tokenLogitBiases is not null || suppressedTokenIds is not null;

        /// <summary>True when active token controls persist across commits until cleared.</summary>
        public bool IsTokenControlsPersistent => tokenControlsPersistent;

        /// <summary>
        /// Applies per-token logit biases and suppressed token ids to the active branch's current next-token
        /// distribution. Controls update the displayed distribution immediately and by default clear after the next
        /// committed token; persistent controls remain applied to following distributions until cleared. Evaluation
        /// is transactional: invalid ids or values leave the previous controls and distribution unchanged.
        /// </summary>
        /// <param name="logitBiases">Optional map of token id to finite logit delta; empty or null clears biases.</param>
        /// <param name="suppressedTokenIds">Optional token ids pushed to the bottom of the ranking.</param>
        /// <param name="persistent">True to keep applying these controls after each commit until cleared.</param>
        public void SetTokenControls(
            IReadOnlyDictionary<int, double>? logitBiases,
            IReadOnlyCollection<int>? suppressedTokenIds,
            bool persistent = false)
        {
            ThrowIfDisposed();
            TokenStepBranch branch = RequireOpenActiveBranch();
            StepDistribution baseDistribution = branch.BaseDistribution
                ?? throw new InvalidOperationException("The active branch has no base distribution.");
            Dictionary<int, double>? biases = null;
            if (logitBiases is not null && logitBiases.Count > 0)
            {
                biases = new Dictionary<int, double>();
                foreach (KeyValuePair<int, double> pair in logitBiases)
                {
                    if ((uint)pair.Key >= (uint)baseDistribution.VocabSize)
                        throw new ArgumentOutOfRangeException(nameof(logitBiases));
                    if (!double.IsFinite(pair.Value))
                        throw new ArgumentOutOfRangeException(nameof(logitBiases), "Logit bias must be finite.");
                    biases[pair.Key] = pair.Value;
                }
            }
            HashSet<int>? suppressed = null;
            if (suppressedTokenIds is not null && suppressedTokenIds.Count > 0)
            {
                suppressed = new HashSet<int>();
                foreach (int tokenId in suppressedTokenIds)
                {
                    if ((uint)tokenId >= (uint)baseDistribution.VocabSize)
                        throw new ArgumentOutOfRangeException(nameof(suppressedTokenIds));
                    suppressed.Add(tokenId);
                }
                if (suppressed.Count >= baseDistribution.VocabSize)
                    throw new ArgumentException("At least one token must remain unsuppressed.", nameof(suppressedTokenIds));
            }
            StepDistribution adjusted = baseDistribution.WithLogitControls(biases, suppressed);
            tokenLogitBiases = biases;
            this.suppressedTokenIds = suppressed;
            tokenControlsPersistent = persistent && HasTokenControls;
            branch.Distribution = adjusted;
        }

        /// <summary>Clears token logit biases and suppressions, restoring the unbiased current distribution.</summary>
        public void ClearTokenControls()
        {
            ThrowIfDisposed();
            tokenLogitBiases = null;
            suppressedTokenIds = null;
            tokenControlsPersistent = false;
            if (active.BaseDistribution is not null)
            {
                active.Distribution = active.BaseDistribution;
            }
        }

        /// <summary>
        /// Searches the active branch's full vocabulary, not only the exposed top-K, for tokens whose id equals
        /// <paramref name="query"/> or whose decoded text contains it (case-insensitive). Results keep rank order,
        /// with an exact id match first. Returns an empty list when the active branch has no distribution.
        /// </summary>
        /// <param name="query">Token id text or a non-empty decoded-text fragment.</param>
        /// <param name="limit">Maximum number of matches to return, at least 1.</param>
        public IReadOnlyList<StepCandidate> SearchCandidates(string query, int limit = 32)
        {
            ThrowIfDisposed();
            if (query is null) throw new ArgumentNullException(nameof(query));
            if (string.IsNullOrWhiteSpace(query))
                throw new ArgumentException("Search text cannot be empty or whitespace.", nameof(query));
            if (limit < 1) throw new ArgumentOutOfRangeException(nameof(limit));
            StepDistribution? distribution = active.Distribution;
            if (distribution is null) return Array.Empty<StepCandidate>();

            string needle = query.Trim();
            bool numeric = int.TryParse(needle, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numericId);
            var results = new List<StepCandidate>(Math.Min(limit, 16));
            var seen = new HashSet<int>();
            if (numeric && distribution.TryGetCandidate(numericId, out StepCandidate exact))
            {
                results.Add(exact);
                seen.Add(exact.TokenId);
            }
            for (int rank = 0; rank < distribution.VocabSize && results.Count < limit; rank++)
            {
                StepCandidate candidate = distribution.CandidateAtRank(rank);
                if (!seen.Add(candidate.TokenId)) continue;
                if (tokenizer.DecodeSingleToken(candidate.TokenId).Contains(needle, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(candidate);
                }
            }
            return results;
        }

        private StepDistribution ApplyTokenControls(StepDistribution baseDistribution) =>
            HasTokenControls ? baseDistribution.WithLogitControls(tokenLogitBiases, suppressedTokenIds) : baseDistribution;

        private void ClearNonPersistentTokenControls()
        {
            if (!tokenControlsPersistent)
            {
                tokenLogitBiases = null;
                suppressedTokenIds = null;
            }
        }

        /// <summary>
        /// Updates sampling parameters and rebuilds the active branch's current distribution from its stored logits
        /// without rerunning the model. Other branches adopt the new parameters when activated or stepped next.
        /// </summary>
        /// <param name="temperature">Non-negative finite temperature.</param>
        /// <param name="topP">Nucleus mass in (0, 1].</param>
        /// <param name="topK">Number of leading candidates to expose, at least 1.</param>
        public void ConfigureSampling(double temperature, double topP, int topK)
        {
            ThrowIfDisposed();
            ValidateSampling(temperature, topP, topK);
            if (active.BaseDistribution is not null)
            {
                active.BaseDistribution = active.BaseDistribution.Redescribe(temperature, topP, topK);
                active.Distribution = ApplyTokenControls(active.BaseDistribution);
            }
            this.temperature = temperature;
            this.topP = topP;
            this.topK = topK;
        }

        /// <summary>Deterministically samples a token from the active branch's distribution and commits it.</summary>
        public TokenStepResult SampleAndCommit()
        {
            ThrowIfDisposed();
            TokenStepBranch branch = RequireOpenActiveBranch();
            StepDistribution distribution = branch.Distribution!;
            double uniform = NextUniform(branch.SampleState);
            int tokenId = distribution.SampleToken(uniform);
            return CommitCore(branch, tokenId, wasSampled: true);
        }

        /// <summary>Forces a token id from the active branch's vocabulary and commits it.</summary>
        /// <param name="tokenId">Token id in [0, VocabSize).</param>
        public TokenStepResult Commit(int tokenId)
        {
            ThrowIfDisposed();
            TokenStepBranch branch = RequireOpenActiveBranch();
            StepDistribution distribution = branch.Distribution!;
            if ((uint)tokenId >= (uint)distribution.VocabSize)
                throw new ArgumentOutOfRangeException(nameof(tokenId));
            return CommitCore(branch, tokenId, wasSampled: false);
        }

        /// <summary>
        /// Forks the active branch at its current state using a copy-on-write KV sequence. The fork shares the
        /// existing KV blocks by reference and copies history, text, gate window, repetition state, sample hash, and
        /// candidate distribution. The fork becomes active when <paramref name="activate"/> is true.
        /// </summary>
        /// <param name="activate">True to select the new branch immediately; false to leave the current branch active.</param>
        public TokenStepBranch ForkActiveBranch(bool activate = true)
        {
            ThrowIfDisposed();
            TokenStepBranch branch = RequireOpenActiveBranch();
            if (branches.Count >= maxBranches)
                throw new InvalidOperationException($"Branch limit ({maxBranches}) reached; discard a branch before forking.");
            Decoder forkedDecoder = branch.Decoder.Fork();
            var fork = new TokenStepBranch(nextBranchId++, branch, forkedDecoder);
            branches.Add(fork);
            if (activate) active = fork;
            return fork;
        }

        /// <summary>Switches the active branch and refreshes its candidate distribution with the current sampling parameters.</summary>
        /// <param name="branch">A live branch belonging to this session.</param>
        public void ActivateBranch(TokenStepBranch branch)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(branch);
            if (!branches.Contains(branch))
                throw new ArgumentException("Branch does not belong to this session or has been discarded.", nameof(branch));
            if (ReferenceEquals(branch, active)) return;
            if (branch.BaseDistribution is not null)
            {
                branch.BaseDistribution = branch.BaseDistribution.Redescribe(temperature, topP, topK);
                branch.Distribution = ApplyTokenControls(branch.BaseDistribution);
            }
            active = branch;
        }

        /// <summary>Discards a non-active branch and releases its KV blocks back to the pool.</summary>
        /// <param name="branch">A live non-active branch belonging to this session.</param>
        public void DiscardBranch(TokenStepBranch branch)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(branch);
            if (!branches.Contains(branch))
                throw new ArgumentException("Branch does not belong to this session or has been discarded.", nameof(branch));
            if (ReferenceEquals(branch, active))
                throw new InvalidOperationException("Cannot discard the active branch; activate another branch first.");
            branches.Remove(branch);
            branch.Decoder.Reset();
        }

        /// <summary>Resets every branch decoder, releasing all KV blocks held by the session.</summary>
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (TokenStepBranch branch in branches)
            {
                branch.Decoder.Reset();
            }
            branches.Clear();
            active = null!;
            pendingIntervention = null;
            interventionPersistent = false;
        }

        private TokenStepBranch RequireOpenActiveBranch()
        {
            if (active.IsCompleted)
                throw new InvalidOperationException($"The active branch is already completed ({active.StopReason}).");
            if (active.Distribution is null)
                throw new InvalidOperationException("The active branch has no current distribution.");
            return active;
        }

        private TokenStepResult CommitCore(TokenStepBranch branch, int tokenId, bool wasSampled)
        {
            if (stopTokens.Contains(tokenId))
            {
                branch.MarkCompleted("stop-token");
                ClearNonPersistentTokenControls();
                branch.LastTrace = null;
                return new TokenStepResult(tokenId, wasSampled, branch.GeneratedCount, branch.Text, true, "stop-token", null);
            }

            // Decode the whole generated sequence plus this token: a single token can hold only part of a
            // UTF-8 character, so decoding tokens one at a time would corrupt split characters.
            List<int> tentativeTokens = new List<int>(branch.Generated.Count + 1);
            tentativeTokens.AddRange(branch.Generated);
            tentativeTokens.Add(tokenId);
            string tentativeCompletion = tokenizer.Decode(tentativeTokens);
            bool stopSequenceHit = stopMatcher.TryFind(tentativeCompletion, out int stopAt, out _);
            string completionAfter = stopSequenceHit ? tentativeCompletion.Substring(0, stopAt) : tentativeCompletion;
            string tentativeWindow = tentativeCompletion.Length > gate.Window
                ? tentativeCompletion.Substring(tentativeCompletion.Length - gate.Window)
                : tentativeCompletion;
            if (!stopSequenceHit)
            {
                gate.Check(tentativeWindow, gatePath, branch.GeneratedCount, tokenId);
            }

            bool repetitionHit = false;
            if (!stopSequenceHit)
            {
                RepetitionGuard probe = branch.Repetition.Clone();
                repetitionHit = probe.Observe(tokenId);
            }
            bool contextFull = branch.Decoder.Length >= branch.Decoder.MaxContext;
            if (!stopSequenceHit && !repetitionHit && !contextFull)
            {
                PagedKvSequence sequence = branch.Decoder.Sequence!;
                int needed = sequence.RequiredFreeBlocksForNextWrite();
                if (needed > sequence.Pool.FreeCount)
                {
                    throw new TokenStepCapacityException(
                        $"KV block pool is exhausted: the next token on branch {branch.Id} needs {needed} free block(s) but {sequence.Pool.FreeCount} are available. Discard a branch to free blocks.");
                }
            }

            branch.Generated.Add(tokenId);
            branch.Completion.Clear().Append(completionAfter);
            if (!stopSequenceHit)
            {
                branch.Window.Clear().Append(tentativeWindow);
                repetitionHit = branch.Repetition.Observe(tokenId);
            }
            branch.SampleState = AdvanceSampleState(branch.SampleState, tokenId);

            if (stopSequenceHit)
            {
                branch.MarkCompleted("stop-sequence");
                ClearNonPersistentTokenControls();
                branch.LastTrace = null;
                return new TokenStepResult(tokenId, wasSampled, branch.GeneratedCount, branch.Text, true, "stop-sequence", null);
            }
            if (repetitionHit)
            {
                branch.MarkCompleted("repetition");
                ClearNonPersistentTokenControls();
                branch.LastTrace = null;
                return new TokenStepResult(tokenId, wasSampled, branch.GeneratedCount, branch.Text, true, "repetition", null);
            }
            if (contextFull)
            {
                branch.MarkCompleted("context-full");
                ClearNonPersistentTokenControls();
                branch.LastTrace = null;
                return new TokenStepResult(tokenId, wasSampled, branch.GeneratedCount, branch.Text, true, "context-full", null);
            }

            StepIntervention? intervention = pendingIntervention;
            StepTrace? trace = captureStepTrace
                ? new StepTrace(branch.Decoder.Config, attentionCaptureLayer, attentionCaptureTopK)
                : null;
            float[] logits = branch.Decoder.Forward(tokenId, branch.Decoder.Length, intervention, trace);
            if (intervention is not null && !interventionPersistent)
            {
                pendingIntervention = null;
                interventionPersistent = false;
            }
            ClearNonPersistentTokenControls();
            branch.LastTrace = trace;
            StepDistribution baseDistribution = StepDistribution.Create(logits, temperature, topP, topK);
            branch.BaseDistribution = baseDistribution;
            branch.Distribution = ApplyTokenControls(baseDistribution);
            return new TokenStepResult(tokenId, wasSampled, branch.GeneratedCount, branch.Text, false, null, branch.Distribution)
            {
                Trace = trace,
            };
        }

        private void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException(nameof(TokenStepSession));
        }

        private static void ValidateSampling(double temperature, double topP, int topK)
        {
            if (!(temperature >= 0) || !double.IsFinite(temperature))
                throw new ArgumentOutOfRangeException(nameof(temperature));
            if (!(topP > 0) || !(topP <= 1.0) || !double.IsFinite(topP))
                throw new ArgumentOutOfRangeException(nameof(topP));
            if (topK < 1) throw new ArgumentOutOfRangeException(nameof(topK));
        }

        private static ulong Mix(ulong z)
        {
            z += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        private static ulong InitialSampleState(ulong seed, int[] prompt)
        {
            ulong state = Mix(seed ^ 0x243F6A8885A308D3UL);
            foreach (int token in prompt)
            {
                state = Mix(state ^ ((ulong)(uint)token + 0x9E3779B97F4A7C15UL));
            }
            return state;
        }

        private static ulong AdvanceSampleState(ulong state, int tokenId) =>
            Mix(state ^ ((ulong)(uint)tokenId * 0xBF58476D1CE4E5B9UL) ^ 0x94D049BB133111EBUL);

        private static double NextUniform(ulong state) => (Mix(state) >> 11) * InverseTwoTo53;
    }
}
