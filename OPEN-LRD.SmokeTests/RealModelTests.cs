using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Safety;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    // Opt-in tests that need the converted Phi-4-mini file (about 4.1 GB). They run only when REAL_MODEL=1 and
    // REAL_MODEL_A12 names the file, so the default suite does not depend on a local model.
    internal static class RealModelTests
    {
        public static void RunAll()
        {
            string? file = Environment.GetEnvironmentVariable("REAL_MODEL_A12");
            if (Environment.GetEnvironmentVariable("REAL_MODEL") != "1" || string.IsNullOrWhiteSpace(file))
            {
                Console.WriteLine("SKIP real-model tests (set REAL_MODEL=1 and REAL_MODEL_A12=<model.a12>)");
                return;
            }
            // One load shared by both tests: the converted model is about 4 GB, so a second copy would not fit.
            Run("Real model: converted file loads with its checksum and provenance", () => LoadsWithProvenance(Shared(file!)));
            Run("Real model: bounded RC cycle runs end to end under the output gate", () => RcRunsEndToEnd(Shared(file!)));
        }

        private static WeightModel? shared;

        private static WeightModel Shared(string file) => shared ??= WeightFile.Read(file);

        private static void LoadsWithProvenance(WeightModel m)
        {
            Assert(m.Weights.Config.Vocab == 200064 && m.Weights.Config.Layers == 32, "Phi-4-mini shape");
            Assert(m.Source.Sha256 == "58f7fb0c1ba81a477d2dea7f7f0aeb45ca914837558d9dfa48212688e553b90b", "source GGUF hash recorded");
            Assert(m.Source.License == "MIT", "license recorded");
            Assert(m.Vocab.Merges.Count == 199742, "merges stored");
        }

        private static void RcRunsEndToEnd(WeightModel m)
        {
            var tokenizer = new ByteLevelTokenizer(m.Vocab);
            var decoder = new ProgressModel(new OPEN_LRD.Reasoning.Inference.Decoder(m.Weights));
            OutputGate gate = LoadRepoGate();
            bool fullBudget = Environment.GetEnvironmentVariable("REAL_MODEL_RC_FULL") == "1";
            int maxTurns = fullBudget ? 2 : 1;
            int reasoningLimit = fullBudget ? 256 : 16;
            int summaryLimit = fullBudget ? 128 : 8;
            Console.WriteLine($"  RC budget: turns={maxTurns}, reasoning={reasoningLimit}, summary={summaryLimit}, full={fullBudget}");
            var config = new RcConfig(maxTurns, reasoningLimit, summaryLimit, endOfTurnToken: null, temperature: 0.7, topP: 0.8);
            var rc = new RcDecoder(decoder, tokenizer, config, RcPrompts.Paper, gate);
            RcOutcome outcome = rc.Run("What is 17 * 23? Think step by step.", seed: 1);

            var turns = outcome.Session.Turns;
            Assert(turns.Count >= 2 && turns[0].Kind == RcTurnKind.Reasoning && turns[1].Kind == RcTurnKind.Summary,
                "a reasoning turn and its summary turn ran");
            Assert(turns.All(t => t.CompletionTokens > 0), "every turn generated tokens");
            Assert(turns.Any(t => t.Text.Length > 0), "turns produced text");
            Console.WriteLine($"  turns: {turns.Count}; kinds: {string.Join(", ", turns.Select(t => t.Kind))}; answer: {outcome.Answer ?? "(none)"}");
            string first = turns[0].Text;
            Console.WriteLine("  first reasoning turn (start): " + first.Substring(0, Math.Min(240, first.Length)).Replace("\n", " / "));
        }

        // Loads the repository's output gate config, verified against its own SHA-256 (fail closed if missing).
        private static OutputGate LoadRepoGate()
        {
            string? dir = Directory.GetCurrentDirectory();
            string? path = null;
            while (dir is not null && path is null)
            {
                string candidate = Path.Combine(dir, "OPEN-LRD", "Config", "output-gate.json");
                if (File.Exists(candidate)) path = candidate;
                dir = Path.GetDirectoryName(dir);
            }
            if (path is null) throw new FileNotFoundException("OPEN-LRD/Config/output-gate.json not found above the working directory.");
            byte[] bytes = File.ReadAllBytes(path);
            return OutputGate.Create(OutputGateConfig.Load(bytes, Convert.ToHexString(SHA256.HashData(bytes))));
        }

        private sealed class ProgressModel : ILocalModel
        {
            private readonly OPEN_LRD.Reasoning.Inference.Decoder inner;
            private readonly Stopwatch elapsed = Stopwatch.StartNew();
            private int pass;

            public ProgressModel(OPEN_LRD.Reasoning.Inference.Decoder inner) => this.inner = inner;
            public int VocabSize => inner.VocabSize;
            public int MaxContext => inner.MaxContext;
            public int Length => inner.Length;

            public void Reset()
            {
                inner.Reset();
                pass++;
                Console.WriteLine($"  RC pass {pass} started at {elapsed.Elapsed:mm\\:ss}");
            }

            public float[] Forward(int token, int position)
            {
                float[] logits = inner.Forward(token, position);
                if (position == 0 || position % 64 == 0)
                    Console.WriteLine($"    pass {pass}, position {position}, elapsed {elapsed.Elapsed:mm\\:ss}");
                return logits;
            }
        }
    }
}
