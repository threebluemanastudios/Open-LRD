using System;
using System.Collections.Generic;
using System.Linq;
using OPEN_LRD.Reasoning;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class StopSequenceTests
    {
        public static void RunAll()
        {
            Run("Stop sequences: empty matcher never matches", EmptyMatcher());
            Run("Stop sequences: match index is the sequence start", MatchIndex());
            Run("Stop sequences: earliest match wins", EarliestWins());
            Run("Stop sequences: ties prefer the longest sequence", LongestTie());
            Run("Stop sequences: split pieces are detected", SplitPieces());
            Run("Stop sequences: code defaults are conservative", CodeDefaults());
        }

        private static Action EmptyMatcher()
        {
            return () =>
            {
                var matcher = new StopSequenceMatcher(null);
                Assert(!matcher.HasSequences, "null sequences must be empty");
                Assert(!matcher.TryFind("anything", out int index, out string? sequence), "empty matcher must not match");
                Assert(index == -1 && sequence is null, "empty matcher returns no index or sequence");
            };
        }

        private static Action MatchIndex()
        {
            return () =>
            {
                var matcher = new StopSequenceMatcher(new[] { "## Usage" });
                Assert(matcher.TryFind("code\n## Usage\nmore", out int index, out string? sequence), "must match");
                Assert(index == 5, $"expected index 5, got {index}");
                Assert(sequence == "## Usage", "must report the matched sequence");
                Assert(!matcher.TryFind("code only", out _, out _), "absent sequence must not match");
            };
        }

        private static Action EarliestWins()
        {
            return () =>
            {
                var matcher = new StopSequenceMatcher(new[] { "###", "<br" });
                Assert(matcher.TryFind("a<br>b###", out int index, out string? sequence), "must match");
                Assert(index == 1 && sequence == "<br", $"earliest <br expected, got {index}/{sequence}");
            };
        }

        private static Action LongestTie()
        {
            return () =>
            {
                var matcher = new StopSequenceMatcher(new[] { "abc", "abcd" });
                Assert(matcher.TryFind("xxabcd", out int index, out string? sequence), "must match");
                Assert(index == 2 && sequence == "abcd", $"longest tie expected, got {index}/{sequence}");
            };
        }

        private static Action SplitPieces()
        {
            return () =>
            {
                var matcher = new StopSequenceMatcher(new[] { "<blockquote" });
                string text = string.Empty;
                bool matched = false;
                foreach (string piece in new[] { "a<bl", "ockq", "uote>tail" })
                {
                    text += piece;
                    if (matcher.TryFind(text, out int index, out _))
                    {
                        matched = true;
                        Assert(index == 1, $"expected match at 1, got {index}");
                        break;
                    }
                }
                Assert(matched, "split stop sequence must be detected");
            };
        }

        private static Action CodeDefaults()
        {
            return () =>
            {
                Assert(PromptTemplates.CodeStopSequences.Contains("<br"), "code stops include <br");
                Assert(PromptTemplates.CodeStopSequences.Contains("<blockquote"), "code stops include <blockquote");
                Assert(PromptTemplates.CodeStopSequences.Contains("## Usage"), "code stops include ## Usage");
                Assert(PromptTemplates.CodeStopSequences.Contains("###"), "code stops include ###");
                Assert(!PromptTemplates.CodeStopSequences.Contains("https://"), "URL stops are opt-in");
                Assert(PromptTemplates.UrlStopSequences.Contains("https://") && PromptTemplates.UrlStopSequences.Contains("http://"),
                    "URL stop list is available");
                Assert(PromptTemplates.Code.AnswerProtocol == PromptAnswerProtocol.Free, "Code is free-form");
                Assert(PromptTemplates.Code.SummaryPrompt is null, "Code has no summary turn");
                Assert(PromptTemplates.Code.Category == "code", "Code category is code");
            };
        }
    }
}
