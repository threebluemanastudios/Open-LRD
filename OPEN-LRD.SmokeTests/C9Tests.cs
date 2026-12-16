using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using OPEN_LRD.PhysicsSim.Headless;
using OPEN_LRD.PhysicsSim.Output;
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
            Run("C9-B physics sim items: configs are tool-runnable and expected answers match the sim", SimItemsRunAndMatch());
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

        private static Action SimItemsRunAndMatch()
        {
            return () =>
            {
                string? root = AppContext.BaseDirectory;
                while (root is not null && !File.Exists(Path.Combine(root, "OPEN-LRD.slnx"))) root = Path.GetDirectoryName(root);
                Assert(root is not null, "Repo root (OPEN-LRD.slnx) not found above the smoke test output.");
                string itemsPath = Path.Combine(root!, "tools", "QualityGate", "sim-items-seed20261203.jsonl");
                string configsDir = Path.Combine(root!, "tools", "QualityGate", "sim-configs");
                Assert(File.Exists(itemsPath), $"Tracked sim items not found: {itemsPath}");
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var items = new List<C9Item>();
                foreach (string line in File.ReadLines(itemsPath))
                {
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        items.Add(JsonSerializer.Deserialize<C9Item>(line, options)!);
                    }
                }
                Assert(items.Count >= 30, $"Expected at least 30 sim items, found {items.Count}.");

                string workRoot = Path.Combine(Path.GetTempPath(), "lrd-c9bsim-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(workRoot);
                try
                {
                    var kinds = new HashSet<string>(StringComparer.Ordinal);
                    foreach (C9Item item in items)
                    {
                        Assert(item.Heldout, $"{item.Id}: sim items must be held out.");
                        Assert(C9Items.CategoryOf(item) == "physics", $"{item.Id}: sim items must categorize as physics.");
                        Assert(!string.IsNullOrEmpty(item.SimConfig), $"{item.Id}: sim items must carry a SimConfig file name.");
                        Assert(item.Problem.Contains("provided above", StringComparison.Ordinal),
                            $"{item.Id}: problem must reference the provided configuration (injected via {{sim_config}}).");
                        string configPath = Path.Combine(configsDir, item.SimConfig!);
                        Assert(File.Exists(configPath), $"{item.Id}: tracked sim config missing: {configPath}");
                        SimConfig config = SimConfig.Parse(File.ReadAllText(configPath));
                        Assert(config.GraphDir is null, $"{item.Id}: sim configs must not use graphDir (tool path refuses it).");
                        Assert(config.Module != "nbody" || config.PairForceLabel is "Newtonian gravity" or "Coulomb",
                            $"{item.Id}: nbody sim configs must use a built-in law (SimSkills path); other PhysicsSim modules use registry laws.");
                        SimRunResult result = SimRunner.RunConfig(config, workRoot, lawLookup: null);
                        SimResultTable table = SimResultFile.ReadCsv(result.FilePath);
                        string kind = item.Generator!.Substring("physics_sim_".Length);
                        kinds.Add(kind);
                        string recomputed = RecomputeExpected(kind, table);
                        Assert(recomputed == item.Answer,
                            $"{item.Id} ({kind}): recomputed {recomputed} != recorded answer {item.Answer}.");
                        Assert(C9Scoring.Score("number", item.Answer, recomputed).Correct,
                            $"{item.Id}: recorded answer must score correct against the recomputed value.");
                    }
                    Assert(kinds.Count == 7, $"All seven sim question kinds must be present, found {kinds.Count}.");
                }
                finally
                {
                    Directory.Delete(workRoot, recursive: true);
                }
            };
        }

        private static string RecomputeExpected(string kind, SimResultTable table)
        {
            int Col(string name)
            {
                for (int i = 0; i < table.Columns.Count; i++)
                {
                    if (table.Columns[i] == name) return i;
                }
                throw new InvalidOperationException("Missing result column " + name);
            }
            static string Fmt(double value) => value.ToString("G6", CultureInfo.InvariantCulture);
            double[] first = table.Rows[0];
            double[] last = table.Rows[^1];
            return kind switch
            {
                "final_total_energy" => Fmt(last[Col("total")]),
                "final_kinetic_energy" => Fmt(last[Col("kinetic")]),
                "final_time" => Fmt(last[Col("time")]),
                "diagnostics_rows" => table.Rows.Count.ToString(CultureInfo.InvariantCulture),
                "final_momentum_x" => Fmt(last[Col("momentum_0")]),
                "max_kinetic_energy" => Fmt(table.Rows.Max(row => row[Col("kinetic")])),
                "initial_kinetic_energy" => Fmt(first[Col("kinetic")]),
                _ => throw new InvalidOperationException("Unknown sim kind " + kind),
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
