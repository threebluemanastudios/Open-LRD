using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Inference;
using LrdDecoder = OPEN_LRD.Reasoning.Inference.Decoder;
using OPEN_LRD.Reasoning.Safety;
using OPEN_LRD.Reasoning.Tools;
using OPEN_LRD.Skills;
using OPEN_LRD.Tools;

namespace QualityGate
{
    internal sealed class GateItemResult
    {
        public string Id { get; set; } = "";
        public string Category { get; set; } = "";
        public string AnswerType { get; set; } = "";
        public string Expected { get; set; } = "";
        public string RuntimeExtracted { get; set; } = "";
        public bool RuntimeCorrect { get; set; }
        public string RuntimeText { get; set; } = "";
        public string RuntimeFinish { get; set; } = "";
        public int RuntimePromptTokens { get; set; }
        public int RuntimeCompletionTokens { get; set; }
        public string? ReferenceExtracted { get; set; }
        public bool ReferenceCorrect { get; set; }
        public string ReferenceText { get; set; } = "";
        public string ReferenceFinish { get; set; } = "";
        public int ReferencePromptTokens { get; set; }
        public int ReferenceCompletionTokens { get; set; }
        public bool ReferencePrefixHit { get; set; }
    }

    internal sealed class CategoryTurn
    {
        public int Round { get; set; }
        public string Prompt { get; set; } = "";
        public string Output { get; set; } = "";
        public string Finish { get; set; } = "";
        public List<ToolCallRecord> Calls { get; set; } = new List<ToolCallRecord>();
        public bool ToolParseFailed { get; set; }
    }

    internal sealed class ToolCallRecord
    {
        public string Name { get; set; } = "";
        public bool Allowed { get; set; }
        public bool Ok { get; set; }
        public string Payload { get; set; } = "";
    }

    internal sealed class CategoryItemResult
    {
        public string Id { get; set; } = "";
        public string Category { get; set; } = "";
        public string AnswerType { get; set; } = "";
        public string TemplateId { get; set; } = "";
        public string TemplateSha256 { get; set; } = "";
        public string Expected { get; set; } = "";
        public string BaselineExtracted { get; set; } = "";
        public bool BaselineCorrect { get; set; }
        public string CategoryExtracted { get; set; } = "";
        public bool CategoryCorrect { get; set; }
        public bool FormatCompliant { get; set; }
        public List<CategoryTurn> Turns { get; set; } = new List<CategoryTurn>();
    }

    internal sealed class AccuracyBucket
    {
        public int Count { get; set; }
        public int Correct { get; set; }
        public double Accuracy { get; set; }
        public double Low { get; set; }
        public double High { get; set; }
    }

    internal sealed class ModelReport
    {
        public string Model { get; set; } = "";
        public AccuracyBucket Overall { get; set; } = new AccuracyBucket();
        public Dictionary<string, AccuracyBucket> PerAnswerType { get; set; } = new Dictionary<string, AccuracyBucket>(StringComparer.Ordinal);
    }

    internal sealed class GateReport
    {
        public string Mode { get; set; } = "gate";
        public string ModelFileSha256 { get; set; } = "";
        public ulong Seed { get; set; }
        public int Requested { get; set; }
        public int Selected { get; set; }
        public string ItemsSha256 { get; set; } = "";
        public string TemplateId { get; set; } = "";
        public string TemplateVersion { get; set; } = "";
        public string TemplateSha256 { get; set; } = "";
        public string RegistryVersion { get; set; } = "";
        public int MaxNewTokens { get; set; }
        public int ContextTokens { get; set; }
        public int PrefixItems { get; set; }
        public double RuntimeSeconds { get; set; }
        public double ReferenceSeconds { get; set; }
        public ModelReport Runtime { get; set; } = new ModelReport();
        public ModelReport Reference { get; set; } = new ModelReport();
        public int BothCorrect { get; set; }
        public int RuntimeOnly { get; set; }
        public int ReferenceOnly { get; set; }
        public int BothWrong { get; set; }
        public double McNemarP { get; set; }
        public double OverallDelta { get; set; }
        public bool OverallGatePass { get; set; }
        public bool PerTypeGatePass { get; set; }
        public int Skipped { get; set; }
        public bool GateEligible { get; set; }
        public bool GatePass { get; set; }
        public List<string> Notes { get; set; } = new List<string>();
    }

    internal sealed class CategoryReport
    {
        public string Mode { get; set; } = "category";
        public string ModelFileSha256 { get; set; } = "";
        public ulong Seed { get; set; }
        public int Selected { get; set; }
        public string ItemsSha256 { get; set; } = "";
        public int MaxNewTokens { get; set; }
        public int ContextTokens { get; set; }
        public List<CategorySummary> Categories { get; set; } = new List<CategorySummary>();
        public List<string> Notes { get; set; } = new List<string>();
    }

    internal sealed class CategorySummary
    {
        public string Category { get; set; } = "";
        public string Status { get; set; } = "";
        public string TemplateId { get; set; } = "";
        public string TemplateSha256 { get; set; } = "";
        public int Items { get; set; }
        public int BaselineCorrect { get; set; }
        public int CategoryCorrect { get; set; }
        public int PairedDisagreements { get; set; }
        public int ToolCalls { get; set; }
        public int ToolParseFailures { get; set; }
        public int MaxNewTokens { get; set; }
        public int ToolErrors { get; set; }
        public int ToolDisallowed { get; set; }
        public int InvalidArguments { get; set; }
        public int FormatCompliant { get; set; }
    }

    internal sealed partial class QualityGateRunner
    {
        public const string ExpectedToolAllowlistSha256 = "2bb37c72ed3ee6b8443939ed37aa7765bc86f2785e5b84734e9dc000431ab693";
        public const string ExpectedOutputGateSha256 = "df17540567ad8bd5f9a3e7997bce1d3e3533843dcf1b6eff4b7368152932f325";

        private WeightModel model = null!;
        private readonly ByteLevelTokenizer tokenizer;
        private readonly PromptTemplateEntry paper = PromptTemplates.Paper;
        private readonly OutputGate gate;
        private readonly ToolAllowlist allowlist;
        private readonly int context;
        private readonly int maxNew;
        private readonly string outputDirectory;
        private readonly HashSet<int> stopTokens;

        public QualityGateRunner(WeightModel model, ByteLevelTokenizer tokenizer, OutputGate gate, ToolAllowlist allowlist,
            int context, int maxNew, string outputDirectory)
        {
            this.model = model;
            this.tokenizer = tokenizer;
            this.gate = gate;
            this.allowlist = allowlist;
            this.context = context;
            this.maxNew = maxNew;
            this.outputDirectory = outputDirectory;
            Directory.CreateDirectory(outputDirectory);
            stopTokens = BuildStopTokens(model.Vocab, tokenizer);
        }

        public string RunGate(C9Manifest manifest)
        {
            var report = new GateReport
            {
                ModelFileSha256 = model.FileSha256,
                Seed = manifest.Seed,
                Requested = manifest.Requested,
                Selected = manifest.Selected,
                ItemsSha256 = manifest.ItemsSha256,
                TemplateId = paper.Id,
                TemplateVersion = paper.Version,
                TemplateSha256 = paper.Sha256,
                RegistryVersion = PromptTemplates.RegistryVersion,
                MaxNewTokens = maxNew,
                ContextTokens = context,
            };
            manifest.TemplateId = paper.Id;
            manifest.TemplateSha256 = paper.Sha256;
            manifest.ToolAllowlistSha256 = ExpectedToolAllowlistSha256;
            manifest.OutputGateSha256 = ExpectedOutputGateSha256;
            var results = new List<GateItemResult>(manifest.Items.Count);
            ModelConfig narrow = model.Weights.Config with { MaxSeq = context };

            var runtimeWatch = Stopwatch.StartNew();
            {
                var decoder = new LrdDecoder(model.Weights.WithMaxSeq(context), KvMode.Int8, MatVecEngine.DefaultBlocks);
                var prefixCache = new PrefixCache(narrow, KvMode.Int8, 64, 512L * 1024 * 1024);
                int runtimeIndex = 0;
                foreach (C9Item item in manifest.Items)
                {
                runtimeIndex++;
                string prompt = Render(paper, item.Problem, null);
                int[] tokens = tokenizer.Encode(prompt);
                if (tokens.Length >= context)
                {
                    results.Add(Skip(item, "prompt does not fit the context"));
                    continue;
                }
                GenerationResult runtime = C9Generation.RunRuntime(decoder, prefixCache, tokenizer, tokens, maxNew,
                    stopOnBoxed: true, stopOnToolCall: false, stopTokens, DecodeSeed(manifest.Seed, item.Id), gate, $"gate/runtime/{item.Id}");
                C9Score score = C9Scoring.Score(item.AnswerType, item.Answer, C9Scoring.Extract(runtime.Text, item.AnswerType));
                results.Add(new GateItemResult
                {
                    Id = item.Id,
                    Category = item.Category,
                    AnswerType = item.AnswerType,
                    Expected = item.Answer,
                    RuntimeExtracted = score.Extracted,
                    RuntimeCorrect = score.Correct,
                    RuntimeText = runtime.Text,
                    RuntimeFinish = runtime.FinishReason,
                    RuntimePromptTokens = runtime.PromptTokens,
                    RuntimeCompletionTokens = runtime.CompletionTokens,
                });
                Console.WriteLine($"runtime {runtimeIndex}/{manifest.Items.Count} {item.Id} finish={runtime.FinishReason} tokens={runtime.CompletionTokens} elapsed={runtimeWatch.Elapsed.TotalSeconds:F0}s");
                }
            }
            runtimeWatch.Stop();
            report.RuntimeSeconds = runtimeWatch.Elapsed.TotalSeconds;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var referenceWatch = Stopwatch.StartNew();
            var reference = new IncrementalReference(model.Weights, context);
            (_, int[] prefixTokens) = PrefixPlan(paper, null);
            ReferencePrefix? snapshot = prefixTokens.Length > 0 ? reference.CapturePrefix(prefixTokens) : null;
            int referenceIndex = 0;
            foreach ((C9Item item, GateItemResult result) in manifest.Items.Zip(results))
            {
                referenceIndex++;
                if (result.RuntimeFinish == "context") continue;
                string prompt = Render(paper, item.Problem, null);
                int[] tokens = tokenizer.Encode(prompt);
                bool hit = snapshot is not null && tokens.Length >= prefixTokens.Length && StartsWith(tokens, prefixTokens);
                GenerationResult referenceRun = C9Generation.RunReference(reference, hit ? snapshot : null,
                    hit ? prefixTokens.Length : 0, tokenizer, tokens, maxNew,
                    stopOnBoxed: true, stopOnToolCall: false, stopTokens, DecodeSeed(manifest.Seed, item.Id), gate, $"gate/reference/{item.Id}");
                C9Score score = C9Scoring.Score(item.AnswerType, item.Answer, C9Scoring.Extract(referenceRun.Text, item.AnswerType));
                result.ReferenceExtracted = score.Extracted;
                result.ReferenceCorrect = score.Correct;
                result.ReferenceText = referenceRun.Text;
                result.ReferenceFinish = referenceRun.FinishReason;
                result.ReferencePromptTokens = referenceRun.PromptTokens;
                result.ReferenceCompletionTokens = referenceRun.CompletionTokens;
                result.ReferencePrefixHit = hit;
                if (hit) report.PrefixItems++;
                Console.WriteLine($"reference {referenceIndex}/{manifest.Items.Count} {item.Id} finish={referenceRun.FinishReason} tokens={referenceRun.CompletionTokens} elapsed={referenceWatch.Elapsed.TotalSeconds:F0}s");
            }
            referenceWatch.Stop();
            report.ReferenceSeconds = referenceWatch.Elapsed.TotalSeconds;

            BuildGateReport(report, results);
            WriteJson(Path.Combine(outputDirectory, "manifest.json"), manifest);
            WriteJson(Path.Combine(outputDirectory, "gate-report.json"), report);
            WriteJsonl(Path.Combine(outputDirectory, "gate-transcripts.jsonl"), results);
            return Summarize(report);
        }

        public string RunCategory(C9Manifest manifest)
        {
            var report = new CategoryReport
            {
                ModelFileSha256 = model.FileSha256,
                Seed = manifest.Seed,
                Selected = manifest.Selected,
                ItemsSha256 = manifest.ItemsSha256,
                MaxNewTokens = maxNew,
                ContextTokens = context,
            };
            manifest.TemplateId = "per-category";
            manifest.TemplateSha256 = "";
            manifest.ToolAllowlistSha256 = ExpectedToolAllowlistSha256;
            manifest.OutputGateSha256 = ExpectedOutputGateSha256;
            var summaries = new Dictionary<string, CategorySummary>(StringComparer.Ordinal);
            var results = new List<CategoryItemResult>();
            var decoder = new LrdDecoder(model.Weights.WithMaxSeq(context), KvMode.Int8, MatVecEngine.DefaultBlocks);
            PromptTemplateEntry math = PromptTemplates.Math;
            PromptTemplateEntry word = PromptTemplates.Word;
            PromptTemplateEntry physics = PromptTemplates.Physics;

            foreach (IGrouping<string, C9Item> group in manifest.Items.GroupBy(item => item.Category, StringComparer.Ordinal))
            {
                string category = group.Key;
                List<C9Item> categoryItems = group.ToList();
                if (category == "physics")
                {
                    // B26: only sim-bound items (with a per-item {sim_config}) run in the physics cell.
                    // Legacy physics_* corpus items (Ohm's law etc.) have no sim config and stay deferred.
                    categoryItems = categoryItems.Where(item => !string.IsNullOrEmpty(item.SimConfig)).ToList();
                    if (categoryItems.Count == 0)
                    {
                        report.Categories.Add(new CategorySummary { Category = category, Status = "deferred (B26: no sim-bound items)" });
                        continue;
                    }
                    int legacy = group.Count() - categoryItems.Count;
                    if (legacy > 0)
                    {
                        report.Notes.Add($"{legacy} legacy physics item(s) without a sim_config were deferred (B26).");
                    }
                }
                if (category == "chat")
                {
                    report.Categories.Add(new CategorySummary { Category = category, Status = "no chat items in the C9-A manifest" });
                    continue;
                }
                if (category != "word" && category != "math")
                {
                    report.Categories.Add(new CategorySummary { Category = category, Status = "unsupported category" });
                    continue;
                }

                PromptTemplateEntry template = category == "math" ? math : category == "physics" ? physics : word;
                int categoryLimit = category is "math" or "physics" ? Math.Max(maxNew, 768) : maxNew;
                var summary = new CategorySummary
                {
                    Category = category,
                    Status = "reported (non-gating)",
                    TemplateId = template.Id,
                    TemplateSha256 = template.Sha256,
                    MaxNewTokens = categoryLimit,
                };
                int categoryIndex = 0;
                var categoryWatch = Stopwatch.StartNew();
                foreach (C9Item item in categoryItems)
                {
                    categoryIndex++;
                    CategoryItemResult baseline = RunCategoryItem(item, paper, decoder, manifest.Seed, categoryLimit, allowTools: false);
                    CategoryItemResult categoryRun = template.Id == paper.Id || (category == "word")
                        ? baseline
                        : RunCategoryItem(item, template, decoder, manifest.Seed, categoryLimit, allowTools: template.ToolSubset.Count > 0);
                    categoryRun.TemplateId = template.Id;
                    categoryRun.TemplateSha256 = template.Sha256;
                    categoryRun.BaselineExtracted = baseline.BaselineExtracted;
                    categoryRun.BaselineCorrect = baseline.BaselineCorrect;
                    results.Add(categoryRun);
                    summary.Items++;
                    if (baseline.BaselineCorrect) summary.BaselineCorrect++;
                    if (categoryRun.CategoryCorrect) summary.CategoryCorrect++;
                    if (baseline.BaselineCorrect != categoryRun.CategoryCorrect) summary.PairedDisagreements++;
                    if (categoryRun.FormatCompliant) summary.FormatCompliant++;
                    foreach (CategoryTurn turn in categoryRun.Turns)
                    {
                        if (turn.ToolParseFailed) summary.ToolParseFailures++;
                        summary.ToolCalls += turn.Calls.Count;
                        foreach (ToolCallRecord call in turn.Calls)
                        {
                            if (!call.Allowed)
                            {
                                summary.ToolDisallowed++;
                                continue;
                            }
                            if (!call.Ok)
                            {
                                summary.ToolErrors++;
                                if (call.Payload.Contains("argument", StringComparison.OrdinalIgnoreCase)) summary.InvalidArguments++;
                            }
                        }
                    }
                    int tokens = categoryRun.Turns.Sum(turn => C9CountTokens(tokenizer, turn.Output));
                    Console.WriteLine($"category {category} {categoryIndex}/{categoryItems.Count} {item.Id} rounds={categoryRun.Turns.Count} tokens={tokens} elapsed={categoryWatch.Elapsed.TotalSeconds:F0}s");
                }
                summaries[category] = summary;
                report.Categories.Add(summary);
            }

            report.Categories.Sort((left, right) => string.CompareOrdinal(left.Category, right.Category));
            WriteJson(Path.Combine(outputDirectory, "manifest.json"), manifest);
            WriteJson(Path.Combine(outputDirectory, "category-report.json"), report);
            WriteJsonl(Path.Combine(outputDirectory, "category-transcripts.jsonl"), results);
            return Summarize(report);
        }

        private CategoryItemResult RunCategoryItem(C9Item item, PromptTemplateEntry template, LrdDecoder decoder, ulong seed, int tokenLimit, bool allowTools)
        {
            var result = new CategoryItemResult
            {
                Id = item.Id,
                Category = item.Category,
                AnswerType = item.AnswerType,
                Expected = item.Answer,
                TemplateId = template.Id,
                TemplateSha256 = template.Sha256,
            };
            string contextText = Render(template, item.Problem, item.SimConfig);
            var allText = new StringBuilder();
            var runner = allowTools ? new ToolRunner(allowlist) : null;
            string? boxed = null;
            bool format = true;
            for (int round = 0; round < 3; round++)
            {
                int[] tokens = tokenizer.Encode(contextText);
                if (tokens.Length >= context) { format = false; break; }
                GenerationResult generation = C9Generation.RunRuntime(decoder, null, tokenizer, tokens, tokenLimit,
                    stopOnBoxed: true, stopOnToolCall: allowTools, stopTokens, DecodeSeed(seed, item.Id + ":" + round),
                    gate, $"category/{item.Category}/{item.Id}/{round}");
                allText.AppendLine(generation.Text);
                var turn = new CategoryTurn { Round = round, Prompt = contextText, Output = generation.Text, Finish = generation.FinishReason };
                result.Turns.Add(turn);
                boxed = C9Scoring.ExtractLastBoxed(generation.Text);
                if (boxed is not null || !allowTools) break;

                IReadOnlyList<ToolCall> calls;
                try
                {
                    calls = ToolCallProtocol.Find(generation.Text);
                }
                catch (FormatException)
                {
                    turn.ToolParseFailed = true;
                    format = false;
                    break;
                }
                if (calls.Count == 0)
                {
                    if (generation.Text.Contains("<tool_call>", StringComparison.Ordinal)) turn.ToolParseFailed = true;
                    break;
                }

                var results = new StringBuilder();
                int id = 0;
                foreach (ToolCall call in calls)
                {
                    id++;
                    bool allowed = TemplateAllows(template, call.Name);
                    var record = new ToolCallRecord { Name = call.Name, Allowed = allowed };
                    if (!allowed)
                    {
                        record.Ok = false;
                        record.Payload = "function is not in this template's tool subset";
                        results.Append(ToolCallProtocol.FormatResult(id, false, record.Payload, ToolRunner.MaximumResultChars));
                    }
                    else
                    {
                        ToolOutcome outcome = runner!.Run(call);
                        record.Ok = outcome.Ok;
                        record.Payload = outcome.Payload;
                        results.Append(ToolRunner.Format(id, outcome));
                    }
                    turn.Calls.Add(record);
                }
                contextText = contextText + "\n" + generation.Text + "\n" + results;
            }

            string extracted = C9Scoring.Extract(boxed ?? allText.ToString(), item.AnswerType) ?? "";
            C9Score score = C9Scoring.Score(item.AnswerType, item.Answer, extracted);
            result.CategoryExtracted = score.Extracted;
            result.CategoryCorrect = score.Correct;
            result.BaselineExtracted = score.Extracted;
            result.BaselineCorrect = score.Correct;
            result.FormatCompliant = format && (template.AnswerProtocol == PromptAnswerProtocol.Free || boxed is not null);
            return result;
        }

        private void BuildGateReport(GateReport report, List<GateItemResult> results)
        {
            report.Runtime.Model = "runtime-int8";
            report.Reference.Model = "reference-dequantized-fp32";
            var scored = results.Where(r => r.RuntimeFinish != "context").ToList();
            report.Skipped = results.Count - scored.Count;
            if (report.Skipped > 0) report.Notes.Add($"{report.Skipped} item(s) were skipped for context length.");
            Fill(report.Runtime, scored.Select(r => (r.AnswerType, r.RuntimeCorrect)));
            Fill(report.Reference, scored.Select(r => (r.AnswerType, r.ReferenceCorrect)));

            foreach (GateItemResult result in scored)
            {
                if (result.RuntimeCorrect && result.ReferenceCorrect) report.BothCorrect++;
                else if (result.RuntimeCorrect) report.RuntimeOnly++;
                else if (result.ReferenceCorrect) report.ReferenceOnly++;
                else report.BothWrong++;
            }
            report.McNemarP = C9Scoring.McNemarExact(report.RuntimeOnly, report.ReferenceOnly);
            report.OverallDelta = Math.Abs(report.Runtime.Overall.Accuracy - report.Reference.Overall.Accuracy);
            report.OverallGatePass = report.OverallDelta <= 0.02;
            bool perType = true;
            foreach ((string type, AccuracyBucket bucket) in report.Reference.PerAnswerType)
            {
                if (bucket.Count < 30) continue;
                AccuracyBucket runtimeBucket = report.Runtime.PerAnswerType.GetValueOrDefault(type) ?? new AccuracyBucket();
                if (Math.Abs(runtimeBucket.Accuracy - bucket.Accuracy) > 0.02) perType = false;
            }
            report.PerTypeGatePass = perType;
            report.GateEligible = report.Selected >= 200 && report.Selected == report.Requested && report.Skipped == 0;
            report.GatePass = report.GateEligible && report.OverallGatePass && report.PerTypeGatePass;
            if (!report.GateEligible)
                report.Notes.Add("Not a gate result: C9-A requires the full 200-item selection with no context skips; this run is a pilot.");
            report.Notes.Add("C9-A measures quantization loss only: both models use the runtime's int8 weights; the reference dequantizes them.");
            report.Notes.Add("Answer types with fewer than 30 items are descriptive only.");
            if (report.PrefixItems == 0) report.Notes.Add("No reference prefix reuse: the tokenizer did not produce a stable shared prefix.");
        }

        private static void Fill(ModelReport report, IEnumerable<(string Type, bool Correct)> results)
        {
            var list = results.ToList();
            report.Overall = Bucket(list.Select(r => r.Correct));
            foreach (IGrouping<string, (string Type, bool Correct)> group in list.GroupBy(r => r.Type, StringComparer.Ordinal))
            {
                report.PerAnswerType[group.Key] = Bucket(group.Select(r => r.Correct));
            }
        }

        private static AccuracyBucket Bucket(IEnumerable<bool> values)
        {
            var list = values.ToList();
            int correct = list.Count(v => v);
            var bucket = new AccuracyBucket { Count = list.Count, Correct = correct };
            bucket.Accuracy = list.Count == 0 ? 0 : (double)correct / list.Count;
            (bucket.Low, bucket.High) = C9Scoring.Wilson(correct, list.Count);
            return bucket;
        }

        private static GateItemResult Skip(C9Item item, string reason) => new GateItemResult
        {
            Id = item.Id,
            Category = item.Category,
            AnswerType = item.AnswerType,
            Expected = item.Answer,
            RuntimeFinish = "context",
            ReferenceFinish = "context",
            RuntimeText = reason,
        };

        private static int C9CountTokens(ByteLevelTokenizer tokenizer, string text) => tokenizer.Encode(text).Length;

        private string Render(PromptTemplateEntry template, string problem, string? simConfig)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string name in PromptTemplate.Placeholders(template.ReasoningPrompt))
            {
                values[name] = name switch
                {
                    "problem" => problem,
                    "curr_summary" => "",
                    "sim_config" => simConfig ?? "",
                    _ => throw new InvalidOperationException($"Unexpected template placeholder '{{{name}}}'."),
                };
            }
            string rendered = PromptTemplate.RenderSkippingEmpty(template.ReasoningPrompt, values);
            return ApplyChatFraming(rendered);
        }

        private string ApplyChatFraming(string prompt)
        {
            IReadOnlyDictionary<string, int> specials = tokenizer.Specials;
            if (specials.ContainsKey("<|system|>") && specials.ContainsKey("<|user|>") &&
                specials.ContainsKey("<|assistant|>") && specials.ContainsKey("<|end|>"))
                return "<|user|>" + prompt + "<|end|><|assistant|>";
            if (specials.ContainsKey("<|im_start|>") && specials.ContainsKey("<|im_end|>"))
                return "<|im_start|>user\n" + prompt + "<|im_end|>\n<|im_start|>assistant\n";
            return prompt;
        }

        private (string PrefixText, int[] PrefixTokens) PrefixPlan(PromptTemplateEntry template, string? simConfig)
        {
            const string sentinel = "\u0001C9PROBLEM\u0001";
            string rendered = Render(template, sentinel, simConfig);
            int index = rendered.IndexOf(sentinel, StringComparison.Ordinal);
            if (index <= 0) return ("", Array.Empty<int>());
            string prefix = rendered.Substring(0, index);
            return (prefix, tokenizer.Encode(prefix));
        }

        private static bool StartsWith(int[] tokens, int[] prefix)
        {
            if (tokens.Length < prefix.Length) return false;
            for (int i = 0; i < prefix.Length; i++) if (tokens[i] != prefix[i]) return false;
            return true;
        }

        private static bool TemplateAllows(PromptTemplateEntry template, string function)
        {
            foreach (string pattern in template.ToolSubset)
            {
                if (pattern.EndsWith(".*", StringComparison.Ordinal))
                {
                    if (function.StartsWith(pattern.AsSpan(0, pattern.Length - 1), StringComparison.Ordinal)) return true;
                }
                else if (string.Equals(pattern, function, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static HashSet<int> BuildStopTokens(VocabData vocab, ByteLevelTokenizer tokenizer)
        {
            var stops = new HashSet<int>();
            if (vocab.Eos >= 0) stops.Add(vocab.Eos);
            foreach ((string text, int id) in tokenizer.Specials)
            {
                if (text.Contains("end", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("eot", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("im_end", StringComparison.OrdinalIgnoreCase))
                {
                    stops.Add(id);
                }
            }
            return stops;
        }

        private static ulong DecodeSeed(ulong seed, string id)
        {
            ulong hash = 1469598103934665603UL;
            foreach (char c in id)
            {
                hash ^= c;
                hash *= 1099511628211UL;
            }
            return seed ^ hash;
        }

        private static void WriteJson(string path, object value) =>
            File.WriteAllText(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));

        private static void WriteJsonl<T>(string path, IEnumerable<T> values)
        {
            using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
            foreach (T value in values) writer.WriteLine(JsonSerializer.Serialize(value));
        }

        private static string Summarize(GateReport report)
        {
            var text = new StringBuilder();
            text.AppendLine($"items {report.Selected}, seed {report.Seed}, list {report.ItemsSha256[..12]}");
            text.AppendLine($"runtime {report.Runtime.Overall.Correct}/{report.Runtime.Overall.Count} ({report.Runtime.Overall.Accuracy:P1}), " +
                $"reference {report.Reference.Overall.Correct}/{report.Reference.Overall.Count} ({report.Reference.Overall.Accuracy:P1})");
            text.AppendLine($"disagreements: runtime-only {report.RuntimeOnly}, reference-only {report.ReferenceOnly}, McNemar p={report.McNemarP:G4}");
            string verdict = report.GatePass ? "PASS" : report.GateEligible ? "FAIL" : "PILOT (not a gate result)";
            text.AppendLine($"gate: {verdict} (overall delta {report.OverallDelta:P2})");
            if (report.Skipped > 0) text.AppendLine($"skipped for context: {report.Skipped}");
            text.AppendLine($"runtime {report.RuntimeSeconds:F1}s, reference {report.ReferenceSeconds:F1}s, prefix reuse {report.PrefixItems}/{report.Selected}");
            return text.ToString();
        }

        private static string Summarize(CategoryReport report)
        {
            var text = new StringBuilder();
            text.AppendLine($"category report (non-gating), items {report.Selected}, seed {report.Seed}");
            foreach (CategorySummary summary in report.Categories)
            {
                text.AppendLine($"{summary.Category}: {summary.Status}; items {summary.Items}, " +
                    $"baseline {summary.BaselineCorrect}, category {summary.CategoryCorrect}, " +
                    $"calls {summary.ToolCalls}, errors {summary.ToolErrors}");
            }
            return text.ToString();
        }
    }
}
