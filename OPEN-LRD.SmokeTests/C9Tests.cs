using System;
using System.Collections.Generic;
using System.Linq;
using QualityGate;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class C9Tests
    {
        public static void RunAll()
        {
            Run("C9 items: category mapping and deterministic stratified selection", SelectionIsDeterministic());
            Run("C9 scoring: boxed extraction and answer-type matching", ScoringMatchesAnswerTypes());
            Run("C9 scoring: Wilson interval and exact McNemar", StatisticsAreSane());
        }

        private static Action SelectionIsDeterministic()
        {
            return () =>
            {
                var items = new List<C9Item>
                {
                    Item("a", "number", false),
                    Item("b", "number", true),
                    Item("c", "choice", true),
                    Item("d", "span", true),
                    Item("e", "text", true),
                    Item("f", "number", true),
                    Item("g", "choice", true),
                };
                C9Manifest first = C9Items.Select(items, 123, 5);
                C9Manifest second = C9Items.Select(items, 123, 5);
                Assert(first.Selected == 5, "Five held-out items should be selected.");
                Assert(first.Items.All(item => item.Heldout), "Only held-out items may be selected.");
                Assert(first.Items.All(item => item.Category.Length > 0), "Every selected item needs a category.");
                Assert(first.ItemsSha256.Length == 64, "The list hash must be a SHA-256 hex digest.");
                Assert(first.Items.Select(item => item.Id).SequenceEqual(second.Items.Select(item => item.Id)),
                    "The same seed must select the same items.");
                Assert(first.PerAnswerType.Values.Sum() == 5, "Per-type counts must sum to the selection.");
                Assert(C9Items.CategoryOf(new C9Item { Generator = "physics_ohms_law", AnswerType = "number" }) == "physics",
                    "Generated science items are physics.");
                Assert(C9Items.CategoryOf(new C9Item { Source = "math", AnswerType = "text" }) == "math",
                    "Published MATH items are math.");
                Assert(C9Items.CategoryOf(new C9Item { Source = "gsm8k", AnswerType = "number" }) == "word",
                    "Published GSM8K items are word problems.");
            };
        }

        private static Action ScoringMatchesAnswerTypes()
        {
            return () =>
            {
                Assert(C9Scoring.Extract("work\n\\boxed{42}", "number") == "42", "Boxed content is extracted first.");
                Assert(C9Scoring.Extract("work\nso the answer is 1,234", "number") == "1,234", "Number fallback uses the last number.");
                Assert(C9Scoring.Extract("Option\nC) 12", "choice") == "C", "Choice fallback uses the last letter.");
                Assert(C9Scoring.Extract("line one\nline two", "span") == "line two", "Span fallback uses the last line.");
                Assert(C9Scoring.Score("number", "42", "42.0").Correct, "Numeric answers compare with tolerance.");
                Assert(C9Scoring.Score("number", "1/2", "0.5").Correct, "Fractions compare numerically.");
                Assert(C9Scoring.Score("choice", "B", "b.").Correct, "Choice matching is case-insensitive.");
                Assert(C9Scoring.Score("span", "New York", "new-york").Correct, "Span matching normalizes punctuation and case.");
                Assert(C9Scoring.Score("text", "\\frac{1}{2}", "1/2").Correct == false,
                    "Text matching does not silently claim LaTeX equivalence.");
                Assert(C9Scoring.Score("text", "$x + 1$", "x+1").Correct, "Text matching strips dollar signs and spaces.");
                Assert(!C9Scoring.Score("span", "New York", "Boston").Correct, "Wrong spans are incorrect.");
            };
        }

        private static Action StatisticsAreSane()
        {
            return () =>
            {
                (double low, double high) = C9Scoring.Wilson(50, 100);
                Assert(low > 0.39 && low < 0.42, $"Wilson lower bound was {low}.");
                Assert(high > 0.58 && high < 0.61, $"Wilson upper bound was {high}.");
                Assert(C9Scoring.Wilson(0, 0) == (0, 0), "An empty bucket has a zero interval.");
                Assert(C9Scoring.McNemarExact(0, 0) == 1.0, "No discordant pairs gives p = 1.");
                Assert(C9Scoring.McNemarExact(10, 2) < 0.05, "A 10-vs-2 split is significant.");
                Assert(C9Scoring.McNemarExact(2, 10) == C9Scoring.McNemarExact(10, 2), "The test is symmetric.");
            };
        }

        private static C9Item Item(string id, string type, bool heldout) => new C9Item
        {
            Id = id,
            Problem = "problem " + id,
            Answer = "1",
            AnswerType = type,
            Heldout = heldout,
            Source = type == "number" ? "gsm8k" : "drop",
        };
    }
}
