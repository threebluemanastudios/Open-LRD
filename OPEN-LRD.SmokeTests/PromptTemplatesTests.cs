using System;
using System.Collections.Generic;
using System.Linq;
using OPEN_LRD.Reasoning;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PromptTemplatesTests
    {
        public static void RunAll()
        {
            Run("Prompt templates: registry entries are versioned, unique, and hashed", RegistryEntriesAreComplete());
            Run("Prompt templates: paper matches the Appendix N text", PaperMatchesAppendixN());
            Run("Prompt templates: categories, protocols, and tool subsets", CategoriesAndTools());
            Run("Prompt templates: physics exposes the sim placeholder", PhysicsRequiresSimConfig());
            Run("Prompt templates: unknown ids and categories fall back safely", LookupBehavior());
            Run("Prompt templates: shared tool instruction is stable", ToolInstructionIsShared());
        }

        private static Action RegistryEntriesAreComplete()
        {
            return () =>
            {
                string[] expected = { "paper", "word", "math", "physics", "chat", "code" };
                Assert(PromptTemplates.All.Select(entry => entry.Id).SequenceEqual(expected),
                    "Registry ids must be paper, word, math, physics, chat, code in order.");
                Assert(PromptTemplates.All.Select(entry => entry.Sha256).Distinct().Count() == expected.Length,
                    "Every template must have a distinct content hash.");
                foreach (PromptTemplateEntry entry in PromptTemplates.All)
                {
                    Assert(entry.Sha256.Length == 64 && entry.Sha256.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')),
                        $"Template '{entry.Id}' must expose a lowercase SHA-256 hex digest.");
                    Assert(!string.IsNullOrWhiteSpace(entry.Version), $"Template '{entry.Id}' needs a version.");
                    Assert(!string.IsNullOrWhiteSpace(entry.Category), $"Template '{entry.Id}' needs a category.");
                    Assert(!string.IsNullOrWhiteSpace(entry.ReasoningPrompt), $"Template '{entry.Id}' needs a reasoning prompt.");
                }
            };
        }

        private static Action PaperMatchesAppendixN()
        {
            return () =>
            {
                Assert(PromptTemplates.Paper.ReasoningPrompt == RcPromptTexts.ReasoningPrompt,
                    "The paper template must use the Appendix N reasoning prompt.");
                Assert(PromptTemplates.Paper.SummaryPrompt == RcPromptTexts.SummaryPrompt,
                    "The paper template must use the Appendix N summary prompt.");
                Assert(PromptTemplates.Paper.Version == RcPromptTexts.Version,
                    "The paper template version must match RcPromptTexts.Version.");
                Assert(PromptTemplates.Default.Id == "paper", "The default template is paper.");
                Assert(PromptTemplates.Word.ReasoningPrompt == PromptTemplates.Paper.ReasoningPrompt,
                    "The word template inherits the paper reasoning prompt.");
            };
        }

        private static Action CategoriesAndTools()
        {
            return () =>
            {
                Assert(PromptTemplates.Word.AnswerProtocol == PromptAnswerProtocol.Boxed, "Word is boxed.");
                Assert(PromptTemplates.Math.AnswerProtocol == PromptAnswerProtocol.Boxed, "Math is boxed.");
                Assert(PromptTemplates.Physics.AnswerProtocol == PromptAnswerProtocol.Boxed, "Physics is boxed.");
                Assert(PromptTemplates.Chat.AnswerProtocol == PromptAnswerProtocol.Free, "Chat is free-form.");
                Assert(PromptTemplates.Chat.SummaryPrompt is null, "Chat has no summary turn.");
                Assert(PromptTemplates.Word.ToolSubset.Count == 0, "Word is tool-free.");
                Assert(PromptTemplates.Math.ToolSubset.Contains("SymbolicSkills.*"), "Math exposes SymbolicSkills.*.");
                Assert(PromptTemplates.Physics.ToolSubset.Contains("SimSkills.RunSimulation") &&
                       PromptTemplates.Physics.ToolSubset.Contains("SimSkills.ReadResultSummary"),
                    "Physics exposes both sim tools.");
                Assert(PromptTemplates.Chat.ToolSubset.Count == 0, "Chat is tool-free.");
                Assert(PromptTemplates.Code.AnswerProtocol == PromptAnswerProtocol.Free, "Code is free-form.");
                Assert(PromptTemplates.Code.Category == "code" && PromptTemplates.Code.ToolSubset.Count == 0,
                    "Code is a tool-free code category.");
                Assert(PromptTemplates.ForCategory("math").Id == "math", "Category lookup finds math.");
                Assert(PromptTemplates.ForCategory("chat").Id == "chat", "Category lookup finds chat.");
                Assert(PromptTemplates.ForCategory("code").Id == "code", "Category lookup finds code.");
            };
        }

        private static Action PhysicsRequiresSimConfig()
        {
            return () =>
            {
                var placeholders = PromptTemplate.Placeholders(PromptTemplates.Physics.ReasoningPrompt);
                Assert(placeholders.Contains("sim_config"), "The physics prompt must carry a per-item {sim_config} placeholder.");
                Assert(placeholders.Contains("problem"), "The physics prompt must still carry the problem.");
                Assert(!PromptTemplate.Placeholders(PromptTemplates.Paper.ReasoningPrompt).Contains("sim_config"),
                    "The paper prompt must not require a sim config.");
            };
        }

        private static Action LookupBehavior()
        {
            return () =>
            {
                AssertThrows<KeyNotFoundException>(() => PromptTemplates.Get("missing"), "Unknown ids must throw.");
                Assert(PromptTemplates.ForCategory("unknown-category").Id == "paper",
                    "Unknown categories fall back to the default template.");
                Assert(PromptTemplates.Get("paper").Sha256 == PromptTemplates.Paper.Sha256,
                    "Lookup by id returns the same hashed entry.");
            };
        }

        private static Action ToolInstructionIsShared()
        {
            return () =>
            {
                Assert(PromptTemplates.ToolInstruction.Contains("<tool_call>", StringComparison.Ordinal) &&
                       PromptTemplates.ToolInstruction.Contains("</tool_call>", StringComparison.Ordinal),
                    "The shared tool instruction must describe the tool-call protocol.");
                Assert(PromptTemplates.Math.ReasoningPrompt.Contains(PromptTemplates.ToolInstruction, StringComparison.Ordinal) &&
                       PromptTemplates.Physics.ReasoningPrompt.Contains(PromptTemplates.ToolInstruction, StringComparison.Ordinal),
                    "Tool-capable templates must embed the shared instruction verbatim.");
                Assert(!PromptTemplates.Paper.ReasoningPrompt.Contains("<tool_call>", StringComparison.Ordinal),
                    "The tool-free paper prompt must not embed tool instructions.");
            };
        }
    }
}
