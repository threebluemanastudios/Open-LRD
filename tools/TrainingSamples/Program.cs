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

namespace TrainingSamples
{
    internal static class Program
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        private static int Main(string[] args)
        {
            string root = FindRepositoryRoot();
            string manifest = Argument(args, "--manifest") ?? Path.Combine(root, "Generator", "out", "training-manifest.jsonl");
            string modelPath = Argument(args, "--model") ?? Path.Combine(root, "Phi-4-mini-reasoning-GGUF", "Phi-4-mini-reasoning-g32.a12");
            string output = Argument(args, "--out") ?? Path.Combine(root, "Generator", "out", "rejection-samples.jsonl");
            int limit = IntArgument(args, "--limit", 500);
            int samples = IntArgument(args, "--samples", 4);
            int maxAccepted = IntArgument(args, "--max-accepted", 2);
            int maxNew = IntArgument(args, "--max-new", 512);
            int context = IntArgument(args, "--context", 8192);
            int seed = IntArgument(args, "--seed", 20261204);
            double temperature = DoubleArgument(args, "--temperature", 0.7);
            double topP = DoubleArgument(args, "--top-p", 0.95);
            bool resume = HasFlag(args, "--resume");
            bool allowNonBoxed = HasFlag(args, "--allow-non-boxed");
            if (!File.Exists(manifest)) return Fail("missing manifest: " + manifest);
            if (!File.Exists(modelPath)) return Fail("missing model: " + modelPath);
            if (limit < 1 || samples < 1 || maxAccepted < 1 || maxNew < 1 || context < 256) return Fail("invalid limit/sample/context arguments.");
            if (!(temperature >= 0) || !(topP > 0 && topP <= 1)) return Fail("invalid temperature/top-p.");

            var entries = Load(manifest);
            var completed = resume && File.Exists(output)
                ? new HashSet<string>(Load(output).Select(entry => entry.Id), StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            if (!resume && File.Exists(output)) return Fail("output already exists; pass --resume to append.");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);

            var todo = entries.Where(entry => entry.NeedsRejectionSample && !string.IsNullOrWhiteSpace(entry.Problem) &&
                                              !string.IsNullOrWhiteSpace(entry.Answer) && !completed.Contains(entry.Id))
                              .Take(limit)
                              .ToArray();
            if (todo.Length == 0) return Fail("no items need rejection sampling.");

            Console.WriteLine("loading " + modelPath);
            WeightModel model = WeightFile.Read(modelPath, Argument(args, "--sha"));
            var tokenizer = new ByteLevelTokenizer(model.Vocab);
            var decoder = new LrdDecoder(model.Weights.WithMaxSeq(context), KvMode.Int8, Environment.ProcessorCount);
            HashSet<int> stopTokens = BuildStopTokens(model.Vocab, tokenizer);
            PromptTemplateEntry template = PromptTemplates.Paper;
            int visited = 0, acceptedItems = 0, acceptedTraces = 0, failed = 0;
            using var writer = new StreamWriter(new FileStream(output, FileMode.Append, FileAccess.Write, FileShare.Read));
            foreach (TrainingEntry entry in todo)
            {
                visited++;
                var promptValues = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string name in PromptTemplate.Placeholders(template.ReasoningPrompt))
                {
                    promptValues[name] = name switch
                    {
                        "problem" => entry.Problem,
                        "curr_summary" => "",
                        "sim_config" => "",
                        _ => throw new InvalidOperationException($"Unexpected template placeholder '{{{name}}}'."),
                    };
                }
                string prompt = PromptTemplate.RenderSkippingEmpty(template.ReasoningPrompt, promptValues);
                int[] promptTokens = tokenizer.Encode(prompt);
                if (promptTokens.Length >= context)
                {
                    failed++;
                    continue;
                }
                int acceptedForItem = 0;
                for (int sample = 0; sample < samples && acceptedForItem < maxAccepted; sample++)
                {
                    ulong sampleSeed = MixSeed((ulong)seed, entry.Id, sample);
                    string trace = Generate(decoder, tokenizer, promptTokens, maxNew, context, temperature, topP, sampleSeed, stopTokens);
                    string? boxed = C9Scoring.ExtractLastBoxed(trace);
                    if (boxed is null && allowNonBoxed) boxed = C9Scoring.Extract(trace, entry.AnswerType);
                    if (boxed is null) continue;
                    C9Score score = C9Scoring.Score(entry.AnswerType, entry.Answer, boxed);
                    if (!score.Correct) continue;
                    var accepted = new TrainingEntry
                    {
                        Id = entry.Id,
                        Source = entry.Source,
                        License = entry.License,
                        Problem = entry.Problem,
                        Answer = entry.Answer,
                        AnswerType = entry.AnswerType,
                        Solution = trace,
                        NeedsRejectionSample = false,
                        RejectionSampleIndex = sample,
                        RejectionTemperature = temperature,
                    };
                    writer.WriteLine(JsonSerializer.Serialize(accepted, JsonOptions));
                    writer.Flush();
                    acceptedForItem++;
                    acceptedTraces++;
                }
                if (acceptedForItem > 0) acceptedItems++;
                if (visited % 10 == 0)
                    Console.WriteLine($"visited {visited}/{todo.Length}; accepted items {acceptedItems}; traces {acceptedTraces}; failed {failed}");
            }
            double rate = visited == 0 ? 0 : (double)acceptedItems / visited;
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                mode = "rejection-sampling",
                modelSha256 = model.FileSha256,
                manifest,
                output,
                visited,
                acceptedItems,
                acceptedTraces,
                failed,
                acceptanceRate = Math.Round(rate, 4),
                pilotFallbackRequired = rate < 0.10,
                allowNonBoxed,
                temperature,
                topP,
                samples,
                maxAccepted,
                maxNew,
                context,
                seed,
            }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }

        private static string Generate(LrdDecoder decoder, ByteLevelTokenizer tokenizer, int[] prompt, int maxNew, int context,
            double temperature, double topP, ulong seed, IReadOnlySet<int> stopTokens)
        {
            int budget = Math.Min(maxNew, context - prompt.Length);
            decoder.Reset();
            float[] logits = decoder.Prefill(prompt);
            var generated = new List<int>(budget);
            var sampler = new Sampler(seed);
            while (generated.Count < budget)
            {
                int next = sampler.Sample(logits, temperature, topP);
                if (stopTokens.Contains(next)) break;
                generated.Add(next);
                string text = tokenizer.Decode(generated);
                if (text.Contains('}') && C9Scoring.ExtractLastBoxed(text) is not null) break;
                if (generated.Count >= budget) break;
                logits = decoder.Forward(next, decoder.Length);
            }
            return tokenizer.Decode(generated);
        }

        private static List<TrainingEntry> Load(string path)
        {
            var entries = new List<TrainingEntry>();
            foreach (string line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                TrainingEntry? entry = JsonSerializer.Deserialize<TrainingEntry>(line, JsonOptions);
                if (entry is not null) entries.Add(entry);
            }
            return entries;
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

        private static ulong MixSeed(ulong seed, string id, int sample)
        {
            ulong hash = 1469598103934665603UL;
            foreach (char c in id) { hash ^= c; hash *= 1099511628211UL; }
            hash ^= (ulong)(uint)sample;
            hash *= 1099511628211UL;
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

        private static double DoubleArgument(string[] args, string name, double fallback)
        {
            string? text = Argument(args, name);
            return text is not null && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : fallback;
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

        private sealed class TrainingEntry
        {
            public string Id { get; set; } = string.Empty;
            public string Source { get; set; } = string.Empty;
            public string License { get; set; } = string.Empty;
            public string Problem { get; set; } = string.Empty;
            public string Answer { get; set; } = string.Empty;
            public string AnswerType { get; set; } = string.Empty;
            public string? Solution { get; set; }
            public bool NeedsRejectionSample { get; set; }
            public int RejectionSampleIndex { get; set; }
            public double RejectionTemperature { get; set; }
        }
    }
}
