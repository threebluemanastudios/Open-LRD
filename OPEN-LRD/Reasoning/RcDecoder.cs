using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Safety;
using OPEN_LRD.Reasoning.Tools;

namespace OPEN_LRD.Reasoning
{
    /// <summary>
    /// Versioned prompts for the alternating turns (paper Eq. 5.1-5.2, Appendix N figures 17 and 18). Prompt text is
    /// rendered through <see cref="PromptTemplate"/> so every placeholder is filled at its labeled position.
    /// </summary>
    public sealed class RcPrompts
    {
        /// <summary>Creates validated prompts.</summary>
        public RcPrompts(string version, string reasoningPrompt, string summaryPrompt)
        {
            if (string.IsNullOrWhiteSpace(version)) throw new ArgumentException("Prompt version is required.", nameof(version));
            ArgumentNullException.ThrowIfNull(reasoningPrompt);
            ArgumentNullException.ThrowIfNull(summaryPrompt);
            Version = version;
            ReasoningPrompt = reasoningPrompt;
            SummaryPrompt = summaryPrompt;
        }

        /// <summary>The paper's Appendix N prompts (I_R and I_S), version <see cref="RcPromptTexts.Version"/>.</summary>
        public static RcPrompts Paper { get; } =
            new RcPrompts(RcPromptTexts.Version, RcPromptTexts.ReasoningPrompt, RcPromptTexts.SummaryPrompt);

        /// <summary>Prompt version.</summary>
        public string Version { get; }
        /// <summary>I_R.</summary>
        public string ReasoningPrompt { get; }
        /// <summary>I_S.</summary>
        public string SummaryPrompt { get; }
    }

    /// <summary>RC loop configuration (A2.2). Defaults are T = 12, H_S = 2048, H_R = 16384.</summary>
    public sealed class RcConfig
    {
        /// <summary>Creates a validated configuration.</summary>
        public RcConfig(int maxTurns, int reasoningTokenLimit, int summaryTokenLimit,
            int? endOfTurnToken, double temperature, double topP)
        {
            if (maxTurns < 1) throw new ArgumentOutOfRangeException(nameof(maxTurns));
            if (reasoningTokenLimit < 1) throw new ArgumentOutOfRangeException(nameof(reasoningTokenLimit));
            if (summaryTokenLimit < 1) throw new ArgumentOutOfRangeException(nameof(summaryTokenLimit));
            if (!double.IsFinite(temperature) || temperature < 0.0) throw new ArgumentOutOfRangeException(nameof(temperature));
            if (!double.IsFinite(topP) || topP <= 0.0 || topP > 1.0) throw new ArgumentOutOfRangeException(nameof(topP));
            MaxTurns = maxTurns;
            ReasoningTokenLimit = reasoningTokenLimit;
            SummaryTokenLimit = summaryTokenLimit;
            EndOfTurnToken = endOfTurnToken;
            Temperature = temperature;
            TopP = topP;
        }

        /// <summary>Prompt positions reserved for the problem, the prompts I_R and I_S, and carried summaries.</summary>
        public const int DefaultPromptReserve = 2048;

        /// <summary>
        /// Paper configuration (T = 12, H_S = 2048, H_R = 16384) fitted to a model with <paramref name="maxContext"/>
        /// positions. The summary turn re-reads a reasoning turn of up to H_R tokens and generates up to H_S more, so
        /// H_R is reduced to maxContext - promptReserve - 2 * H_S (capped at 16384). For a 16384-position model this
        /// gives H_R = 10240.
        /// </summary>
        public static RcConfig Default(int maxContext, int? endOfTurnToken = null)
        {
            const int summaryLimit = 2048;
            int reasoningLimit = Math.Min(16384, maxContext - DefaultPromptReserve - 2 * summaryLimit);
            if (reasoningLimit < 1)
                throw new ArgumentOutOfRangeException(nameof(maxContext), "The model context is too small for the RC budget.");
            return new RcConfig(12, reasoningLimit, summaryLimit, endOfTurnToken, 0.7, 0.8);
        }

        /// <summary>
        /// Checks that a configuration leaves room for a prompt within <paramref name="maxContext"/>: the worst-case
        /// summary turn needs H_R + 2 * H_S positions plus at least one prompt position.
        /// </summary>
        public static void ValidateBudget(RcConfig config, int maxContext)
        {
            ArgumentNullException.ThrowIfNull(config);
            long worst = (long)config.ReasoningTokenLimit + 2L * config.SummaryTokenLimit;
            if (worst >= maxContext)
                throw new ArgumentException(
                    $"RC budget invalid: H_R + 2 * H_S = {worst} must be below the model context {maxContext}, leaving room for the prompt.",
                    nameof(config));
        }

        /// <summary>Maximum reasoning-and-summary rounds (T).</summary>
        public int MaxTurns { get; }
        /// <summary>Token limit per reasoning turn (H_R).</summary>
        public int ReasoningTokenLimit { get; }
        /// <summary>Token limit per summary turn (H_S).</summary>
        public int SummaryTokenLimit { get; }
        /// <summary>Token that ends a turn early, or null for none.</summary>
        public int? EndOfTurnToken { get; }
        /// <summary>Additional token ids that end a turn early (for example &lt;|end|&gt;). Empty when unset.</summary>
        public IReadOnlyCollection<int> ExtraStopTokens { get; init; } = Array.Empty<int>();
        /// <summary>Text placed before each turn prompt (for example a chat role tag). Empty for none.</summary>
        public string TurnPrefix { get; init; } = string.Empty;
        /// <summary>Text placed after each turn prompt (for example an end-of-message tag plus assistant tag). Empty for none.</summary>
        public string TurnSuffix { get; init; } = string.Empty;
        /// <summary>Text stop sequences that end a turn early and are trimmed from the output. Empty when unset.</summary>
        public IReadOnlyList<string> StopSequences { get; init; } = Array.Empty<string>();
        /// <summary>Sampling temperature.</summary>
        public double Temperature { get; }
        /// <summary>Nucleus threshold.</summary>
        public double TopP { get; }
    }

    /// <summary>Incremental progress snapshot emitted during an <see cref="RcDecoder"/> run.</summary>
    /// <param name="RoundIndex">1-based round number (1..MaxRounds).</param>
    /// <param name="MaxRounds">Configured maximum rounds.</param>
    /// <param name="Kind">Current turn kind (Reasoning or Summary).</param>
    /// <param name="IsPrefill">True while prefilling the turn prompt; false while generating completion tokens.</param>
    /// <param name="PromptTokens">Encoded prompt token count for this turn.</param>
    /// <param name="GeneratedTokens">Completion tokens generated so far in this turn.</param>
    /// <param name="TokenLimit">Completion token limit for this turn.</param>
    /// <param name="PartialText">Decoded completion text accumulated so far in this turn.</param>
    /// <param name="CompletedTurn">Populated once when a turn finishes; null during prefill and token streaming.</param>
    public sealed record RcProgressUpdate(
        int RoundIndex,
        int MaxRounds,
        RcTurnKind Kind,
        bool IsPrefill,
        int PromptTokens,
        int GeneratedTokens,
        int TokenLimit,
        string PartialText,
        RcTurn? CompletedTurn);

    /// <summary>Result of one RC run: the session of turns and the extracted answer, if any.</summary>
    public sealed class RcOutcome
    {
        /// <summary>Creates an outcome.</summary>
        public RcOutcome(RcSession session, string? answer)
        {
            Session = session;
            Answer = answer;
        }

        /// <summary>Session of turns.</summary>
        public RcSession Session { get; }
        /// <summary>Extracted answer, or null.</summary>
        public string? Answer { get; }
    }

    /// <summary>
    /// Reasoning Cache loop (A2.1 to A2.3). Each turn re-runs its full context through the model, which is correct but
    /// costs one prefill per turn. Prefix reuse across turns is a later optimization.
    /// </summary>
    public sealed class RcDecoder
    {
        private readonly ILocalModel model;
        private readonly IRcTokenizer tokenizer;
        private readonly RcConfig config;
        private readonly RcPrompts prompts;
        private readonly OutputGate gate;
        private readonly ToolRunner? tools;

        /// <summary>Creates a decoder. The model and tokenizer must agree on the vocabulary size.</summary>
        public RcDecoder(ILocalModel model, IRcTokenizer tokenizer, RcConfig config, RcPrompts prompts, OutputGate gate)
            : this(model, tokenizer, config, prompts, gate, null)
        {
        }

        /// <summary>
        /// Creates a decoder with an optional tool runner. With no runner, tool-call blocks in model output are
        /// ordinary text, and behaviour is unchanged.
        /// </summary>
        /// <param name="model">Local model.</param>
        /// <param name="tokenizer">Tokenizer.</param>
        /// <param name="config">Loop configuration.</param>
        /// <param name="prompts">Versioned prompts.</param>
        /// <param name="gate">Output gate. Checks every generated token.</param>
        /// <param name="tools">Runner for the allowlisted functions, or null for no tool use.</param>
        public RcDecoder(ILocalModel model, IRcTokenizer tokenizer, RcConfig config, RcPrompts prompts, OutputGate gate, ToolRunner? tools)
        {
            this.model = model ?? throw new ArgumentNullException(nameof(model));
            this.tokenizer = tokenizer ?? throw new ArgumentNullException(nameof(tokenizer));
            this.config = config ?? throw new ArgumentNullException(nameof(config));
            this.prompts = prompts ?? throw new ArgumentNullException(nameof(prompts));
            this.gate = gate ?? throw new ArgumentNullException(nameof(gate));
            this.tools = tools;
            RcConfig.ValidateBudget(config, model.MaxContext);
        }

        /// <summary>Runs the loop for one problem with a seeded sampler, so the same seed gives the same transcript.</summary>
        /// <param name="problem">Problem text.</param>
        /// <param name="seed">Sampler PRNG seed.</param>
        /// <param name="onProgress">Optional callback receiving prefill, live token-stream, and completed-turn updates.</param>
        public RcOutcome Run(string problem, ulong seed, Action<RcProgressUpdate>? onProgress = null)
        {
            ArgumentNullException.ThrowIfNull(problem);
            Sampler sampler = new Sampler(seed);
            Guid sessionId = Guid.NewGuid();
            List<RcTurn> turns = new List<RcTurn>();
            string modelSummary = string.Empty;
            Guid? previousSummaryId = null;
            string? lastReasoning = null;
            var scratchpad = new ScratchpadStore();
            using IDisposable scratchpadScope = ScratchpadStore.Use(scratchpad);

            for (int turn = 0; turn < config.MaxTurns; turn++)
            {
                int roundNumber = turn + 1;
                // Reasoning turn: z_R(t) ~ pi(. | I_R, x, z_S(t-1))
                string reasoningContext = PromptTemplate.RenderSkippingEmpty(prompts.ReasoningPrompt, new Dictionary<string, string>
                {
                    ["problem"] = problem,
                    ["curr_summary"] = WithSnapshot(modelSummary, scratchpad.Snapshot())
                });
                Generation reasoning = Generate(reasoningContext, config.ReasoningTokenLimit, sampler, stopOnBoxed: true,
                    $"session {sessionId}, turn {turn} (reasoning)", roundNumber, RcTurnKind.Reasoning, onProgress);
                Guid reasoningId = Guid.NewGuid();
                RcTurn rTurn = new RcTurn(reasoningId, RcTurnKind.Reasoning, reasoning.Text, reasoning.PromptTokens,
                    reasoning.CompletionTokens, reasoning.FinishReason, previousSummaryId);
                turns.Add(rTurn);
                onProgress?.Invoke(new RcProgressUpdate(roundNumber, config.MaxTurns, RcTurnKind.Reasoning, false,
                    reasoning.PromptTokens, reasoning.CompletionTokens, config.ReasoningTokenLimit, reasoning.Text, rTurn));
                lastReasoning = reasoning.Text;
                string toolResults = RunToolCalls(reasoning.Text);
                if (reasoning.FinishReason == "boxed") break;

                // Summary turn: z_S(t) ~ pi(. | I_S, x, z_R(t), z_S(t-1)). Tool results from this turn are included.
                string summaryContext = PromptTemplate.RenderSkippingEmpty(prompts.SummaryPrompt, new Dictionary<string, string>
                {
                    ["problem"] = problem,
                    ["existing_summary"] = modelSummary,
                    ["reasoning"] = Join(reasoning.Text, toolResults)
                });
                Generation summaryTurn = Generate(summaryContext, config.SummaryTokenLimit, sampler, stopOnBoxed: false,
                    $"session {sessionId}, turn {turn} (summary)", roundNumber, RcTurnKind.Summary, onProgress);
                Guid summaryId = Guid.NewGuid();
                RcTurn sTurn = new RcTurn(summaryId, RcTurnKind.Summary, summaryTurn.Text, summaryTurn.PromptTokens,
                    summaryTurn.CompletionTokens, summaryTurn.FinishReason, reasoningId);
                turns.Add(sTurn);
                onProgress?.Invoke(new RcProgressUpdate(roundNumber, config.MaxTurns, RcTurnKind.Summary, false,
                    summaryTurn.PromptTokens, summaryTurn.CompletionTokens, config.SummaryTokenLimit, summaryTurn.Text, sTurn));
                modelSummary = summaryTurn.Text;
                previousSummaryId = summaryId;
            }

            RcSession session = new RcSession(sessionId, turns);
            // A2.3: the answer is the content of the last \boxed{} in the final reasoning turn.
            string? answer = lastReasoning == null ? null : ExtractLastBoxed(lastReasoning);
            return new RcOutcome(session, answer);
        }

        // Runs the complete tool-call blocks in one turn and returns their result blocks, in order. A malformed block
        // is reported back as a failed result, not an exception, so one bad call does not end the run.
        private string RunToolCalls(string turnText)
        {
            if (tools is null) return string.Empty;
            IReadOnlyList<ToolCall> calls;
            try
            {
                calls = ToolCallProtocol.Find(turnText);
            }
            catch (FormatException e)
            {
                return ToolCallProtocol.FormatResult(0, false, e.Message, ToolRunner.MaximumResultChars);
            }
            var sb = new StringBuilder();
            int id = 0;
            foreach (ToolCall call in calls)
            {
                id++;
                if (id > ToolRunner.MaximumCallsPerTurn)
                {
                    sb.Append(ToolCallProtocol.FormatResult(id, false, "per-turn call limit reached", ToolRunner.MaximumResultChars));
                    continue;
                }
                ToolOutcome outcome = tools.Run(call);
                sb.Append(ToolRunner.Format(id, outcome));
            }
            return sb.ToString();
        }

        /// <summary>Content of the last complete \boxed{...} in the text, or null if there is none.</summary>
        public static string? ExtractLastBoxed(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            string masked = MaskToolCalls(text);
            const string marker = "\\boxed{";
            int search = masked.Length;
            while (search > 0)
            {
                int start = masked.LastIndexOf(marker, search - 1, StringComparison.Ordinal);
                if (start < 0) break;
                string? content = ReadBalanced(masked, start + marker.Length);
                if (content != null) return content;
                search = start;
            }
            return null;
        }

        private static string MaskToolCalls(string text)
        {
            char[] chars = text.ToCharArray();
            int search = 0;
            while (search < text.Length)
            {
                int open = text.IndexOf(ToolCallProtocol.OpenTag, search, StringComparison.Ordinal);
                if (open < 0) break;
                int close = text.IndexOf(ToolCallProtocol.CloseTag, open + ToolCallProtocol.OpenTag.Length, StringComparison.Ordinal);
                int end = close < 0 ? text.Length : close + ToolCallProtocol.CloseTag.Length;
                for (int i = open; i < end; i++) chars[i] = ' ';
                if (close < 0) break;
                search = end;
            }
            return new string(chars);
        }

        private static string WithSnapshot(string summary, string snapshot)
        {
            if (snapshot.Length == 0) return summary;
            return summary.Length == 0 ? snapshot : summary + "\n\n" + snapshot;
        }

        private static string? ReadBalanced(string text, int contentStart)
        {
            int depth = 1;
            for (int index = contentStart; index < text.Length; index++)
            {
                if (text[index] == '{') depth++;
                else if (text[index] == '}' && --depth == 0) return text.Substring(contentStart, index - contentStart);
            }
            return null;
        }

        // Concatenates non-empty parts, used only to combine reasoning text with tool results before rendering.
        private static string Join(params string[] parts) =>
            string.Join("\n", parts.Where(part => part.Length > 0));

        private sealed class Generation
        {
            public Generation(string text, int promptTokens, int completionTokens, string finishReason)
            {
                Text = text;
                PromptTokens = promptTokens;
                CompletionTokens = completionTokens;
                FinishReason = finishReason;
            }

            public string Text { get; }
            public int PromptTokens { get; }
            public int CompletionTokens { get; }
            public string FinishReason { get; }
        }

        private Generation Generate(
            string context,
            int limit,
            Sampler sampler,
            bool stopOnBoxed,
            string path,
            int roundNumber,
            RcTurnKind kind,
            Action<RcProgressUpdate>? onProgress)
        {
            int[] prompt = tokenizer.Encode(config.TurnPrefix + context + config.TurnSuffix);
            if (prompt.Length + limit > model.MaxContext)
                throw new InvalidOperationException(
                    $"RC turn needs {prompt.Length + limit} positions, but the model holds {model.MaxContext}.");

            onProgress?.Invoke(new RcProgressUpdate(roundNumber, config.MaxTurns, kind, true, prompt.Length, 0, limit, string.Empty, null));

            float[] logits = Array.Empty<float>();
            if (model is IBatchedPrefillModel batched && batched.CanPrefillBatched && prompt.Length > 0)
            {
                logits = batched.PrefillBatched(prompt);
            }
            else
            {
                model.Reset();
                foreach (int token in prompt)
                {
                    logits = model.Forward(token, model.Length);
                }
            }

            List<int> generated = new List<int>();
            var stopMatcher = new StopSequenceMatcher(config.StopSequences);
            string finish = "length";
            var repetition = new RepetitionGuard();
            string completion = string.Empty;
            while (generated.Count < limit)
            {
                int next = sampler.Sample(logits, config.Temperature, config.TopP);
                if (config.EndOfTurnToken is int eot && next == eot || config.ExtraStopTokens.Contains(next))
                {
                    finish = "end";
                    break;
                }
                generated.Add(next);
                // Decode the whole generated sequence: a single token can hold only part of a UTF-8
                // character, so decoding tokens one at a time would corrupt split characters.
                completion = tokenizer.Decode(generated);
                // '}' is ASCII and can never be split across tokens, so the piece check is safe for the
                // boxed-answer early exit.
                bool pieceClosesBrace = tokenizer.Decode(new[] { next }).Contains('}');
                if (stopMatcher.TryFind(completion, out int stopAt, out _))
                {
                    completion = completion.Substring(0, stopAt);
                    finish = "stop-sequence";
                    break;
                }
                // Sliding window over the decoded output. Every new token is checked against it, so a rule split
                // across tokens is caught as soon as it completes.
                string window = completion.Length > gate.Window ? completion.Substring(completion.Length - gate.Window) : completion;
                gate.Check(window, path, generated.Count - 1, next);
                if (repetition.Observe(next))
                {
                    finish = "repetition";
                    break;
                }

                if (onProgress is not null && (generated.Count == 1 || generated.Count % 2 == 0 || pieceClosesBrace))
                {
                    onProgress(new RcProgressUpdate(roundNumber, config.MaxTurns, kind, false, prompt.Length, generated.Count, limit, completion, null));
                }

                if (stopOnBoxed && pieceClosesBrace && ExtractLastBoxed(completion) != null)
                {
                    finish = "boxed";
                    break;
                }
                if (generated.Count == limit) break;
                logits = model.Forward(next, model.Length);
            }

            return new Generation(completion, prompt.Length, generated.Count, finish);
        }
    }
}
