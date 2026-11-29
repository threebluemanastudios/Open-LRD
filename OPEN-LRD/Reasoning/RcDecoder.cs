using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Reasoning
{
    /// <summary>
    /// Prompts for the alternating turns (paper Eq. 5.1-5.2). The texts of I_R (paper Fig. 17) and I_S (paper Fig. 18)
    /// are not yet extracted into the repo; callers supply them until they are added as versioned constants.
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
            if (!double.IsFinite(temperature) || temperature <= 0.0) throw new ArgumentOutOfRangeException(nameof(temperature));
            if (!double.IsFinite(topP) || topP <= 0.0 || topP > 1.0) throw new ArgumentOutOfRangeException(nameof(topP));
            MaxTurns = maxTurns;
            ReasoningTokenLimit = reasoningTokenLimit;
            SummaryTokenLimit = summaryTokenLimit;
            EndOfTurnToken = endOfTurnToken;
            Temperature = temperature;
            TopP = topP;
        }

        /// <summary>Paper configuration with the sampling defaults from the Sampler.</summary>
        public static RcConfig Default(int? endOfTurnToken = null) =>
            new RcConfig(12, 16384, 2048, endOfTurnToken, 0.7, 0.8);

        /// <summary>Maximum reasoning-and-summary rounds (T).</summary>
        public int MaxTurns { get; }
        /// <summary>Token limit per reasoning turn (H_R).</summary>
        public int ReasoningTokenLimit { get; }
        /// <summary>Token limit per summary turn (H_S).</summary>
        public int SummaryTokenLimit { get; }
        /// <summary>Token that ends a turn early, or null for none.</summary>
        public int? EndOfTurnToken { get; }
        /// <summary>Sampling temperature.</summary>
        public double Temperature { get; }
        /// <summary>Nucleus threshold.</summary>
        public double TopP { get; }
    }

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

        /// <summary>Creates a decoder. The model and tokenizer must agree on the vocabulary size.</summary>
        public RcDecoder(ILocalModel model, IRcTokenizer tokenizer, RcConfig config, RcPrompts prompts)
        {
            this.model = model ?? throw new ArgumentNullException(nameof(model));
            this.tokenizer = tokenizer ?? throw new ArgumentNullException(nameof(tokenizer));
            this.config = config ?? throw new ArgumentNullException(nameof(config));
            this.prompts = prompts ?? throw new ArgumentNullException(nameof(prompts));
        }

        /// <summary>Runs the loop for one problem with a seeded sampler, so the same seed gives the same transcript.</summary>
        public RcOutcome Run(string problem, ulong seed)
        {
            ArgumentNullException.ThrowIfNull(problem);
            Sampler sampler = new Sampler(seed);
            Guid sessionId = Guid.NewGuid();
            List<RcTurn> turns = new List<RcTurn>();
            string summary = string.Empty;
            Guid? previousSummaryId = null;
            string? lastReasoning = null;

            for (int turn = 0; turn < config.MaxTurns; turn++)
            {
                // Reasoning turn: z_R(t) ~ pi(. | I_R, x, z_S(t-1))
                string reasoningContext = Join(prompts.ReasoningPrompt, problem, summary);
                Generation reasoning = Generate(reasoningContext, config.ReasoningTokenLimit, sampler, stopOnBoxed: true);
                Guid reasoningId = Guid.NewGuid();
                turns.Add(new RcTurn(reasoningId, RcTurnKind.Reasoning, reasoning.Text, reasoning.PromptTokens,
                    reasoning.CompletionTokens, reasoning.FinishReason, previousSummaryId));
                lastReasoning = reasoning.Text;
                if (reasoning.FinishReason == "boxed") break;

                // Summary turn: z_S(t) ~ pi(. | I_S, x, z_R(t), z_S(t-1))
                string summaryContext = Join(prompts.SummaryPrompt, problem, reasoning.Text, summary);
                Generation summaryTurn = Generate(summaryContext, config.SummaryTokenLimit, sampler, stopOnBoxed: false);
                Guid summaryId = Guid.NewGuid();
                turns.Add(new RcTurn(summaryId, RcTurnKind.Summary, summaryTurn.Text, summaryTurn.PromptTokens,
                    summaryTurn.CompletionTokens, summaryTurn.FinishReason, reasoningId));
                summary = summaryTurn.Text;
                previousSummaryId = summaryId;
            }

            RcSession session = new RcSession(sessionId, turns);
            // A2.3: the answer is the content of the last \boxed{} in the final reasoning turn.
            string? answer = lastReasoning == null ? null : ExtractLastBoxed(lastReasoning);
            return new RcOutcome(session, answer);
        }

        /// <summary>Content of the last complete \boxed{...} in the text, or null if there is none.</summary>
        public static string? ExtractLastBoxed(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            const string marker = "\\boxed{";
            int search = text.Length;
            while (search > 0)
            {
                int start = text.LastIndexOf(marker, search - 1, StringComparison.Ordinal);
                if (start < 0) break;
                string? content = ReadBalanced(text, start + marker.Length);
                if (content != null) return content;
                search = start;
            }
            return null;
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

        private Generation Generate(string context, int limit, Sampler sampler, bool stopOnBoxed)
        {
            int[] prompt = tokenizer.Encode(context);
            if (prompt.Length + limit > model.MaxContext)
                throw new InvalidOperationException(
                    $"RC turn needs {prompt.Length + limit} positions, but the model holds {model.MaxContext}.");

            model.Reset();
            float[] logits = Array.Empty<float>();
            foreach (int token in prompt)
            {
                logits = model.Forward(token, model.Length);
            }

            List<int> generated = new List<int>();
            string finish = "length";
            while (generated.Count < limit)
            {
                int next = sampler.Sample(logits, config.Temperature, config.TopP);
                if (config.EndOfTurnToken is int eot && next == eot)
                {
                    finish = "end";
                    break;
                }
                generated.Add(next);
                if (stopOnBoxed && tokenizer.Decode(new[] { next }).Contains('}') &&
                    ExtractLastBoxed(tokenizer.Decode(generated)) != null)
                {
                    finish = "boxed";
                    break;
                }
                if (generated.Count == limit) break;
                logits = model.Forward(next, model.Length);
            }

            return new Generation(tokenizer.Decode(generated), prompt.Length, generated.Count, finish);
        }
    }
}
