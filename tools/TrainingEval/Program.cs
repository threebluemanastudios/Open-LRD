using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Inference;
using LrdDecoder = OPEN_LRD.Reasoning.Inference.Decoder;
using QualityGate;

namespace TrainingEval
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string root = FindRepositoryRoot();
            string modelPath = Argument(args, "--model") ?? Path.Combine(root, "Phi-4-mini-reasoning-GGUF", "Phi-4-mini-reasoning-g32.a12");
            string generated = Argument(args, "--generated") ?? Path.Combine(root, "Generator", "out", "generated-seed1.jsonl");
            string published = Argument(args, "--published") ?? Path.Combine(root, "Generator", "out", "published.jsonl");
            string output = Argument(args, "--out") ?? Path.Combine(root, "tools", "TrainingEval", "out", "eval.json");
            string? adapterPath = Argument(args, "--adapter");
            int limit = IntArgument(args, "--limit", 200);
            int maxNew = IntArgument(args, "--max-new", 512);
            int context = IntArgument(args, "--context", 8192);
            int lossLimit = IntArgument(args, "--loss-limit", 0);
            ulong seed = ULongArgument(args, "--seed", C9Items.DefaultSeed);
            if (!File.Exists(modelPath)) return Fail("missing model: " + modelPath);
            if (limit < 1 || maxNew < 1 || context < 256 || lossLimit < 0) return Fail("invalid limit/max-new/context/loss-limit.");

            List<C9Item> all = C9Items.Load(generated, published);
            C9Manifest manifest = C9Items.Select(all, seed, limit);
            if (manifest.Selected == 0) return Fail("no held-out items selected.");
            Console.WriteLine("loading " + modelPath);
            WeightModel model = WeightFile.Read(modelPath);
            var tokenizer = new ByteLevelTokenizer(model.Vocab);
            LoraAdapter? adapter = adapterPath is null ? null : LoraAdapter.Read(adapterPath, model.FileSha256, model.Weights.Config);
            var baseRun = Evaluate(model, tokenizer, manifest.Items, adapter: null, maxNew, context, lossLimit);
            var adaptedRun = adapter is null ? null : Evaluate(model, tokenizer, manifest.Items, adapter, maxNew, context, lossLimit);
            var report = new
            {
                model = modelPath,
                modelSha256 = model.FileSha256,
                adapter = adapterPath,
                seed,
                items = manifest.Selected,
                itemsSha256 = manifest.ItemsSha256,
                maxNew,
                context,
                lossItems = lossLimit,
                baseRun,
                adaptedRun,
                accuracyDelta = adaptedRun is null ? (double?)null : adaptedRun.Accuracy - baseRun.Accuracy,
            };
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }

        private static RunResult Evaluate(WeightModel model, ByteLevelTokenizer tokenizer, IReadOnlyList<C9Item> items,
            LoraAdapter? adapter, int maxNew, int context, int lossLimit)
        {
            var decoder = new LrdDecoder(model.Weights.WithMaxSeq(context), KvMode.Int8, Environment.ProcessorCount);
            if (adapter is not null) decoder.AttachAdapter(adapter);
            var results = new List<ItemResult>();
            var stopTokens = BuildStopTokens(model.Vocab, tokenizer);
            ulong runSeed = adapter is null ? 20261204UL : 20261205UL;
            foreach (C9Item item in items)
            {
                string prompt = Render(item.Problem);
                int[] tokens = tokenizer.Encode(prompt);
                if (tokens.Length >= context)
                {
                    results.Add(new ItemResult(item.Id, item.AnswerType, "", "", false, "prompt-too-long"));
                    continue;
                }
                string text = Generate(decoder, tokenizer, tokens, maxNew, context, stopTokens, runSeed, item.Id);
                string? extracted = C9Scoring.Extract(text, item.AnswerType);
                C9Score score = C9Scoring.Score(item.AnswerType, item.Answer, extracted);
                results.Add(new ItemResult(item.Id, item.AnswerType, item.Answer, score.Extracted, score.Correct, "generated"));
            }
            double loss = double.NaN;
            if (lossLimit > 0)
            {
                int count = 0;
                double total = 0;
                foreach (C9Item item in items.Take(lossLimit))
                {
                    if (TryAnswerLoss(decoder, tokenizer, item, context, out double itemLoss))
                    {
                        total += itemLoss;
                        count++;
                    }
                }
                loss = count == 0 ? double.NaN : total / count;
            }
            return new RunResult(
                results.Count,
                results.Count(result => result.Correct),
                results.Count == 0 ? 0 : (double)results.Count(result => result.Correct) / results.Count,
                double.IsNaN(loss) ? (double?)null : Math.Round(loss, 6),
                results.GroupBy(result => result.AnswerType, StringComparer.Ordinal)
                    .OrderBy(group => group.Key, StringComparer.Ordinal)
                    .ToDictionary(
                        group => group.Key,
                        group => new TypeResult(group.Count(), group.Count(item => item.Correct),
                            group.Count() == 0 ? 0 : (double)group.Count(item => item.Correct) / group.Count()),
                        StringComparer.Ordinal));
        }

        private static string Generate(LrdDecoder decoder, ByteLevelTokenizer tokenizer, int[] prompt, int maxNew, int context,
            IReadOnlySet<int> stopTokens, ulong seed, string id)
        {
            decoder.Reset();
            float[] logits = Array.Empty<float>();
            foreach (int token in prompt) logits = decoder.Forward(token, decoder.Length);
            var generated = new List<int>();
            var sampler = new Sampler(MixSeed(seed, id));
            int budget = Math.Min(maxNew, context - prompt.Length);
            while (generated.Count < budget)
            {
                int next = sampler.Sample(logits, temperature: 0, topP: 1.0);
                if (stopTokens.Contains(next)) break;
                generated.Add(next);
                string text = tokenizer.Decode(generated);
                if (text.Contains('}') && C9Scoring.ExtractLastBoxed(text) is not null) break;
                if (generated.Count >= budget) break;
                logits = decoder.Forward(next, decoder.Length);
            }
            return tokenizer.Decode(generated);
        }

        private static bool TryAnswerLoss(LrdDecoder decoder, ByteLevelTokenizer tokenizer, C9Item item, int context, out double loss)
        {
            loss = 0;
            int[] promptTokens = tokenizer.Encode(Render(item.Problem) + "\n\nFinal answer: ");
            int[] answerTokens = tokenizer.Encode(item.Answer);
            var padded = new int[promptTokens.Length + answerTokens.Length];
            promptTokens.CopyTo(padded, 0);
            answerTokens.CopyTo(padded, promptTokens.Length);
            int[] tokens = padded;
            if (tokens.Length >= context || answerTokens.Length == 0) return false;
            decoder.Reset();
            float[] logits = Array.Empty<float>();
            int promptLength = promptTokens.Length;
            for (int i = 0; i < promptLength; i++) logits = decoder.Forward(tokens[i], decoder.Length);
            int count = 0;
            for (int i = promptLength; i < tokens.Length; i++)
            {
                int target = tokens[i];
                double max = double.NegativeInfinity;
                for (int v = 0; v < logits.Length; v++) if (logits[v] > max) max = logits[v];
                double sum = 0;
                for (int v = 0; v < logits.Length; v++) sum += Math.Exp(logits[v] - max);
                loss += -(logits[target] - max - Math.Log(sum));
                count++;
                if (i + 1 < tokens.Length) logits = decoder.Forward(tokens[i], decoder.Length);
            }
            if (count == 0) return false;
            loss /= count;
            return true;
        }

        private static string Render(string problem)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string name in PromptTemplate.Placeholders(PromptTemplates.Paper.ReasoningPrompt))
            {
                values[name] = name switch
                {
                    "problem" => problem,
                    "curr_summary" => "",
                    "sim_config" => "",
                    _ => throw new InvalidOperationException($"Unexpected template placeholder '{{{name}}}'."),
                };
            }
            return PromptTemplate.RenderSkippingEmpty(PromptTemplates.Paper.ReasoningPrompt, values);
        }

        private static HashSet<int> BuildStopTokens(VocabData vocab, ByteLevelTokenizer tokenizer)
        {
            var stops = new HashSet<int>();
            if (vocab.Eos >= 0) stops.Add(vocab.Eos);
            foreach ((string text, int id) in tokenizer.Specials)
                if (text.Contains("end", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("eot", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("im_end", StringComparison.OrdinalIgnoreCase))
                    stops.Add(id);
            return stops;
        }

        private static ulong MixSeed(ulong seed, string id)
        {
            ulong hash = 1469598103934665603UL;
            foreach (char c in id) { hash ^= c; hash *= 1099511628211UL; }
            return seed ^ hash;
        }

        private static bool HasFlag(string[] args, string name) => Array.Exists(args, argument => string.Equals(argument, name, StringComparison.Ordinal));

        private static string? Argument(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.Ordinal) && i + 1 < args.Length) return args[i + 1];
            return null;
        }

        private static int IntArgument(string[] args, string name, int fallback)
        {
            string? text = Argument(args, name);
            return text is not null && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
        }

        private static ulong ULongArgument(string[] args, string name, ulong fallback)
        {
            string? text = Argument(args, name);
            return text is not null && ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong value) ? value : fallback;
        }

        private static string FindRepositoryRoot()
        {
            string? directory = Environment.CurrentDirectory;
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory, "OPEN-LRD.slnx"))) return directory;
                directory = Path.GetDirectoryName(directory);
            }
            return Environment.CurrentDirectory;
        }

        private static int Fail(string message)
        {
            Console.Error.WriteLine(message);
            return 1;
        }

        private sealed record ItemResult(string Id, string AnswerType, string Expected, string Extracted, bool Correct, string Finish);
        private sealed record TypeResult(int Count, int Correct, double Accuracy);
        private sealed record RunResult(int Items, int Correct, double Accuracy, double? Loss, IReadOnlyDictionary<string, TypeResult> PerType);
    }
}
