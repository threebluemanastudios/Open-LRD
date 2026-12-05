using System;
using System.Collections.Generic;
using System.Text;
using OPEN_LRD.Reasoning.Inference;
using LrdDecoder = OPEN_LRD.Reasoning.Inference.Decoder;
using OPEN_LRD.Reasoning.Safety;
using OPEN_LRD.Tools;

namespace QualityGate
{
    internal sealed class GenerationResult
    {
        public string Text { get; set; } = "";
        public int PromptTokens { get; set; }
        public int CompletionTokens { get; set; }
        public string FinishReason { get; set; } = "length";
        public string? BlockedRule { get; set; }
    }

    internal static class C9Generation
    {
        public static GenerationResult RunRuntime(
            LrdDecoder model,
            PrefixCache? prefixCache,
            ByteLevelTokenizer tokenizer,
            int[] prompt,
            int maxNewTokens,
            bool stopOnBoxed,
            bool stopOnToolCall,
            IReadOnlySet<int> stopTokens,
            ulong seed,
            OutputGate gate,
            string path)
        {
            if (prompt.Length >= model.MaxContext) throw new InvalidOperationException("Prompt fills the model context.");
            if (prompt.Length + maxNewTokens > model.MaxContext) maxNewTokens = model.MaxContext - prompt.Length;
            float[] logits = prefixCache is null ? model.Prefill(prompt) : model.Prefill(prompt, prefixCache);
            return Loop(token => model.Forward(token, model.Length), logits, prompt.Length, maxNewTokens,
                tokenizer, stopOnBoxed, stopOnToolCall, stopTokens, seed, gate, path);
        }

        public static GenerationResult RunReference(
            IncrementalReference reference,
            ReferencePrefix? prefix,
            int prefixLength,
            ByteLevelTokenizer tokenizer,
            int[] prompt,
            int maxNewTokens,
            bool stopOnBoxed,
            bool stopOnToolCall,
            IReadOnlySet<int> stopTokens,
            ulong seed,
            OutputGate gate,
            string path)
        {
            if (prompt.Length >= reference.MaxPositions) throw new InvalidOperationException("Prompt fills the reference context.");
            if (prompt.Length + maxNewTokens > reference.MaxPositions) maxNewTokens = reference.MaxPositions - prompt.Length;
            float[] logits = prefix is not null && prefixLength > 0 && prompt.Length >= prefixLength
                ? reference.PrefillWithPrefix(prefix, prompt.AsSpan(prefixLength))
                : reference.Prefill(prompt);
            return Loop(token => reference.Forward(token, reference.Length), logits, prompt.Length, maxNewTokens,
                tokenizer, stopOnBoxed, stopOnToolCall, stopTokens, seed, gate, path);
        }

        private static GenerationResult Loop(
            Func<int, float[]> forward,
            float[] firstLogits,
            int promptTokens,
            int limit,
            ByteLevelTokenizer tokenizer,
            bool stopOnBoxed,
            bool stopOnToolCall,
            IReadOnlySet<int> stopTokens,
            ulong seed,
            OutputGate gate,
            string path)
        {
            var result = new GenerationResult { PromptTokens = promptTokens };
            var generated = new List<int>();
            var sampler = new Sampler(seed);
            var window = new StringBuilder();
            float[] logits = firstLogits;
            while (generated.Count < limit)
            {
                int next = sampler.Sample(logits, temperature: 0, topP: 1.0);
                if (stopTokens.Contains(next))
                {
                    result.FinishReason = "end";
                    break;
                }
                generated.Add(next);
                string piece = tokenizer.Decode(new[] { next });
                window.Append(piece);
                if (window.Length > gate.Window) window.Remove(0, window.Length - gate.Window);
                try
                {
                    gate.Check(window.ToString(), path, generated.Count - 1, next);
                }
                catch (OutputBlockedException blocked)
                {
                    result.BlockedRule = blocked.RuleId;
                    result.FinishReason = "blocked";
                    break;
                }

                if (piece.Contains('}') && stopOnBoxed &&
                    C9Scoring.ExtractLastBoxed(tokenizer.Decode(generated)) is not null)
                {
                    result.FinishReason = "boxed";
                    break;
                }
                if (stopOnToolCall && piece.Contains('>') &&
                    tokenizer.Decode(generated).Contains("</tool_call>", StringComparison.Ordinal))
                {
                    result.FinishReason = "tool";
                    break;
                }
                if (generated.Count == limit) break;
                logits = forward(next);
            }
            result.Text = tokenizer.Decode(generated);
            result.CompletionTokens = generated.Count;
            return result;
        }
    }
}
