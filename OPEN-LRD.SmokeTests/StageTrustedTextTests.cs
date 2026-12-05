using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OPEN_LRD;
using OPEN_LRD.Foundations;
using OPEN_LRD.Reasoning;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class StageTrustedTextTests
    {
        public static void RunAll()
        {
            Run("StageTrustedText: promotes text with the shared sense, usage, and POS.Text", PromotesWithSharedIdentity());
            Run("StageTrustedText: repeated and overlapping text is idempotent", StagingIsIdempotent());
            Run("StageTrustedText: staged problem and answer can be linked for C12", StagedSentencesCanBeLinked());
            Run("StageTrustedText: empty text is rejected", EmptyTextIsRejected());
        }

        private static Action PromotesWithSharedIdentity()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                try
                {
                    core.ResetCore();
                    core.InitializeCore();
                    const string text = "2 + 2 = 4";
                    Guid sentenceId = core.StageTrustedText(text);
                    SentenceBox sentence = core.GetTrustedSentenceBox(sentenceId) ??
                                           throw new InvalidOperationException("Staged sentence should be trusted.");
                    Assert(sentence.GetSenseID() == LRD_Core.RcTextSenseId, "Sentence should use the shared RcText sense.");
                    Assert(ReadText(core, sentence) == text, "Staged sentence should reconstruct the exact text.");
                    foreach (Guid wordId in sentence.GetWords() ?? new List<Guid>())
                    {
                        WordBox word = core.GetTrustedWordBox(wordId) ??
                                       throw new InvalidOperationException("Every staged word should be trusted.");
                        Assert(word.GetPartOfSpeech() == PartOfSpeech.Text, "Every staged word should be PartOfSpeech.Text.");
                        Assert(word.GetSenseID() == LRD_Core.RcTextSenseId, "Every staged word should use the shared sense.");
                        Assert(word.GetUsageID() == LRD_Core.RcTextUsageId, "Every staged word should use the shared usage.");
                        foreach (Guid symbolId in word.GetSymbols() ?? new List<Guid>())
                            Assert(core.GetTrustedSymbolBox(symbolId) != null, "Every staged symbol should be trusted.");
                    }
                    Assert(core.GetTrustedSenseBox(LRD_Core.RcTextSenseId) != null, "RcText sense should be registered lazily.");
                    Assert(core.GetTrustedUsageBox(LRD_Core.RcTextUsageId) != null, "RcText usage should be registered lazily.");
                }
                finally
                {
                    core.ResetCore();
                }
            };
        }

        private static Action StagingIsIdempotent()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                try
                {
                    core.ResetCore();
                    core.InitializeCore();
                    Guid first = core.StageTrustedText("hello world");
                    int wordsAfterFirst = core.GetTrustedNodes(NodeTargetKind.Word).Count;
                    Guid second = core.StageTrustedText("hello world");
                    int wordsAfterSecond = core.GetTrustedNodes(NodeTargetKind.Word).Count;
                    Assert(first == second, "Re-staging identical text should return the same sentence.");
                    Assert(wordsAfterFirst == wordsAfterSecond, "Re-staging identical text should not add words.");

                    Guid overlap = core.StageTrustedText("hello there");
                    Assert(overlap != first, "Different text should produce a different sentence.");
                    int wordsAfterOverlap = core.GetTrustedNodes(NodeTargetKind.Word).Count;
                    Assert(wordsAfterOverlap == wordsAfterSecond + 1,
                        "Overlapping text should add only the new word ('there').");
                }
                finally
                {
                    core.ResetCore();
                }
            };
        }

        private static Action StagedSentencesCanBeLinked()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                try
                {
                    core.ResetCore();
                    core.InitializeCore();
                    Guid problem = core.StageTrustedText("What is 2 plus 2?");
                    Guid answer = core.StageTrustedText("4");
                    Guid source = core.GetTrustedNodeByTarget(NodeTargetKind.Sentence, problem)?.GetNodeID()
                                   ?? throw new InvalidOperationException("Problem sentence node missing.");
                    Guid target = core.GetTrustedNodeByTarget(NodeTargetKind.Sentence, answer)?.GetNodeID()
                                   ?? throw new InvalidOperationException("Answer sentence node missing.");
                    bool added = core.AddReasoningLink(source, target, NodeRelationType.Custom, 0.5, "step:test", "stage-trusted-text-test");
                    Assert(added, "A labeled problem-to-answer edge should be accepted between trusted sentences.");
                    Assert(core.FindBestLinkPath(source, target, new LinkLearningOptions(
                            costWeight: 1.0, maxCost: 10.0, penaltyThreshold: 0.5, penaltyStep: 0.2,
                            penaltyDecay: 0.5, maxHops: 4, maxRelaxations: 1000)).Best is not null,
                        "The staged edge should be findable by the path search.");
                }
                finally
                {
                    core.ResetCore();
                }
            };
        }

        private static Action EmptyTextIsRejected()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                try
                {
                    core.ResetCore();
                    core.InitializeCore();
                    AssertThrows<ArgumentException>(() => core.StageTrustedText("   "), "Whitespace-only text must be rejected.");
                }
                finally
                {
                    core.ResetCore();
                }
            };
        }

        private static string ReadText(LRD_Core core, SentenceBox sentence)
        {
            var builder = new StringBuilder();
            foreach (Guid wordId in sentence.GetWords() ?? new List<Guid>())
            {
                WordBox word = core.GetTrustedWordBox(wordId) ??
                               throw new InvalidOperationException($"Word '{wordId}' is not trusted.");
                foreach (Guid symbolId in word.GetSymbols() ?? new List<Guid>())
                {
                    SymbolBox symbol = core.GetTrustedSymbolBox(symbolId) ??
                                       throw new InvalidOperationException($"Symbol '{symbolId}' is not trusted.");
                    builder.Append(symbol.GetSymbolChar());
                }
            }
            return builder.ToString();
        }
    }
}
