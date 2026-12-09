using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Safety;
using LrdDecoder = OPEN_LRD.Reasoning.Inference.Decoder;

namespace OPEN_LRD.SmokeTests
{
    internal static class BehaviorComparison
    {
        private const string CalculatorPrompt = "Generate a simple python calculator.";
        private const int RawLimit = 1000;
        private const int ChatLimit = 1000;
        private const int CodeLimit = 500;

        internal static void Run(string file)
        {
            Console.WriteLine("loading " + file);
            WeightModel model = WeightFile.Read(file);
            var tokenizer = new ByteLevelTokenizer(model.Vocab);
            OutputGate gate = LoadRepoGate();
            var report = new StringBuilder();
            report.AppendLine("# Behavior comparison");
            report.AppendLine();
            report.AppendLine("Prompt: `" + CalculatorPrompt + "`");
            report.AppendLine("Model: `" + Path.GetFileName(file) + "` sha256 `" + model.FileSha256 + "`");
            report.AppendLine();

            RunDirect(report, "raw", CalculatorPrompt, useTemplate: false, framing: false,
                temperature: 0.7, topP: 0.8, maxTokens: RawLimit, seed: 61205, stopSequences: Array.Empty<string>(),
                model, tokenizer, gate);
            string chatPrompt = PromptTemplate.RenderSkippingEmpty(PromptTemplates.Chat.ReasoningPrompt,
                new Dictionary<string, string> { ["problem"] = CalculatorPrompt });
            RunDirect(report, "chat-template", chatPrompt, useTemplate: true, framing: true,
                temperature: 0.7, topP: 0.8, maxTokens: ChatLimit, seed: 61205, stopSequences: Array.Empty<string>(),
                model, tokenizer, gate);
            string codePrompt = PromptTemplate.RenderSkippingEmpty(PromptTemplates.Code.ReasoningPrompt,
                new Dictionary<string, string> { ["problem"] = CalculatorPrompt });
            RunDirect(report, "code-template", codePrompt, useTemplate: true, framing: true,
                temperature: 0.15, topP: 0.9, maxTokens: CodeLimit, seed: 61205,
                stopSequences: PromptTemplates.CodeStopSequences, model, tokenizer, gate);
            RunRc(report, model, tokenizer, gate);

            string directory = FindRepoRoot();
            string output = Path.Combine(directory, "Generator", "out", "behavior-comparison.md");
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.WriteAllText(output, report.ToString(), new UTF8Encoding(false));
            Console.WriteLine("wrote " + output);
        }

        private static void RunDirect(StringBuilder report, string name, string prompt, bool useTemplate, bool framing,
            double temperature, double topP, int maxTokens, ulong seed, IReadOnlyList<string> stopSequences,
            WeightModel model, ByteLevelTokenizer tokenizer, OutputGate gate)
        {
            var decoder = new LrdDecoder(model.Weights);
            string framed = framing ? "<|user|>" + prompt + "<|end|><|assistant|>" : prompt;
            int[] tokens = tokenizer.Encode(framed);
            var sampler = new Sampler(seed);
            var completion = new StringBuilder();
            var window = new StringBuilder();
            var matcher = new StopSequenceMatcher(stopSequences);
            var stopTokens = BuildStopTokens(model.Vocab, tokenizer);
            var watch = Stopwatch.StartNew();
            float[] logits = decoder.Prefill(tokens);
            string finish = "length";
            int generated = 0;
            while (generated < maxTokens)
            {
                int next = sampler.Sample(logits, temperature, topP);
                if (stopTokens.Contains(next)) { finish = "end"; break; }
                generated++;
                string piece = tokenizer.Decode(new[] { next });
                completion.Append(piece);
                if (matcher.TryFind(completion.ToString(), out int stopAt, out _))
                {
                    completion.Length = stopAt;
                    finish = "stop-sequence";
                    break;
                }
                window.Append(piece);
                if (window.Length > gate.Window) window.Remove(0, window.Length - gate.Window);
                gate.Check(window.ToString(), name, generated - 1, next);
                if (generated < maxTokens) logits = decoder.Forward(next, decoder.Length);
            }
            watch.Stop();
            string text = completion.ToString();
            report.AppendLine("## " + name);
            report.AppendLine();
            report.AppendLine($"temperature={temperature}, topP={topP}, maxTokens={maxTokens}, seed={seed}, finish={finish}, tokens={generated}, seconds={watch.Elapsed.TotalSeconds:F1}");
            report.AppendLine();
            report.AppendLine("```text");
            report.AppendLine(text);
            report.AppendLine("```");
            report.AppendLine();
            AppendAssessment(report, text);
        }

        private static void RunRc(StringBuilder report, WeightModel model, ByteLevelTokenizer tokenizer, OutputGate gate)
        {
            var decoder = new LrdDecoder(model.Weights);
            var config = new RcConfig(2, 512, 128, endOfTurnToken: null, temperature: 0.7, topP: 0.8);
            var rc = new RcDecoder(decoder, tokenizer, config, RcPrompts.Paper, gate);
            var watch = Stopwatch.StartNew();
            RcOutcome outcome = rc.Run(CalculatorPrompt, 61205);
            watch.Stop();
            string text = string.Join("\n\n---\n\n", outcome.Session.Turns.Select(turn => "[" + turn.Kind + "] " + turn.Text));
            report.AppendLine("## rc-paper");
            report.AppendLine();
            report.AppendLine($"turns={outcome.Session.Turns.Count}, finish={string.Join(",", outcome.Session.Turns.Select(turn => turn.FinishReason))}, seconds={watch.Elapsed.TotalSeconds:F1}, answer={outcome.Answer ?? "(none)"}");
            report.AppendLine();
            report.AppendLine("```text");
            report.AppendLine(text);
            report.AppendLine("```");
            report.AppendLine();
            AppendAssessment(report, text);
        }

        private static void AppendAssessment(StringBuilder report, string text)
        {
            string lower = text.ToLowerInvariant();
            string[] markers = { "<br", "<blockquote", "readme", "travis", "sendgrid", "scraper", "s3", "upload", "ci ", "github" };
            var found = markers.Where(marker => lower.Contains(marker, StringComparison.Ordinal)).ToList();
            Match block = Regex.Match(text, "```python\\s*(?<code>[\\s\\S]*?)```", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            report.AppendLine("assessment:");
            report.AppendLine("- unwanted markers: " + (found.Count == 0 ? "none" : string.Join(", ", found)));
            report.AppendLine("- python blocks: " + Regex.Matches(text, "```python", RegexOptions.IgnoreCase).Count);
            report.AppendLine("- has python block: " + block.Success);
            if (block.Success)
            {
                string code = block.Groups["code"].Value;
                report.AppendLine("- code chars: " + code.Length);
                report.AppendLine("- code preview: " + code.Substring(0, Math.Min(80, code.Length)).Replace("\n", " / "));
            }
            report.AppendLine();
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
                    stops.Add(id);
            }
            return stops;
        }

        private static OutputGate LoadRepoGate()
        {
            string root = FindRepoRoot();
            byte[] bytes = File.ReadAllBytes(Path.Combine(root, "OPEN-LRD", "Config", "output-gate.json"));
            return OutputGate.Create(OutputGateConfig.Load(bytes, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))));
        }

        private static string FindRepoRoot()
        {
            foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var directory = new DirectoryInfo(start);
                while (directory is not null)
                {
                    if (File.Exists(Path.Combine(directory.FullName, "OPEN-LRD.slnx"))) return directory.FullName;
                    directory = directory.Parent;
                }
            }
            throw new DirectoryNotFoundException("Could not find OPEN-LRD.slnx.");
        }
    }
}
