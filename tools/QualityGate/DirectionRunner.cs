using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OPEN_LRD;
using OPEN_LRD.Foundations;
using OPEN_LRD.Persistence;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Inference;
using LrdDecoder = OPEN_LRD.Reasoning.Inference.Decoder;

namespace QualityGate
{
    internal sealed partial class QualityGateRunner
    {
        public string RunDirection(C9Manifest manifest, string storePath, string directionOutputDirectory)
        {
            if (!string.Equals(storePath, "in-memory", StringComparison.OrdinalIgnoreCase) && !Directory.Exists(storePath))
                throw new DirectoryNotFoundException("The C12 store copy was not found: " + storePath);
            Directory.CreateDirectory(directionOutputDirectory);

            List<DirectionItem> items = ScoreDirectionItems(manifest);
            model = null!;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Console.WriteLine($"working set after model release: {System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024)} MB");
            var reports = new List<DirectionReport>();
            foreach (bool labelRanking in new[] { false, true })
            {
                LoadDirectionStore(storePath);
                LRD_Core core = LRD_Core.Instance;
                DirectionReport report = DirectionHarness.Apply(core, items, labelRanking);
                string name = labelRanking ? "L1" : "L0";
                string persisted = Path.Combine(directionOutputDirectory, "store-" + name);
                report.PersistenceStore = persisted;
                report.PersistenceVerified = PersistAndVerify(core, report, persisted, labelRanking);
                reports.Add(report);
                WriteJson(Path.Combine(directionOutputDirectory, "direction-" + name + ".json"), report);
            }

            WriteJson(Path.Combine(directionOutputDirectory, "manifest.json"), manifest);
            WriteJson(Path.Combine(directionOutputDirectory, "direction-report.json"), reports);
            return SummarizeDirection(reports);
        }

        private List<DirectionItem> ScoreDirectionItems(C9Manifest manifest)
        {
            var items = new List<DirectionItem>(manifest.Items.Count);
            ModelConfig narrow = model.Weights.Config with { MaxSeq = context };
            var decoder = new LrdDecoder(model.Weights.WithMaxSeq(context), KvMode.Int8, MatVecEngine.DefaultBlocks);
            var prefixCache = new PrefixCache(narrow, KvMode.Int8, 64, 512L * 1024 * 1024);
            int index = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            foreach (C9Item item in manifest.Items)
            {
                index++;
                string prompt = Render(PromptTemplates.Paper, item.Problem, null);
                int[] tokens = tokenizer.Encode(prompt);
                if (tokens.Length >= context)
                    throw new InvalidOperationException($"C12 item '{item.Id}' does not fit the context.");
                GenerationResult run = C9Generation.RunRuntime(decoder, prefixCache, tokenizer, tokens, maxNew,
                    stopOnBoxed: true, stopOnToolCall: false, stopTokens, DecodeSeed(manifest.Seed, item.Id), gate,
                    $"direction/{item.Id}");
                C9Score score = C9Scoring.Score(item.AnswerType, item.Answer, C9Scoring.Extract(run.Text, item.AnswerType));
                items.Add(new DirectionItem
                {
                    Id = item.Id,
                    Problem = item.Problem,
                    Answer = item.Answer,
                    AnswerType = item.AnswerType,
                    Reasoning = run.Text,
                    Outcome = score.Correct ? 1.0 : 0.0,
                });
                Console.WriteLine($"direction {index}/{manifest.Items.Count} {item.Id} finish={run.FinishReason} tokens={run.CompletionTokens} outcome={items[^1].Outcome:F0} elapsed={watch.Elapsed.TotalSeconds:F0}s");
            }
            return items;
        }

        private static void LoadDirectionStore(string storePath)
        {
            LRD_Core core = LRD_Core.Instance;
            core.ResetCore();
            core.InitializeCore();
            if (string.Equals(storePath, "in-memory", StringComparison.OrdinalIgnoreCase)) return;
            core.OpenDiskStore(storePath);
            long limit = 16L * 1024 * 1024 * 1024;
            string? overrideValue = Environment.GetEnvironmentVariable("OPEN_LRD_MATERIALIZE_MEMORY_LIMIT_MB");
            if (long.TryParse(overrideValue, out long parsed) && parsed > 0) limit = parsed * 1024 * 1024;
            var progress = new Progress<DiskStoreProgress>(p =>
                Console.WriteLine($"materialize {p.Percent}% {p.Stage}"));
            core.MaterializeDiskStore(new DiskStoreMaterializeOptions { MemoryLimitBytes = limit }, progress);
        }

        private static bool PersistAndVerify(LRD_Core core, DirectionReport report, string persistedPath, bool labelRanking)
        {
            if (Directory.Exists(persistedPath)) Directory.Delete(persistedPath, recursive: true);
            core.StreamTrustedDictionariesToDisk(persistedPath, replaceExisting: false);
            core.ResetCore();
            core.InitializeCore();
            core.OpenDiskStore(persistedPath);
            var reopenProgress = new Progress<DiskStoreProgress>(p =>
                Console.WriteLine($"reopen {p.Percent}% {p.Stage}"));
            core.MaterializeDiskStore(new DiskStoreMaterializeOptions { MemoryLimitBytes = 16L * 1024 * 1024 * 1024 }, reopenProgress);
            LinkLearningOptions options = DirectionHarness.CreateOptions(labelRanking);
            foreach (DirectionItemResult item in report.Results)
            {
                Guid problem = Guid.Parse(item.ProblemNodeId);
                Guid answer = Guid.Parse(item.AnswerNodeId);
                double confidence = core.GetAggregatedLinkConfidence(problem, answer, NodeRelationType.Custom);
                LinkPathSearchResult path = core.FindBestLinkPath(problem, answer, options);
                LinkCost? cost = Guid.TryParse(item.AssertionId, out Guid assertionId) ? core.GetLinkCost(assertionId) : null;
                if (confidence != item.UpdatedConfidence || path.Score != item.PathScoreAfter ||
                    (cost?.Base ?? 0.0) != item.BaseCost || (cost?.Penalty ?? 0.0) != item.Penalty)
                {
                    Console.WriteLine($"persistence mismatch {item.Id}: confidence {confidence} vs {item.UpdatedConfidence}, " +
                        $"score {path.Score} vs {item.PathScoreAfter}, cost {cost?.Base}/{cost?.Penalty} vs {item.BaseCost}/{item.Penalty}");
                    return false;
                }
            }
            return true;
        }

        private static string SummarizeDirection(IReadOnlyList<DirectionReport> reports)
        {
            var text = new StringBuilder();
            text.AppendLine("C12 direction report");
            foreach (DirectionReport report in reports)
            {
                string name = report.LabelRanking ? "L1" : "L0";
                text.AppendLine($"{name}: items {report.Items}, correct {report.CorrectDirection}/{report.CorrectItems} up, " +
                    $"incorrect {report.IncorrectDirection}/{report.IncorrectItems} down, applied {report.Applied}, " +
                    $"path changes {report.PathChanges}, persisted {report.PersistenceVerified}");
            }
            return text.ToString();
        }
    }
}
