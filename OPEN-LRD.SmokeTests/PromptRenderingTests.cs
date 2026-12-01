using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Safety;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PromptRenderingTests
    {
        internal static void RunAll()
        {
            Run("Prompt rendering: paper RC placeholders match Appendix N", PaperPlaceholdersMatchFigures());
            Run("Prompt rendering: RC contexts are rendered at labeled positions", ContextsAreRendered());
            Run("Prompt rendering: strict custom prompts fail closed", StrictCustomPromptsFailClosed());
        }

        private static Action PaperPlaceholdersMatchFigures()
        {
            return () =>
            {
                IReadOnlyList<string> reasoning = PromptTemplate.Placeholders(RcPrompts.Paper.ReasoningPrompt);
                IReadOnlyList<string> summary = PromptTemplate.Placeholders(RcPrompts.Paper.SummaryPrompt);
                Assert(reasoning.SequenceEqual(new[] { "problem", "curr_summary" }),
                    "I_R placeholders should be problem then curr_summary.");
                Assert(summary.SequenceEqual(new[] { "problem", "existing_summary", "reasoning" }),
                    "I_S placeholders should be problem, existing_summary, then reasoning.");
                Assert(RcPrompts.Paper.Version == RcPromptTexts.Version, "Paper prompt version should match the constants.");
            };
        }

        private static Action ContextsAreRendered()
        {
            return () =>
            {
                const string problem = "PROBLEM_X@";
                const string reasoningTemplate =
                    "### INSTRUCTIONS\nReason step-by-step and return your final answer in \\boxed{{}}.\n" +
                    "### SUMMARY OF PREVIOUS ATTEMPT\n{curr_summary}\n### PROBLEM\n{problem}";
                const string summaryTemplate =
                    "### LATEST CANDIDATE SOLUTION\n{reasoning}\n### EXISTING SUMMARY\n{existing_summary}\n### PROBLEM\n{problem}";
                ScriptedModel model = new ScriptedModel(new[] { "REASON1@", "SUMMARY1@", "\\boxed{A}@" });
                RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()),
                    new RcConfig(2, 40, 40, null, 0.7, 0.8),
                    new RcPrompts("test-labels", reasoningTemplate, summaryTemplate), TestGate());
                RcOutcome outcome = decoder.Run(problem, 11);
                List<string> contexts = model.Contexts;

                Assert(outcome.Session.Turns.Count == 3, "A boxed second reasoning turn should end after three turns.");
                Assert(contexts.Count == 3, "Three contexts should have been generated.");
                Assert(!contexts.Any(context =>
                        context.Contains("{problem}", StringComparison.Ordinal) ||
                        context.Contains("{curr_summary}", StringComparison.Ordinal) ||
                        context.Contains("{existing_summary}", StringComparison.Ordinal) ||
                        context.Contains("{reasoning}", StringComparison.Ordinal)),
                    "No placeholder should reach the model.");

                int problemLabel = contexts[0].IndexOf("### PROBLEM", StringComparison.Ordinal);
                int problemText = contexts[0].IndexOf(problem, StringComparison.Ordinal);
                Assert(problemLabel >= 0 && problemText > problemLabel,
                    "The problem should appear after the ### PROBLEM label.");

                int summaryLabel = contexts[2].IndexOf("### SUMMARY OF PREVIOUS ATTEMPT", StringComparison.Ordinal);
                int summaryText = contexts[2].IndexOf("SUMMARY1@", StringComparison.Ordinal);
                Assert(summaryLabel >= 0 && summaryText > summaryLabel,
                    "The previous summary should appear after its label in the next reasoning turn.");

                Assert(contexts[0].Contains("\\boxed{}", StringComparison.Ordinal),
                    "The boxed-answer instruction should render with literal single braces.");
                Assert(!contexts[0].Contains("\\boxed{{}}", StringComparison.Ordinal),
                    "Escaped braces must not reach the model.");

                int candidateLabel = contexts[1].IndexOf("### LATEST CANDIDATE SOLUTION", StringComparison.Ordinal);
                int reasoningText = contexts[1].IndexOf("REASON1@", StringComparison.Ordinal);
                Assert(candidateLabel >= 0 && reasoningText > candidateLabel,
                    "The current reasoning turn should appear after its label in the summary context.");
            };
        }

        private static Action StrictCustomPromptsFailClosed()
        {
            return () =>
            {
                RcPrompts missing = new RcPrompts("bad-1", "R:{problem}", "S:{problem}\n{existing_summary}\n{reasoning}");
                RcDecoder decoder = new RcDecoder(new ScriptedModel(new[] { "a@" }),
                    new BpeTokenizer(Array.Empty<(int, int)>()),
                    new RcConfig(1, 10, 10, null, 0.7, 0.8), missing, TestGate());
                AssertThrows<ArgumentException>(() => decoder.Run("P@", 12),
                    "A custom reasoning prompt that omits curr_summary should be rejected by strict rendering.");
            };
        }

        private static OutputGate TestGate()
        {
            byte[] bytes = Encoding.UTF8.GetBytes(@"{
  ""version"": 1, ""window"": 64, ""matchTimeoutMs"": 50,
  ""rules"": [ { ""id"": ""never"", ""pattern"": ""\\bNEVER_MATCH\\b"" } ]
}");
            string hash = Convert.ToHexString(SHA256.HashData(bytes));
            return OutputGate.Create(OutputGateConfig.Load(bytes, hash));
        }
    }
}
