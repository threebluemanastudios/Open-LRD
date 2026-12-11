using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.ModelFormats;
using OPEN_LRD.ModelFormats.Gguf;

// C5 logit check. Usage: LogitCheck <model.gguf> <model.a12> [prompt text]
// 1) Tokenizer checks on the stored vocabulary (round trips, specials, pre-tokenizer).
// 2) Runtime logits (fp32 KV) for the prompt, read from the A1.2 file.
// 3) Independent fp32 reference logits from the BF16 GGUF.
// 4) Per-position comparison: max and mean absolute logit difference, top-1 agreement, and top-5 agreement.
namespace LogitCheck
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--step1") return IncrementalCheck.Run(args);
            if (args.Length < 2)
            {
                Console.Error.WriteLine("Usage: LogitCheck <model.gguf> <model.a12> [prompt text]");
                return 2;
            }
            string prompt = args.Length > 2 ? args[2] : "What is 17 * 23? Think step by step.";
            bool ok = true;

            Console.WriteLine("loading runtime weights (A1.2)...");
            WeightModel? model = WeightFile.Read(args[1]);
            var tokenizer = new ByteLevelTokenizer(model.Vocab);
            Console.WriteLine($"  {model.Weights.Config.Vocab} tokens, {model.Vocab.Merges.Count} merges, file sha256 {model.FileSha256}");

            ok &= TokenizerChecks(tokenizer, model.Vocab);
            VocabData vocabData = model.Vocab;

            int[] tokens = tokenizer.Encode(prompt);
            Console.WriteLine($"prompt: {tokens.Length} tokens: [{string.Join(", ", tokens)}]");

            Console.WriteLine("runtime forward (fp32 KV)...");
            var runtime = new float[tokens.Length][];
            {
                // The prompt is short, so a 256-position view keeps the fp32 KV cache small (the full 16k cache is 4.3 GB).
                var decoder = new OPEN_LRD.Reasoning.Inference.Decoder(model.Weights.WithMaxSeq(256), KvMode.Fp32, MatVecEngine.DefaultBlocks);
                for (int t = 0; t < tokens.Length; t++) runtime[t] = (float[])decoder.Forward(tokens[t], t).Clone();
            }
            // Release the runtime model before the reference pass (memory). Dequantized mode still needs the weights.
            bool dequant = Environment.GetEnvironmentVariable("LOGITCHECK_DEQUANT") == "1";
            DecoderWeights? kept = dequant ? model.Weights : null;
            model = null;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Console.WriteLine("reference forward (fp32 from BF16 GGUF)...");
            using var fs = new FileStream(args[0], FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            GgufHeader h = GgufReader.Read(args[0], keepStringArrays: false);
            // LOGITCHECK_DEQUANT=1 takes the projections from the runtime's int8 weights, so the comparison isolates
            // arithmetic from quantization.
            Console.WriteLine(dequant ? "reference mode: dequantized runtime weights" : "reference mode: BF16 source weights");
            var reference = new Reference(args[0], h, fs, kept);
            float[][] expected = reference.Forward(tokens);

            ok &= Compare(tokenizer, runtime, expected);
            _ = vocabData;
            Console.WriteLine(ok ? "C5 RESULT: PASS" : "C5 RESULT: FAIL");
            return ok ? 0 : 1;
        }

        private static bool TokenizerChecks(ByteLevelTokenizer tk, VocabData vocab)
        {
            bool ok = true;
            string[] samples =
            {
                "Hello, world!", "What is 17 * 23?", "  leading and trailing  ", "line one\nline two\r\n\tTabbed",
                "héllo wörld", "世界你好", "emoji 🙂 test", "x = f(y) + 3.14159; // code", "don't won't it's",
            };
            foreach (string s in samples)
            {
                string back = tk.Decode(tk.Encode(s));
                bool same = back == s;
                ok &= same;
                Console.WriteLine($"  round trip {(same ? "ok  " : "FAIL")} {Escape(s)}");
            }
            IReadOnlyList<string> pieces = ByteLevelTokenizer.Pretokenize("Hello, world!");
            bool split = pieces.SequenceEqual(new[] { "Hello", ",", " world", "!" });
            ok &= split;
            Console.WriteLine($"  pre-tokenizer {(split ? "ok  " : "FAIL")} Hello, world! -> [{string.Join("|", pieces)}]");
            if (vocab.Bos >= 0)
            {
                string eos = vocab.Tokens[vocab.Eos];
                bool special = tk.Specials.TryGetValue(eos, out int id) && id == vocab.Eos;
                ok &= special;
                Console.WriteLine($"  special {eos} -> id {vocab.Eos} {(special ? "ok" : "FAIL")}");
            }
            int[] withSpecial = tk.Encode("a<|im_start|>b");
            Console.WriteLine($"  specials inside text: [{string.Join(", ", withSpecial)}]");
            return ok;
        }

        private static bool Compare(ByteLevelTokenizer tk, float[][] runtime, float[][] expected)
        {
            bool ok = true;
            double worstMax = 0, sumMean = 0, sumSq = 0, sumRef = 0;
            int top1 = 0, top5 = 0;
            for (int t = 0; t < runtime.Length; t++)
            {
                float[] a = runtime[t], b = expected[t];
                double max = 0, mean = 0;
                for (int v = 0; v < a.Length; v++)
                {
                    double d = Math.Abs(a[v] - b[v]);
                    max = Math.Max(max, d);
                    mean += d;
                    sumSq += d * d;
                    sumRef += (double)b[v] * b[v];
                }
                mean /= a.Length;
                worstMax = Math.Max(worstMax, max);
                sumMean += mean;
                int ra = ArgMax(a), rb = ArgMax(b);
                if (ra == rb) top1++;
                if (TopK(a, 5).Contains(rb)) top5++;
                // Margin: how much the reference prefers its top-1 over the runtime's top-1. Small means a near-tie.
                double margin = b[rb] - b[ra];
                string note = ra == rb ? "same" : $"DIFFERS (reference margin {margin:F4} logits)";
                Console.WriteLine($"  position {t,2}: max |diff| {max:F4}, mean |diff| {mean:F6}, top-1 {note} ({tk.Decode(new[] { rb })})");
            }
            int n = runtime.Length;
            double rms = Math.Sqrt(sumSq / ((double)n * runtime[0].Length));
            double refRms = Math.Sqrt(sumRef / ((double)n * runtime[0].Length));
            Console.WriteLine($"summary: positions {n}, worst max |diff| {worstMax:F4}, mean |diff| {sumMean / n:F6}");
            Console.WriteLine($"         logit RMS error {rms:F5} vs reference RMS {refRms:F4} (relative {rms / refRms:P3})");
            Console.WriteLine($"         top-1 agreement {top1}/{n}, top-5 agreement {top5}/{n}");
            ok &= top1 == n;
            Console.WriteLine($"         top-1 at every position: {(top1 == n ? "yes" : "no")}");
            return ok;
        }

        private static int ArgMax(float[] x)
        {
            int best = 0;
            for (int i = 1; i < x.Length; i++) if (x[i] > x[best]) best = i;
            return best;
        }

        private static List<int> TopK(float[] x, int k) =>
            Enumerable.Range(0, x.Length).OrderByDescending(i => x[i]).Take(k).ToList();

        private static string Escape(string s) => s.Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");
    }
}
