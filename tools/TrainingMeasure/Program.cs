using System;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Tools;
using OPEN_LRD.Reasoning.Training;

namespace TrainingMeasure
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string root = FindRepositoryRoot();
            string modelPath = Argument(args, "--model") ??
                System.IO.Path.Combine(root, "Phi-4-mini-reasoning-GGUF", "Phi-4-mini-reasoning-g32.a12");
            int length = IntArgument(args, "--length", 512);
            int warmup = IntArgument(args, "--warmup", 64);
            if (!System.IO.File.Exists(modelPath)) return Fail("missing model: " + modelPath);
            if (length < 1 || warmup < 0) return Fail("--length must be positive and --warmup non-negative.");

            Console.WriteLine("loading " + modelPath);
            var loadWatch = Stopwatch.StartNew();
            WeightModel model = WeightFile.Read(modelPath, Argument(args, "--sha"));
            loadWatch.Stop();
            Console.WriteLine($"loaded in {loadWatch.Elapsed.TotalSeconds:F2}s; payload sha {model.FileSha256}");

            var random = new Random(20261204);
            int[] tokens = Tokens(length, model.Weights.Config.Vocab, random);
            bool train = HasFlag(args, "--train");
            if (train)
            {
                var parameters = new LoraParameters(model.Weights.Config, rank: 16, alpha: 16.0);
                parameters.Initialize(new Random(20261204), zeroB: true, scale: 0.02);
                var training = new TrainingModel(model.Weights, checkpointed: true, fast: true);
                var targets = new int[length];
                for (int i = 0; i + 1 < length; i++) targets[i] = tokens[i + 1];
                targets[length - 1] = -1;

                if (warmup > 0)
                {
                    int warmLength = Math.Min(warmup, length);
                    var warmTargets = new int[warmLength];
                    for (int i = 0; i + 1 < warmLength; i++) warmTargets[i] = tokens[i + 1];
                    warmTargets[warmLength - 1] = -1;
                    Console.WriteLine($"training warm-up {warmLength} tokens");
                    training.Forward(tokens.AsSpan(0, warmLength), warmTargets, parameters);
                    training.Backward(parameters);
                    parameters.ClearGrad();
                }

                long baselineManaged = GC.GetTotalMemory(true);
                long baselineWorking = Environment.WorkingSet;
                long peakWorking = baselineWorking;
                bool stop = false;
                Task sampler = Task.Run(() =>
                {
                    var process = Process.GetCurrentProcess();
                    while (!Volatile.Read(ref stop))
                    {
                        process.Refresh();
                        long current = process.WorkingSet64;
                        if (current > Interlocked.Read(ref peakWorking)) Interlocked.Exchange(ref peakWorking, current);
                        Thread.Sleep(50);
                    }
                });
                var watch = Stopwatch.StartNew();
                double loss = training.Forward(tokens, targets, parameters);
                double forwardSeconds = watch.Elapsed.TotalSeconds;
                training.Backward(parameters);
                watch.Stop();
                Volatile.Write(ref stop, true);
                sampler.GetAwaiter().GetResult();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long finalManaged = GC.GetTotalMemory(true);
                Process.GetCurrentProcess().Refresh();

                var trainingResult = new TrainingMeasurement
                {
                    Model = modelPath,
                    PayloadSha256 = model.FileSha256,
                    Length = length,
                    Warmup = warmup,
                    Rank = parameters.Rank,
                    Loss = Math.Round(loss, 6),
                    ForwardSeconds = Math.Round(forwardSeconds, 3),
                    StepSeconds = Math.Round(watch.Elapsed.TotalSeconds, 3),
                    TokensPerSecond = Math.Round(length / watch.Elapsed.TotalSeconds, 3),
                    BaselineWorkingSetMb = Math.Round(baselineWorking / 1048576.0, 1),
                    PeakWorkingSetMb = Math.Round(peakWorking / 1048576.0, 1),
                    StepWorkingSetMb = Math.Round((peakWorking - baselineWorking) / 1048576.0, 1),
                    ManagedAfterMb = Math.Round(finalManaged / 1048576.0, 1),
                    ManagedDeltaMb = Math.Round((finalManaged - baselineManaged) / 1048576.0, 1),
                };
                Console.WriteLine(JsonSerializer.Serialize(trainingResult, new JsonSerializerOptions { WriteIndented = true }));
                return 0;
            }

            var reference = new IncrementalReference(model.Weights, Math.Max(length, warmup));
            int[] warmTokens = Tokens(Math.Max(warmup, 1), model.Weights.Config.Vocab, random);
            if (warmup > 0)
            {
                Console.WriteLine($"warm-up {warmup} tokens");
                reference.Prefill(warmTokens.AsSpan(0, warmup));
            }

            long baselineManaged2 = GC.GetTotalMemory(true);
            long baselineWorking2 = Environment.WorkingSet;
            long peakWorking2 = baselineWorking2;
            bool stop2 = false;
            Task sampler2 = Task.Run(() =>
            {
                var process = Process.GetCurrentProcess();
                while (!Volatile.Read(ref stop2))
                {
                    process.Refresh();
                    long current = process.WorkingSet64;
                    if (current > Interlocked.Read(ref peakWorking2)) Interlocked.Exchange(ref peakWorking2, current);
                    Thread.Sleep(50);
                }
            });

            var watch2 = Stopwatch.StartNew();
            reference.Prefill(tokens);
            watch2.Stop();
            Volatile.Write(ref stop2, true);
            sampler2.GetAwaiter().GetResult();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long finalManaged2 = GC.GetTotalMemory(true);
            Process.GetCurrentProcess().Refresh();

            var result = new Measurement
            {
                Model = modelPath,
                PayloadSha256 = model.FileSha256,
                Length = length,
                Warmup = warmup,
                Seconds = Math.Round(watch2.Elapsed.TotalSeconds, 3),
                TokensPerSecond = Math.Round(length / watch2.Elapsed.TotalSeconds, 3),
                BaselineWorkingSetMb = Math.Round(baselineWorking2 / 1048576.0, 1),
                PeakWorkingSetMb = Math.Round(peakWorking2 / 1048576.0, 1),
                ForwardWorkingSetMb = Math.Round((peakWorking2 - baselineWorking2) / 1048576.0, 1),
                ManagedAfterMb = Math.Round(finalManaged2 / 1048576.0, 1),
                ManagedDeltaMb = Math.Round((finalManaged2 - baselineManaged2) / 1048576.0, 1),
            };
            Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }

        private static int[] Tokens(int count, int vocab, Random random)
        {
            var tokens = new int[count];
            for (int i = 0; i < count; i++) tokens[i] = random.Next(1, vocab);
            return tokens;
        }

        private static bool HasFlag(string[] args, string name) => Array.Exists(args, a => string.Equals(a, name, StringComparison.Ordinal));

        private static string? Argument(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.Ordinal) && i + 1 < args.Length) return args[i + 1];
            return null;
        }

        private static int IntArgument(string[] args, string name, int fallback)
        {
            string? text = Argument(args, name);
            return text is not null && int.TryParse(text, out int value) ? value : fallback;
        }

        private static string FindRepositoryRoot()
        {
            string? directory = Environment.CurrentDirectory;
            while (directory is not null)
            {
                if (System.IO.File.Exists(System.IO.Path.Combine(directory, "OPEN-LRD.slnx"))) return directory;
                directory = System.IO.Path.GetDirectoryName(directory);
            }
            return Environment.CurrentDirectory;
        }

        private static int Fail(string message)
        {
            Console.Error.WriteLine(message);
            return 1;
        }

        private sealed class TrainingMeasurement
        {
            public string Model { get; set; } = string.Empty;
            public string PayloadSha256 { get; set; } = string.Empty;
            public int Length { get; set; }
            public int Warmup { get; set; }
            public int Rank { get; set; }
            public double Loss { get; set; }
            public double ForwardSeconds { get; set; }
            public double StepSeconds { get; set; }
            public double TokensPerSecond { get; set; }
            public double BaselineWorkingSetMb { get; set; }
            public double PeakWorkingSetMb { get; set; }
            public double StepWorkingSetMb { get; set; }
            public double ManagedAfterMb { get; set; }
            public double ManagedDeltaMb { get; set; }
        }

        private sealed class Measurement
        {
            public string Model { get; set; } = string.Empty;
            public string PayloadSha256 { get; set; } = string.Empty;
            public int Length { get; set; }
            public int Warmup { get; set; }
            public double Seconds { get; set; }
            public double TokensPerSecond { get; set; }
            public double BaselineWorkingSetMb { get; set; }
            public double PeakWorkingSetMb { get; set; }
            public double ForwardWorkingSetMb { get; set; }
            public double ManagedAfterMb { get; set; }
            public double ManagedDeltaMb { get; set; }
        }
    }
}
