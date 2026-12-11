using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Training;

namespace Trainer
{
    internal static class Program
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        private static int Main(string[] args)
        {
            string root = FindRepositoryRoot();
            string manifestPath = Argument(args, "--manifest") ?? Path.Combine(root, "Generator", "out", "training-manifest.jsonl");
            string modelPath = Argument(args, "--model") ?? Path.Combine(root, "Phi-4-mini-reasoning-GGUF", "Phi-4-mini-reasoning-g32.a12");
            string outputPath = Argument(args, "--out") ?? Path.Combine(root, "Generator", "out", "trainer.lora");
            int rank = IntArgument(args, "--rank", 16);
            double alpha = DoubleArgument(args, "--alpha", 16.0);
            double learningRate = DoubleArgument(args, "--lr", 1e-4);
            int epochs = IntArgument(args, "--epochs", 1);
            int maxSteps = IntArgument(args, "--max-steps", int.MaxValue);
            int maxSeq = IntArgument(args, "--max-seq", 512);
            int accumulation = IntArgument(args, "--accum", 8);
            int validationCount = IntArgument(args, "--validation-count", 0);
            int seed = IntArgument(args, "--seed", 20261204);
            string? resumePath = Argument(args, "--resume");
            bool dryRun = HasFlag(args, "--dry-run");
            if (rank < 1 || rank > 64) return Fail("--rank must be 1 to 64.");
            if (!(alpha > 0) || !double.IsFinite(alpha)) return Fail("--alpha must be finite and positive.");
            if (!(learningRate > 0) || !double.IsFinite(learningRate)) return Fail("--lr must be finite and positive.");
            if (epochs < 0) return Fail("--epochs cannot be negative.");
            if (maxSteps < 0) return Fail("--max-steps cannot be negative.");
            if (maxSeq < 2) return Fail("--max-seq must be at least 2.");
            if (accumulation < 1) return Fail("--accum must be positive.");
            if (validationCount < 0) return Fail("--validation-count cannot be negative.");
            if (!File.Exists(manifestPath)) return Fail("missing manifest: " + manifestPath);
            if (!File.Exists(modelPath)) return Fail("missing model: " + modelPath);

            Console.WriteLine("loading model " + modelPath);
            WeightModel model = WeightFile.Read(modelPath, Argument(args, "--sha"));
            string configHash = ComputeConfigHash(model.Weights.Config, rank, alpha);
            var tokenizer = new ByteLevelTokenizer(model.Vocab);
            List<TrainingExample> examples = LoadExamples(manifestPath);
            if (validationCount >= examples.Count) validationCount = Math.Max(0, examples.Count / 10);
            List<TrainingExample> validation = examples.Take(validationCount).ToList();
            List<TrainingExample> training = examples.Skip(validationCount).ToList();
            if (training.Count == 0) return Fail("the manifest has no entries with a reference solution.");
            int skipped = 0;
            var prepared = new List<PreparedExample>();
            foreach (TrainingExample example in training)
            {
                if (TryPrepare(example, tokenizer, maxSeq, out PreparedExample preparedExample)) prepared.Add(preparedExample);
                else skipped++;
            }
            if (prepared.Count == 0) return Fail("no training example fits --max-seq.");
            Console.WriteLine($"manifest {examples.Count} example(s); training {prepared.Count}; validation {validation.Count}; skipped {skipped}; rank {rank}; lr {learningRate:G4}; epochs {epochs}; accum {accumulation}");
            if (dryRun) return 0;
            if (HasFlag(args, "--lr-sweep"))
                return RunLrSweep(args, model, prepared, validation, rank, alpha, maxSeq, seed, accumulation, outputPath);

            var parameters = new LoraParameters(model.Weights.Config, rank, alpha);
            var optimizer = new AdamW(parameters.FlatCount, learningRate, beta1: 0.9, beta2: 0.999, weightDecay: 0.01);
            int startEpoch = 0;
            string checkpointPath = Path.ChangeExtension(outputPath, ".ckpt");
            if (resumePath is not null)
            {
                if (!File.Exists(resumePath)) return Fail("missing resume adapter: " + resumePath);
                LoraAdapter adapter = LoraAdapter.Read(resumePath, model.FileSha256, model.Weights.Config);
                parameters.LoadFromAdapter(adapter);
                if (File.Exists(checkpointPath))
                {
                    TrainingCheckpoint checkpoint = TrainingCheckpoint.Read(checkpointPath);
                    if (checkpoint.BaseSha256 != model.FileSha256) return Fail("checkpoint is bound to a different base model.");
                    if (checkpoint.ConfigSha256 != configHash) return Fail("checkpoint config hash does not match this run.");
                    if (checkpoint.Rank != rank || Math.Abs(checkpoint.Alpha - alpha) > 1e-6) return Fail("checkpoint rank/alpha does not match this run.");
                    if (checkpoint.FirstMoments.Length != parameters.FlatCount) return Fail("checkpoint moment count does not match the adapter.");
                    optimizer.RestoreMoments(checkpoint.FirstMoments, checkpoint.SecondMoments, checkpoint.StepCount);
                    startEpoch = checkpoint.Epoch;
                    Console.WriteLine($"resumed {resumePath} at epoch {startEpoch}, step {checkpoint.StepCount}");
                }
                else
                {
                    Console.WriteLine("resumed parameters without checkpoint moments; optimizer starts fresh");
                }
            }
            else
            {
                parameters.Initialize(new Random(seed), zeroB: true, scale: 0.02);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            string logPath = Path.ChangeExtension(outputPath, ".log.jsonl");
            var flatParameters = new double[parameters.FlatCount];
            var flatGradients = new double[parameters.FlatCount];
            var accumulatedA = new double[parameters.A.Length];
            var accumulatedB = new double[parameters.B.Length];
            var trainingModel = new TrainingModel(model.Weights, checkpointed: true, fast: true);
            using var log = new StreamWriter(new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.Read));
            int accumulated = 0;
            int step = optimizer.StepCount;
            var random = new Random(seed);
            var watch = Stopwatch.StartNew();

            for (int epoch = startEpoch; epoch < epochs && step < maxSteps; epoch++)
            {
                int[] order = Enumerable.Range(0, prepared.Count).ToArray();
                Shuffle(order, random);
                foreach (int index in order)
                {
                    if (step >= maxSteps) break;
                    PreparedExample example = prepared[index];
                    double loss = trainingModel.Forward(example.Tokens, example.Targets, parameters);
                    trainingModel.Backward(parameters);
                    for (int i = 0; i < accumulatedA.Length; i++) accumulatedA[i] += parameters.GradA[i];
                    for (int i = 0; i < accumulatedB.Length; i++) accumulatedB[i] += parameters.GradB[i];
                    accumulated++;
                    if (accumulated < accumulation) continue;

                    CopyFlat(parameters, accumulatedA, accumulatedB, accumulation, flatParameters, flatGradients);
                    optimizer.Step(flatParameters, flatGradients);
                    WriteFlat(parameters, flatParameters);
                    Array.Clear(accumulatedA);
                    Array.Clear(accumulatedB);
                    accumulated = 0;
                    step++;
                    log.WriteLine(JsonSerializer.Serialize(new
                    {
                        epoch,
                        step,
                        loss = Math.Round(loss, 6),
                        tokens = example.Tokens.Length,
                        accumulated = accumulation,
                        elapsedMs = watch.ElapsedMilliseconds,
                    }));
                    log.Flush();
                    if (step % 10 == 0) Console.WriteLine($"epoch {epoch} step {step}: loss {loss:F4}, {watch.Elapsed.TotalSeconds:F1}s");
                }

                if (step >= maxSteps) break;
                string adapterPath = outputPath;
                parameters.ToAdapter(model.FileSha256).Write(adapterPath);
                var first = new double[parameters.FlatCount];
                var second = new double[parameters.FlatCount];
                optimizer.CopyMoments(first, second);
                new TrainingCheckpoint
                {
                    BaseSha256 = model.FileSha256,
                    ConfigSha256 = configHash,
                    Seed = seed,
                    Epoch = epoch + 1,
                    StepCount = optimizer.StepCount,
                    Rank = rank,
                    Alpha = alpha,
                    LearningRate = learningRate,
                    FirstMoments = first,
                    SecondMoments = second,
                }.Write(checkpointPath);
                double validationLoss = validation.Count == 0 ? double.NaN : ValidationLoss(trainingModel, parameters, validation, tokenizer, maxSeq);
                log.WriteLine(JsonSerializer.Serialize(new
                {
                    epoch,
                    completedEpoch = epoch + 1,
                    step = optimizer.StepCount,
                    validationLoss = double.IsNaN(validationLoss) ? (double?)null : Math.Round(validationLoss, 6),
                    adapterPath,
                    checkpointPath,
                }));
                log.Flush();
                Console.WriteLine($"epoch {epoch} complete: step {optimizer.StepCount}, validation {validationLoss:F4}, adapter {adapterPath}");
            }

            if (accumulated > 0)
            {
                CopyFlat(parameters, accumulatedA, accumulatedB, accumulated, flatParameters, flatGradients);
                optimizer.Step(flatParameters, flatGradients);
                WriteFlat(parameters, flatParameters);
            }
            parameters.ToAdapter(model.FileSha256).Write(outputPath);
            Console.WriteLine($"wrote {outputPath} ({new FileInfo(outputPath).Length:N0} bytes)");
            return 0;
        }

        private static string ComputeConfigHash(ModelConfig config, int rank, double alpha)
        {
            string text = string.Join("|", config.Hidden, config.Layers, config.Heads, config.KvHeads,
                config.HeadDim, config.Ffn, config.Vocab, config.MaxSeq, config.RotaryDims, rank,
                alpha.ToString("R", CultureInfo.InvariantCulture));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        }

        private static int RunLrSweep(string[] args, WeightModel model, List<PreparedExample> prepared,
            List<TrainingExample> validation, int rank, double alpha, int maxSeq, int seed, int accumulation, string outputPath)
        {
            string rawValues = Argument(args, "--lr-values") ?? "1e-4,3e-4,1e-3";
            double[] values = rawValues.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(text => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture))
                .ToArray();
            if (values.Length == 0 || values.Any(value => !(value > 0) || !double.IsFinite(value)))
                return Fail("--lr-values must contain positive finite numbers.");
            int sweepSteps = IntArgument(args, "--sweep-steps", 20);
            int sweepValidationCount = IntArgument(args, "--sweep-validation", 50);
            if (sweepSteps < 1) return Fail("--sweep-steps must be positive.");
            if (sweepValidationCount < 1) return Fail("--sweep-validation must be positive.");
            var sweepValidation = validation.Count > 0
                ? validation
                : null;
            List<PreparedExample> sweepTraining;
            List<TrainingExample> validationExamples;
            if (sweepValidation is not null)
            {
                validationExamples = sweepValidation;
                sweepTraining = prepared;
            }
            else
            {
                int count = Math.Min(sweepValidationCount, Math.Max(1, prepared.Count / 5));
                validationExamples = new List<TrainingExample>();
                sweepTraining = prepared.Skip(count).ToList();
                foreach (PreparedExample example in prepared.Take(count))
                {
                    validationExamples.Add(new TrainingExample
                    {
                        Problem = "prepared",
                        Answer = "",
                        Solution = "",
                        Tokens = example.Tokens,
                        Targets = example.Targets,
                    });
                }
            }
            if (sweepTraining.Count == 0) return Fail("the sweep has no training examples.");
            var results = new List<SweepResult>();
            foreach (double learningRate in values)
            {
                var parameters = new LoraParameters(model.Weights.Config, rank, alpha);
                parameters.Initialize(new Random(seed), zeroB: true, scale: 0.02);
                var optimizer = new AdamW(parameters.FlatCount, learningRate, beta1: 0.9, beta2: 0.999, weightDecay: 0.01);
                var flatParameters = new double[parameters.FlatCount];
                var flatGradients = new double[parameters.FlatCount];
                var accumulatedA = new double[parameters.A.Length];
                var accumulatedB = new double[parameters.B.Length];
                var trainingModel = new TrainingModel(model.Weights, checkpointed: true, fast: true);
                int accumulated = 0;
                int steps = 0;
                var watch = Stopwatch.StartNew();
                foreach (PreparedExample example in sweepTraining)
                {
                    if (steps >= sweepSteps) break;
                    trainingModel.Forward(example.Tokens, example.Targets, parameters);
                    trainingModel.Backward(parameters);
                    for (int i = 0; i < accumulatedA.Length; i++) accumulatedA[i] += parameters.GradA[i];
                    for (int i = 0; i < accumulatedB.Length; i++) accumulatedB[i] += parameters.GradB[i];
                    accumulated++;
                    if (accumulated < accumulation) continue;
                    CopyFlat(parameters, accumulatedA, accumulatedB, accumulation, flatParameters, flatGradients);
                    optimizer.Step(flatParameters, flatGradients);
                    WriteFlat(parameters, flatParameters);
                    Array.Clear(accumulatedA);
                    Array.Clear(accumulatedB);
                    accumulated = 0;
                    steps++;
                }
                double loss = ValidationLoss(trainingModel, parameters, validationExamples, new ByteLevelTokenizer(model.Vocab), maxSeq);
                results.Add(new SweepResult(learningRate, steps, Math.Round(loss, 6), watch.ElapsedMilliseconds));
                Console.WriteLine($"lr {learningRate:G4}: steps {steps}, validation {loss:F6}, {watch.Elapsed.TotalSeconds:F1}s");
            }
            string sweepPath = Path.ChangeExtension(outputPath, ".sweep.json");
            File.WriteAllText(sweepPath, JsonSerializer.Serialize(new
            {
                modelSha256 = model.FileSha256,
                rank,
                alpha,
                sweepSteps,
                validationExamples = validationExamples.Count,
                results,
                best = results.Where(result => double.IsFinite(result.ValidationLoss))
                    .OrderBy(result => result.ValidationLoss)
                    .ThenBy(result => result.LearningRate)
                    .FirstOrDefault(),
            }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("wrote " + sweepPath);
            return 0;
        }

        private sealed record SweepResult(double LearningRate, int Steps, double ValidationLoss, long ElapsedMs);

        private static List<TrainingExample> LoadExamples(string manifestPath)
        {
            var examples = new List<TrainingExample>();
            foreach (string line in File.ReadLines(manifestPath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                TrainingExample? example = JsonSerializer.Deserialize<TrainingExample>(line, JsonOptions);
                if (example is null || string.IsNullOrWhiteSpace(example.Problem) || string.IsNullOrWhiteSpace(example.Solution)) continue;
                examples.Add(example);
            }
            return examples;
        }

        private static bool TryPrepare(TrainingExample example, ByteLevelTokenizer tokenizer, int maxSeq, out PreparedExample prepared)
        {
            string prompt = "Problem:\n" + example.Problem.Trim() +
                            "\n\nSolution:\n";
            string solution = example.Solution!.Trim() +
                              "\n\nFinal answer: " + (example.Answer ?? string.Empty).Trim();
            int[] promptTokens = tokenizer.Encode(prompt);
            int[] solutionTokens = tokenizer.Encode(solution);
            if (promptTokens.Length >= maxSeq - 1 || solutionTokens.Length == 0)
            {
                prepared = default;
                return false;
            }
            int solutionLength = Math.Min(solutionTokens.Length, maxSeq - promptTokens.Length);
            if (solutionLength <= 0)
            {
                prepared = default;
                return false;
            }
            var tokens = new int[promptTokens.Length + solutionLength];
            promptTokens.CopyTo(tokens, 0);
            Array.Copy(solutionTokens, 0, tokens, promptTokens.Length, solutionLength);
            var targets = new int[tokens.Length];
            for (int i = 0; i < targets.Length; i++) targets[i] = -1;
            for (int i = promptTokens.Length - 1; i < targets.Length - 1; i++) targets[i] = tokens[i + 1];
            prepared = new PreparedExample(tokens, targets);
            return true;
        }

        private static double ValidationLoss(TrainingModel model, LoraParameters parameters, List<TrainingExample> validation, ByteLevelTokenizer tokenizer, int maxSeq)
        {
            double total = 0;
            int count = 0;
            foreach (TrainingExample example in validation)
            {
                if (example.Tokens is not null && example.Targets is not null)
                {
                    total += model.Forward(example.Tokens, example.Targets, parameters);
                    count++;
                    continue;
                }
                if (!TryPrepare(example, tokenizer, maxSeq, out PreparedExample prepared)) continue;
                total += model.Forward(prepared.Tokens, prepared.Targets, parameters);
                count++;
            }
            return count == 0 ? double.NaN : total / count;
        }

        private static void CopyFlat(LoraParameters parameters, double[] accumulatedA, double[] accumulatedB, int count, double[] flatParameters, double[] flatGradients)
        {
            for (int i = 0; i < parameters.A.Length; i++)
            {
                flatParameters[i] = parameters.A[i];
                flatGradients[i] = accumulatedA[i] / count;
            }
            for (int i = 0; i < parameters.B.Length; i++)
            {
                int index = parameters.A.Length + i;
                flatParameters[index] = parameters.B[i];
                flatGradients[index] = accumulatedB[i] / count;
            }
        }

        private static void WriteFlat(LoraParameters parameters, double[] flatParameters)
        {
            Array.Copy(flatParameters, 0, parameters.A, 0, parameters.A.Length);
            Array.Copy(flatParameters, parameters.A.Length, parameters.B, 0, parameters.B.Length);
        }

        private static void Shuffle(int[] order, Random random)
        {
            for (int i = order.Length - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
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

        private sealed class TrainingExample
        {
            public string Problem { get; set; } = string.Empty;
            public string? Solution { get; set; }
            public string? Answer { get; set; }
            public int[]? Tokens { get; set; }
            public int[]? Targets { get; set; }
        }

        private readonly record struct PreparedExample(int[] Tokens, int[] Targets);
    }
}
