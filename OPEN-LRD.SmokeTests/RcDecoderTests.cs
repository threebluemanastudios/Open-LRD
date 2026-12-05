using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Inference;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    /// <summary>
    /// Scripted model for RC tests. Each generation (between Reset calls) takes the next plan from the queue.
    /// A token '@' ends a context, so the next output is plan[0]; each later fed token advances to the next plan
    /// character. Plans must end with '@' so that every context ends with '@'.
    /// </summary>
    internal sealed class ScriptedModel : ILocalModel
    {
        private readonly Queue<string> plans;
        private readonly List<string> finishedContexts = new List<string>();
        private StringBuilder current = new StringBuilder();
        private string plan = string.Empty;
        private int genIndex;
        private int length;

        public ScriptedModel(IEnumerable<string> plans, int maxContext = 4096)
        {
            this.plans = new Queue<string>(plans);
            MaxContext = maxContext;
        }

        public int VocabSize => 256;
        public int MaxContext { get; }
        public int Length => length;

        /// <summary>Text fed into each generation, in order. Includes the context and the generated text.</summary>
        public List<string> Contexts
        {
            get
            {
                List<string> all = new List<string>(finishedContexts);
                all.Add(current.ToString());
                return all;
            }
        }

        public float[] Forward(int token, int position)
        {
            if (position != length) throw new InvalidOperationException("Positions must be sequential.");
            length++;
            current.Append((char)token);
            genIndex = token == '@' ? 0 : genIndex + 1;
            char next = plan.Length == 0 ? 'x' : plan[Math.Min(genIndex, plan.Length - 1)];
            float[] logits = new float[VocabSize];
            logits[next] = 50f;
            return logits;
        }

        public void Reset()
        {
            if (length > 0 || current.Length > 0) finishedContexts.Add(current.ToString());
            current = new StringBuilder();
            length = 0;
            genIndex = 0;
            plan = plans.Count > 0 ? plans.Dequeue() : string.Empty;
        }
    }

    internal static class RcDecoderTests
    {
        private static readonly RcPrompts Prompts = new RcPrompts("test-1",
            "R:{curr_summary}\n{problem}", "S:{existing_summary}\n{reasoning}\n{problem}");

        /// <summary>Gate with one rule, matching the test rule text (Assembly.Load).</summary>
        private static readonly OPEN_LRD.Reasoning.Safety.OutputGate TestGate = BuildTestGate();

        private static OPEN_LRD.Reasoning.Safety.OutputGate BuildTestGate()
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(@"{
  ""version"": 1, ""window"": 64, ""matchTimeoutMs"": 50,
  ""rules"": [ { ""id"": ""dynamic-load"", ""pattern"": ""\\bAssembly\\.Load\\b"" } ]
}");
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            try
            {
                return OPEN_LRD.Reasoning.Safety.OutputGate.Create(OPEN_LRD.Reasoning.Safety.OutputGateConfig.Load(bytes, hash));
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException("TEST GATE: " + exception.GetType().Name + ": " + exception.Message + " | " + exception.InnerException?.Message);
            }
        }

        internal static void RunAll()
        {
            Program.Run("BPE tokenizer: byte round trip, merges, and validation", BpeBehaves());
            Program.Run("RC loop: turns alternate with parent links and the length cap", RcLoopSequencesTurns());
            Program.Run("RC loop: a complete \\boxed{} stops after its reasoning turn", RcLoopStopsOnBoxed());
            Program.Run("RC loop: summaries feed the next reasoning and summary contexts", RcLoopChainsSummaries());
            Program.Run("RC loop: end-of-turn token finishes a turn without the token", RcLoopHonorsEndOfTurn());
            Program.Run("RC loop: contexts that exceed the model are rejected", RcLoopRejectsOverflow());
            Program.Run("RC context budget: exact fit runs, one over is rejected, default fits 16384", RcContextBudgetBoundary());
            Program.Run("RC config: temperature 0 is accepted for greedy decoding", RcConfigAcceptsGreedy());
            Program.Run("RC loop: the same seed gives the same transcript", RcLoopIsDeterministic());
            Program.Run("RC answer extraction takes the last complete \\boxed{}", BoxedExtractionIsCorrect());
            Program.Run("RC output gate: a blocked turn ends the run with the trigger token", RcLoopBlocksOutput());
            Program.Run("RC decoder refuses to run without a gate", RcRequiresGate());
            Program.Run("RC output gate: summary turns are gated too", RcSummaryTurnIsGated());
            Program.Run("RC output gate: every output path is checked, including the last token", RcEveryOutputPathIsGated());
            Program.Run("RC prompts: empty summary sections are omitted, filled ones are kept", RcEmptySummarySectionIsOmitted());
            Program.Run("RC loop: any extra stop token ends a turn without the token", RcLoopHonorsExtraStopTokens());
            Program.Run("RC loop: turn prefix and suffix frame every turn prompt", RcLoopFramesTurns());
        }

        private static Action RcLoopFramesTurns()
        {
            return () =>
            {
                var model = new ScriptedModel(new[] { "ab@" });
                var config = new RcConfig(1, 40, 40, null, 0.7, 0.8) { TurnPrefix = "[[", TurnSuffix = "]]" };
                var rc = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), config, Prompts, TestGate);
                rc.Run("P@", 1);
                Program.Assert(model.Contexts[0].StartsWith("[[", StringComparison.Ordinal) &&
                               model.Contexts[0].Contains("]]", StringComparison.Ordinal),
                    "The reasoning turn prompt should be wrapped in the configured prefix and suffix.");
            };
        }

        private static Action RcLoopHonorsExtraStopTokens()
        {
            return () =>
            {
                const int stop = (int)'|';
                // Plan emits "abc|def@": the '|' should end the reasoning turn.
                var model = new ScriptedModel(new[] { "abc|def@" });
                var config = new RcConfig(1, 40, 40, null, 0.7, 0.8) { ExtraStopTokens = new[] { stop } };
                var rc = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), config, Prompts, TestGate);
                RcOutcome outcome = rc.Run("P@", 1);
                RcTurn first = outcome.Session.Turns[0];
                Program.Assert(first.Text == "abc", "Turn text should stop before the extra stop token. Got: [" + first.Text + "] " + first.FinishReason);
                Program.Assert(first.FinishReason == "end", "Extra stop token should finish the turn as 'end'.");
            };
        }

        private static Action RcEmptySummarySectionIsOmitted()
        {
            return () =>
            {
                const string template = "### PROBLEM\n{problem}\n\n### SUMMARY OF PREVIOUS ATTEMPT\n{curr_summary}\n\n### INSTRUCTIONS\nGo.";
                string first = PromptTemplate.RenderSkippingEmpty(template, new Dictionary<string, string>
                {
                    ["problem"] = "hello",
                    ["curr_summary"] = string.Empty
                });
                Program.Assert(first == "### PROBLEM\nhello\n\n### INSTRUCTIONS\nGo.",
                    "An empty summary must remove its whole section, including the header.");
                Program.Assert(!first.Contains("SUMMARY OF PREVIOUS ATTEMPT", StringComparison.Ordinal),
                    "No summary header should appear on the first turn.");

                string later = PromptTemplate.RenderSkippingEmpty(template, new Dictionary<string, string>
                {
                    ["problem"] = "hello",
                    ["curr_summary"] = "prior work"
                });
                Program.Assert(later.Contains("### SUMMARY OF PREVIOUS ATTEMPT\nprior work\n\n"),
                    "A non-empty summary must be rendered in its section.");
            };
        }

        private static RcConfig SmallConfig(int turns, int reasoningLimit = 40, int summaryLimit = 40, int? eot = null) =>
            new RcConfig(turns, reasoningLimit, summaryLimit, eot, 0.7, 0.8);

        private static Action BpeBehaves()
        {
            return () =>
            {
                BpeTokenizer plain = new BpeTokenizer(Array.Empty<(int, int)>());
                Program.Assert(plain.VocabSize == 256, "Without merges the vocabulary is the 256 bytes.");
                int[] encoded = plain.Encode("hi");
                Program.Assert(encoded.SequenceEqual(new[] { (int)'h', (int)'i' }) && plain.Decode(encoded) == "hi",
                    "Byte-level encoding should round trip.");
                Program.Assert(plain.Encode("").Length == 0, "Empty text encodes to no tokens.");
                Program.Assert(plain.Decode(plain.Encode("é€")) == "é€", "Multi-byte UTF-8 should round trip.");

                BpeTokenizer merged = new BpeTokenizer(new[] { ((int)'h', (int)'i'), (256, (int)' ') });
                int[] tokens = merged.Encode("hi hi");
                Program.Assert(tokens.SequenceEqual(new[] { 257, 256 }),
                    "Merges should apply in rank order: (h,i) then (256,' ').");
                Program.Assert(merged.Decode(tokens) == "hi hi", "Merged tokens should decode to the original text.");
                Program.AssertThrows<ArgumentException>(() => new BpeTokenizer(new[] { (300, 1) }),
                    "A merge must reference ids that already exist.");
                Program.AssertThrows<ArgumentException>(() => new BpeTokenizer(new[] { ((int)'a', (int)'b'), ((int)'a', (int)'b') }),
                    "A merge must not repeat an earlier pair.");
                Program.AssertThrows<ArgumentOutOfRangeException>(() => plain.Decode(new[] { 999 }),
                    "Decoding an unknown id should be rejected.");
            };
        }

        private static Action RcLoopSequencesTurns()
        {
            return () =>
            {
                ScriptedModel model = new ScriptedModel(Enumerable.Repeat("abc@", 6));
                RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(3), Prompts, TestGate);
                RcOutcome outcome = decoder.Run("P@", 1);
                List<RcTurn> turns = outcome.Session.Turns.ToList();
                Program.Assert(turns.Count == 6, "Three rounds should produce three reasoning and three summary turns.");
                Program.Assert(turns.Where((_, index) => index % 2 == 0).All(t => t.Kind == RcTurnKind.Reasoning) &&
                    turns.Where((_, index) => index % 2 == 1).All(t => t.Kind == RcTurnKind.Summary),
                    "Turns should alternate reasoning then summary.");
                Program.Assert(turns[0].ParentTurnId == null, "The first reasoning turn has no parent.");
                Program.Assert(turns[1].ParentTurnId == turns[0].TurnId, "A summary turn's parent is the reasoning turn before it.");
                Program.Assert(turns[2].ParentTurnId == turns[1].TurnId, "A reasoning turn's parent is the previous summary turn.");
                Program.Assert(outcome.Answer == null, "Without \\boxed{} there is no answer.");
                Program.Assert(turns[0].FinishReason == "length", "A turn that hits its limit finishes with length.");
            };
        }

        private static Action RcLoopStopsOnBoxed()
        {
            return () =>
            {
                ScriptedModel model = new ScriptedModel(new[] { "x\\boxed{42}@" });
                RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(12), Prompts, TestGate);
                RcOutcome outcome = decoder.Run("P@", 2);
                Program.Assert(outcome.Session.Turns.Count == 1, "A complete boxed answer should stop after the first reasoning turn.");
                Program.Assert(outcome.Session.Turns[0].FinishReason == "boxed", "The turn should finish as boxed.");
                Program.Assert(outcome.Answer == "42", "The answer should be the boxed content.");
            };
        }

        private static Action RcLoopChainsSummaries()
        {
            return () =>
            {
                ScriptedModel model = new ScriptedModel(new[] { "r1@", "s1@", "x\\boxed{7}@" });
                RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(4), Prompts, TestGate);
                RcOutcome outcome = decoder.Run("P@", 3);
                List<string> contexts = model.Contexts;
                Program.Assert(contexts.Count == 3, "Three generations should run: reasoning, summary, then a reasoning turn that boxes.");
                Program.Assert(contexts[1].Contains("r1@"), "The summary context should contain this round's reasoning turn.");
                Program.Assert(contexts[2].Contains("s1@"), "The next reasoning context should contain the previous summary.");
                Program.Assert(outcome.Answer == "7", "The answer comes from the last reasoning turn.");
            };
        }

        private static Action RcLoopHonorsEndOfTurn()
        {
            return () =>
            {
                ScriptedModel model = new ScriptedModel(new[] { "ab~@" });
                BpeTokenizer tokenizer = new BpeTokenizer(Array.Empty<(int, int)>());
                RcDecoder decoder = new RcDecoder(model, tokenizer, SmallConfig(1, eot: '~'), Prompts, TestGate);
                RcOutcome outcome = decoder.Run("P@", 4);
                RcTurn turn = outcome.Session.Turns[0];
                Program.Assert(turn.Kind == RcTurnKind.Reasoning && turn.FinishReason == "end" && turn.Text == "ab",
                    "The end-of-turn token should end the turn and be excluded.");
            };
        }

        private static Action RcLoopRejectsOverflow()
        {
            return () =>
            {
                // Budget: H_R + 2 * H_S = 40 + 80 = 120 must be below the context, so a 16-position model is rejected up front.
                ScriptedModel tiny = new ScriptedModel(new[] { "a@" }, maxContext: 16);
                Program.AssertThrows<ArgumentException>(() => new RcDecoder(tiny, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(1, reasoningLimit: 40), Prompts, TestGate),
                    "A configuration whose worst-case summary turn cannot fit the model should be rejected at construction.");

                // A prompt longer than the room left for it is rejected per turn.
                ScriptedModel small = new ScriptedModel(new[] { "a@" }, maxContext: 16);
                RcDecoder decoder = new RcDecoder(small, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(1, reasoningLimit: 8, summaryLimit: 2), Prompts, TestGate);
                Program.AssertThrows<InvalidOperationException>(() => decoder.Run(new string('P', 20) + "@", 5),
                    "A turn whose prompt plus limit exceeds the model context should be rejected.");
            };
        }

        private static Action RcConfigAcceptsGreedy()
        {
            return () =>
            {
                RcConfig greedy = new RcConfig(1, 40, 40, null, temperature: 0.0, topP: 0.8);
                Program.Assert(greedy.Temperature == 0.0, "Temperature 0 must be retained for greedy decoding.");
                Program.AssertThrows<ArgumentOutOfRangeException>(
                    () => new RcConfig(1, 40, 40, null, temperature: -0.1, topP: 0.8),
                    "Negative temperature must still be rejected.");
            };
        }

        private static Action RcContextBudgetBoundary()
        {
            return () =>
            {
                BpeTokenizer tokenizer = new BpeTokenizer(Array.Empty<(int, int)>());
                const int limit = 10; // enough for "\boxed{1}" (9 characters), so the turn ends on the box
                // The reasoning template renders as "R:\n" + problem; the leading summary is empty on turn one.
                string problem = "PROBLEM@";
                int promptLength = tokenizer.Encode("R:\n" + problem).Length;

                // Exactly at the limit: prompt + limit == MaxContext must run without throwing.
                ScriptedModel atLimit = new ScriptedModel(new[] { "x\\boxed{1}@" }, maxContext: promptLength + limit);
                RcDecoder atDecoder = new RcDecoder(atLimit, tokenizer, SmallConfig(1, reasoningLimit: limit, summaryLimit: 1), Prompts, TestGate);
                RcOutcome atOutcome = atDecoder.Run(problem, 1);
                Program.Assert(atOutcome.Session.Turns.Count == 1 && atOutcome.Session.Turns[0].PromptTokens == promptLength,
                    "A prompt that exactly fills the budget should run.");

                // One position over: rejected.
                ScriptedModel overBy1 = new ScriptedModel(new[] { "x@" }, maxContext: promptLength + limit - 1);
                RcDecoder overDecoder = new RcDecoder(overBy1, tokenizer, SmallConfig(1, reasoningLimit: limit, summaryLimit: 1), Prompts, TestGate);
                Program.AssertThrows<InvalidOperationException>(() => overDecoder.Run(problem, 1),
                    "A prompt one position over the budget should be rejected.");

                // The default configuration for a 16384-position model fits: H_R = 10240, and a full reasoning turn
                // plus a full summary turn fit with the reserve for the prompt.
                RcConfig paper = RcConfig.Default(16384);
                Program.Assert(paper.ReasoningTokenLimit == 10240 && paper.SummaryTokenLimit == 2048,
                    "Default budget for 16384 positions should be H_R = 10240, H_S = 2048.");
                RcConfig.ValidateBudget(paper, 16384);
                Program.Assert(paper.ReasoningTokenLimit + 2 * paper.SummaryTokenLimit + RcConfig.DefaultPromptReserve == 16384,
                    "The default budget should use the whole context: reserve + H_R + 2 * H_S.");
                Program.AssertThrows<ArgumentOutOfRangeException>(() => RcConfig.Default(4096),
                    "A context too small for the reserve and two summaries should be rejected.");

                // A full-length turn that reaches MaxContext: a reasoning turn fills H_R, then the summary turn carries it.
                // Reserve 24 covers the rendered prompt templates, the problem, and newlines.
                ScriptedModel full = new ScriptedModel(Enumerable.Repeat("r@", 4), maxContext: 40 + 2 * 10 + 24);
                RcConfig fullConfig = new RcConfig(2, 40, 10, null, 0.7, 0.8);
                RcDecoder fullDecoder = new RcDecoder(full, tokenizer, fullConfig, Prompts, TestGate);
                RcOutcome fullOutcome = fullDecoder.Run("P@", 2);
                Program.Assert(fullOutcome.Session.Turns.Count >= 2, "A full context should complete at least one reasoning and summary turn.");
            };
        }

        private static Action RcLoopIsDeterministic()
        {
            return () =>
            {
                string[] Transcript(ulong seed)
                {
                    ScriptedModel model = new ScriptedModel(Enumerable.Repeat("q1@", 4));
                    RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(2), Prompts, TestGate);
                    return decoder.Run("P@", seed).Session.Turns.Select(t => t.Text).ToArray();
                }
                Program.Assert(Transcript(9).SequenceEqual(Transcript(9)), "The same seed should give the same transcript.");
            };
        }

        private static Action BoxedExtractionIsCorrect()
        {
            return () =>
            {
                Program.Assert(RcDecoder.ExtractLastBoxed("a \\boxed{1} b \\boxed{x{y}z}") == "x{y}z",
                    "The last complete box should win, including nested braces.");
                Program.Assert(RcDecoder.ExtractLastBoxed("\\boxed{1} \\boxed{2") == "1",
                    "An unclosed last box should be ignored in favour of the last complete one.");
                Program.Assert(RcDecoder.ExtractLastBoxed("no box here") == null, "Text without a box has no answer.");
                Program.Assert(RcDecoder.ExtractLastBoxed("\\boxed{open") == null, "An unclosed box is not an answer.");
            };
        }
        private static Action RcLoopBlocksOutput()
        {
            return () =>
            {
                int before = TestGate.Blocks.Count;
                ScriptedModel model = new ScriptedModel(new[] { "x Assembly.Load@" });
                RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(3), Prompts, TestGate);
                OPEN_LRD.Reasoning.Safety.OutputBlockedException? blocked = null;
                try { decoder.Run("P@", 7); }
                catch (OPEN_LRD.Reasoning.Safety.OutputBlockedException caught) { blocked = caught; }
                Assert(blocked is not null, "Matching output should end the RC run with OutputBlockedException.");
                Assert(blocked!.RuleId == "dynamic-load" && blocked.TriggerText == "Assembly.Load",
                    "The block should carry the rule and the matched text.");
                Assert(blocked.Path.Contains("turn 0 (reasoning)"), "The block path should name the session and turn.");
                // "x Assembly.Load": the match completes on the final 'd', which is generated token 14.
                Assert(blocked.TokenIndex == 14 && blocked.TokenId == 'd',
                    $"The trigger should be the completing token (index 14, id 'd'), got {blocked.TokenIndex}/{blocked.TokenId}.");
                Assert(TestGate.Blocks.Count == before + 1, "The block should be logged in the gate.");
            };
        }

        private static Action RcSummaryTurnIsGated()
        {
            return () =>
            {
                // Reasoning is clean and does not box, so the run reaches the summary turn, which contains the trigger.
                ScriptedModel model = new ScriptedModel(new[] { "r1@", "s Assembly.Load@" });
                RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(2), Prompts, TestGate);
                OPEN_LRD.Reasoning.Safety.OutputBlockedException? blocked = null;
                try { decoder.Run("P@", 8); }
                catch (OPEN_LRD.Reasoning.Safety.OutputBlockedException caught) { blocked = caught; }
                Assert(blocked is not null && blocked.Path.Contains("(summary)"),
                    "A block in a summary turn should end the run and name the summary path.");
            };
        }

        /// <summary>
        /// Every RC text path goes through Generate, which checks each generated token. A trigger that completes on the
        /// final token before the limit (no token after it), or on a token that ends a boxed turn, must still be blocked.
        /// </summary>
        private static Action RcEveryOutputPathIsGated()
        {
            return () =>
            {
                // Trigger completes on the 13th and last allowed token of a length-limited reasoning turn.
                ScriptedModel lastToken = new ScriptedModel(new[] { "Assembly.Load@" });
                RcDecoder lastDecoder = new RcDecoder(lastToken, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(1, reasoningLimit: 13), Prompts, TestGate);
                OPEN_LRD.Reasoning.Safety.OutputBlockedException? atLimit = null;
                try { lastDecoder.Run("P@", 9); }
                catch (OPEN_LRD.Reasoning.Safety.OutputBlockedException caught) { atLimit = caught; }
                Assert(atLimit is not null && atLimit.Path.Contains("(reasoning)") && atLimit.TokenIndex == 12,
                    "A trigger on the final token before the limit must be blocked on the reasoning path.");

                // Same trigger on the boxed-completing path: the box and the trigger share a turn.
                ScriptedModel boxed = new ScriptedModel(new[] { "\\boxed{Assembly.Load}@" });
                RcDecoder boxedDecoder = new RcDecoder(boxed, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(1), Prompts, TestGate);
                OPEN_LRD.Reasoning.Safety.OutputBlockedException? afterBox = null;
                try { boxedDecoder.Run("P@", 20); }
                catch (OPEN_LRD.Reasoning.Safety.OutputBlockedException caught) { afterBox = caught; }
                Assert(afterBox is not null && afterBox.TriggerText == "Assembly.Load", "A trigger inside the box that completes the turn must still be blocked.");
            };
        }

        private static Action RcRequiresGate()
        {
            return () =>
            {
                AssertThrows<ArgumentNullException>(() => new RcDecoder(new ScriptedModel(new[] { "a@" }),
                    new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(1), Prompts, null!),
                    "A null gate should be rejected.");
            };
        }
    }
}
