using System;
using System.Collections.Generic;
using OPEN_LRD.Reasoning;

namespace OPEN_LRD.Desktop.Services
{
    /// <summary>Builds the exact Direct Single-Turn prompt: optional template text plus chat framing.</summary>
    internal static class DirectPromptFormatter
    {
        /// <summary>Applies a registered Chat/Code prompt template, substituting the user prompt for {problem}.</summary>
        /// <param name="prompt">Trimmed user prompt.</param>
        /// <param name="templateId">Registry id, or null/empty for the raw prompt.</param>
        /// <exception cref="ArgumentException">The template id is unknown.</exception>
        public static string ApplyTemplate(string prompt, string? templateId)
        {
            if (string.IsNullOrWhiteSpace(templateId)) return prompt;
            PromptTemplateEntry template;
            try
            {
                template = PromptTemplates.Get(templateId);
            }
            catch (KeyNotFoundException)
            {
                throw new ArgumentException($"Unknown prompt template id '{templateId}'.", nameof(templateId));
            }
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string placeholder in PromptTemplate.Placeholders(template.ReasoningPrompt))
                values[placeholder] = string.Equals(placeholder, "problem", StringComparison.Ordinal) ? prompt : string.Empty;
            return PromptTemplate.RenderSkippingEmpty(template.ReasoningPrompt, values);
        }

        /// <summary>Wraps a prompt in Phi or ChatML chat framing when requested and supported.</summary>
        /// <param name="prompt">Prompt text after template rendering.</param>
        /// <param name="useChatTemplate">Whether the operator enabled chat framing.</param>
        /// <param name="hasPhi">Tokenizer exposes the Phi &lt;|system|&gt;/&lt;|user|&gt;/&lt;|assistant|&gt;/&lt;|end|&gt; specials.</param>
        /// <param name="hasChatMl">Tokenizer exposes ChatML &lt;|im_start|&gt;/&lt;|im_end|&gt; specials.</param>
        public static string ApplyChatFraming(string prompt, bool useChatTemplate, bool hasPhi, bool hasChatMl)
        {
            if (!useChatTemplate) return prompt;
            if (hasPhi) return $"<|user|>{prompt}<|end|><|assistant|>";
            if (hasChatMl) return $"<|im_start|>user\n{prompt}<|im_end|>\n<|im_start|>assistant\n";
            return prompt;
        }

        /// <summary>Returns Phi special detection for a tokenizer special table.</summary>
        /// <param name="specials">Tokenizer special token table.</param>
        public static bool HasPhiSpecials(IReadOnlyDictionary<string, int> specials)
        {
            ArgumentNullException.ThrowIfNull(specials);
            return specials.ContainsKey("<|system|>") && specials.ContainsKey("<|user|>") &&
                   specials.ContainsKey("<|assistant|>") && specials.ContainsKey("<|end|>");
        }

        /// <summary>Returns ChatML special detection for a tokenizer special table.</summary>
        /// <param name="specials">Tokenizer special token table.</param>
        public static bool HasChatMlSpecials(IReadOnlyDictionary<string, int> specials)
        {
            ArgumentNullException.ThrowIfNull(specials);
            return specials.ContainsKey("<|im_start|>") && specials.ContainsKey("<|im_end|>");
        }
    }
}
