using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using OPEN_LRD.ModelFormats;
using OPEN_LRD.ModelFormats.Gguf;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Tools;

namespace LogitCheck
{
    /// <summary>
    /// Step 1 real-file check: the incremental dequantized reference against the runtime fp32-cache forward,
    /// plus an optional comparison with the independent full-sequence reference.
    /// </summary>
    internal static class IncrementalCheck
    {
        public static int Run(string[] args)
        {
            if (args.Length < 3)
            {
                Console.Error.WriteLine("Usage: LogitCheck --step1 <model.gguf> <model.a12> [prompt]");
                return 2;
            }
            string ggufPath = args[1], a12Path = args[2];
            string prompt = args.Length > 3 ? args[3] : "What is 17 * 23? Think step by step.";

            Console.WriteLine("loading runtime weights (A1.2)...");
            WeightModel model = WeightFile.Read(a12Path);
            var tokenizer = new ByteLevelTokenizer(model.Vocab);
            var tokens = new List<int>(tokenizer.Encode(prompt));
            while (tokens.Count < 64) tokens.AddRange(tokenizer.Encode(prompt));
            int[] prompt64 = tokens.Take(64).ToArray();
            Console.WriteLine($"  {model.Weights.Config.Vocab} tokens, prompt {prompt64.Length} tokens");

            Console.WriteLine("runtime forward (fp32 KV)...");
            var runtime = new float[prompt64.Length][];
            var runtimeWatch = Stopwatch.StartNew();
            {
                var decoder = new Decoder(model.Weights.WithMaxSeq(prompt64.Length), KvMode.Fp32, Environment.ProcessorCount);
                for (int t = 0; t < prompt64.Length; t++) runtime[t] = (float[])decoder.Forward(prompt64[t], t).Clone();
            }
            runtimeWatch.Stop();
            double runtimeRate = prompt64.Length / runtimeWatch.Elapsed.TotalSeconds;

            Console.WriteLine("incremental dequantized reference...");
            var reference = new IncrementalReference(model.Weights, prompt64.Length);
            var incremental = new float[prompt64.Length][];
            var referenceWatch = Stopwatch.StartNew();
            for (int t = 0; t < prompt64.Length; t++)
                incremental[t] = (float[])reference.Forward(prompt64[t], t).Clone();
            referenceWatch.Stop();
            double referenceRate = prompt64.Length / referenceWatch.Elapsed.TotalSeconds;

            double worst = 0;
            Console.WriteLine("  position   relative error");
            for (int t = 0; t < prompt64.Length; t++)
            {
                double error = RelativeError(runtime[t], incremental[t]);
                worst = Math.Max(worst, error);
                if (t < 4 || t == prompt64.Length - 1 || error > 1e-3)
                    Console.WriteLine($"  {t,8}   {error:E3}");
            }
            Console.WriteLine($"  worst relative error {worst:E3} (threshold 1e-3)");
            Console.WriteLine($"  tokens/s: runtime {runtimeRate:F3}, reference {referenceRate:F3}");
            bool ok = worst <= 1e-3;

            int full = 0;
            string? fullSetting = Environment.GetEnvironmentVariable("LOGITCHECK_STEP1_FULL");
            if (!string.IsNullOrWhiteSpace(fullSetting) && int.TryParse(fullSetting, out int parsed) && parsed > 0)
                full = Math.Min(parsed, prompt64.Length);
            if (full > 0)
            {
                Console.WriteLine($"independent full forward, lengths 1..{full} (dequantized)...");
                using var fs = new FileStream(ggufPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
                GgufHeader header = GgufReader.Read(ggufPath, keepStringArrays: false);
                var independent = new Reference(ggufPath, header, fs, model.Weights);
                double fullWorst = 0;
                for (int n = 1; n <= full; n++)
                {
                    float[][] expected = independent.Forward(prompt64.AsSpan(0, n).ToArray());
                    for (int t = 0; t < n; t++)
                    {
                        double error = RelativeError(expected[t], incremental[t]);
                        fullWorst = Math.Max(fullWorst, error);
                        if (error > 1e-4)
                            Console.WriteLine($"  length {n}, position {t}: relative error {error:E3}");
                    }
                    Console.WriteLine($"  length {n,2}: worst {fullWorst:E3}");
                }
                Console.WriteLine($"  full-forward worst relative error {fullWorst:E3} (threshold 1e-4)");
                ok &= fullWorst <= 1e-4;
            }

            Console.WriteLine(ok ? "STEP 1 RESULT: PASS" : "STEP 1 RESULT: FAIL");
            return ok ? 0 : 1;
        }

        private static double RelativeError(float[] expected, float[] actual)
        {
            double diff = 0, scale = 0;
            for (int i = 0; i < expected.Length; i++)
            {
                double d = (double)actual[i] - expected[i];
                diff += d * d;
                scale += (double)expected[i] * expected[i];
            }
            return Math.Sqrt(diff) / Math.Max(Math.Sqrt(scale), 1e-6);
        }
    }
}
