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
        private static readonly RcPrompts Prompts = new RcPrompts("test-1", "R:", "S:");

        internal static void RunAll()
        {
            Program.Run("BPE tokenizer: byte round trip, merges, and validation", BpeBehaves());
            Program.Run("RC loop: turns alternate with parent links and the length cap", RcLoopSequencesTurns());
            Program.Run("RC loop: a complete \\boxed{} stops after its reasoning turn", RcLoopStopsOnBoxed());
            Program.Run("RC loop: summaries feed the next reasoning and summary contexts", RcLoopChainsSummaries());
            Program.Run("RC loop: end-of-turn token finishes a turn without the token", RcLoopHonorsEndOfTurn());
            Program.Run("RC loop: contexts that exceed the model are rejected", RcLoopRejectsOverflow());
            Program.Run("RC loop: the same seed gives the same transcript", RcLoopIsDeterministic());
            Program.Run("RC answer extraction takes the last complete \\boxed{}", BoxedExtractionIsCorrect());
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
                RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(3), Prompts);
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
                RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(12), Prompts);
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
                RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(4), Prompts);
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
                RcDecoder decoder = new RcDecoder(model, tokenizer, SmallConfig(1, eot: '~'), Prompts);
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
                ScriptedModel small = new ScriptedModel(new[] { "a@" }, maxContext: 16);
                RcDecoder decoder = new RcDecoder(small, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(1, reasoningLimit: 40), Prompts);
                Program.AssertThrows<InvalidOperationException>(() => decoder.Run("P@", 5),
                    "A turn whose prompt plus limit exceeds the model context should be rejected.");
            };
        }

        private static Action RcLoopIsDeterministic()
        {
            return () =>
            {
                string[] Transcript(ulong seed)
                {
                    ScriptedModel model = new ScriptedModel(Enumerable.Repeat("q1@", 4));
                    RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), SmallConfig(2), Prompts);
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
    }
}
