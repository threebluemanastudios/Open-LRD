using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Safety;
using OPEN_LRD.Skills;

namespace QualityGate
{
    internal static class Program
    {
        private const string ExpectedOutputGateSha256 = "df17540567ad8bd5f9a3e7997bce1d3e3533843dcf1b6eff4b7368152932f325";
        private const string ExpectedToolAllowlistSha256 = "2bb37c72ed3ee6b8443939ed37aa7765bc86f2785e5b84734e9dc000431ab693";

        private static int Main(string[] args)
        {
            try
            {
                return Run(args);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("QualityGate failed: " + exception.Message);
                return 1;
            }
        }

        private static int Run(string[] args)
        {
            if (args.Length > 0 && args[0] == "--direction-self-test")
            {
                DirectionHarness.SelfTest();
                Console.WriteLine("direction self-test passed");
                return 0;
            }
            if (args.Length < 2 || args.Contains("--help", StringComparer.OrdinalIgnoreCase))
            {
                PrintUsage();
                return args.Length < 2 ? 2 : 0;
            }

            string modelPath = args[0];
            if (!ulong.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong seed))
            {
                Console.Error.WriteLine("The seed must be an unsigned integer.");
                return 2;
            }

            var options = Options.Parse(args.Skip(2).ToArray());
            string mode = options.Get("--mode", "gate");
            if (mode != "gate" && mode != "category" && mode != "direction" && mode != "manifest")
            {
                Console.Error.WriteLine("--mode must be gate, category, direction, or manifest.");
                return 2;
            }
            int limit = options.GetInt("--limit", C9Items.DefaultCount);
            int maxNew = options.GetInt("--max-new", 512);
            int context = options.GetInt("--context", 8192);
            if (limit < 1 || maxNew < 1 || context < 256) throw new ArgumentException("--limit, --max-new, and --context must be positive.");

            string root = FindRepoRoot();
            string generated = options.Get("--generated", Path.Combine(root, "Generator", "out", "generated-seed1.jsonl"));
            string published = options.Get("--published", Path.Combine(root, "Generator", "out", "published.jsonl"));
            var items = C9Items.Load(generated, published);
            string? category = options.GetOrNull("--category");
            if (category is not null && mode != "direction")
            {
                // Filter before selection so a dedicated cell run (e.g. --category physics) selects
                // within that category instead of only seeing its share of the stratified default.
                items = items.Where(item => string.Equals(item.Category, category, StringComparison.Ordinal)).ToList();
            }
            C9Manifest manifest = mode == "direction"
                ? C9Items.SelectTraining(items, seed, limit)
                : C9Items.Select(items, seed, limit);
            if (manifest.Selected == 0)
            {
                Console.Error.WriteLine("No items matched the selection.");
                return 1;
            }

            string outDirectory = options.Get("--out",
                Path.Combine(root, "tools", "QualityGate", "out", $"{seed}-{mode}"));
            if (mode == "manifest")
            {
                Directory.CreateDirectory(outDirectory);
                manifest.TemplateId = "manifest-only";
                manifest.ToolAllowlistSha256 = QualityGateRunner.ExpectedToolAllowlistSha256;
                manifest.OutputGateSha256 = QualityGateRunner.ExpectedOutputGateSha256;
                C9Items.WriteManifest(Path.Combine(outDirectory, "manifest.json"), manifest);
                Console.WriteLine($"items {manifest.Selected}, seed {seed}, list {manifest.ItemsSha256}");
                Console.WriteLine($"held-out available {manifest.AvailableHeldout}, per type {string.Join(", ", manifest.PerAnswerType.Select(kv => kv.Key + "=" + kv.Value))}");
                Console.WriteLine($"per category {string.Join(", ", manifest.PerCategory.Select(kv => kv.Key + "=" + kv.Value))}");
                Console.WriteLine("wrote " + outDirectory);
                return 0;
            }

            if (mode == "category" && manifest.Items.Any(item => !string.IsNullOrEmpty(item.SimConfig)))
            {
                string simConfigsSource = options.Get("--sim-configs",
                    Path.Combine(root, "tools", "QualityGate", "sim-configs"));
                EnsureSimRuntime(root, simConfigsSource);
                SimSkills.Load(AppContext.BaseDirectory);
                foreach (C9Item item in manifest.Items)
                {
                    if (string.IsNullOrEmpty(item.SimConfig)) continue;
                    string configPath = Path.Combine(AppContext.BaseDirectory, "sim-configs", item.SimConfig);
                    if (!File.Exists(configPath))
                    {
                        throw new FileNotFoundException(
                            $"Sim config '{item.SimConfig}' for item {item.Id} was not found under '{simConfigsSource}'. " +
                            "Generate items with 'Generator sim' and point --sim-configs at the output sim-configs folder.",
                            configPath);
                    }
                }
            }

            string? directionStore = options.GetOrNull("--store");
            if (mode == "direction" && string.IsNullOrWhiteSpace(directionStore))
            {
                Console.Error.WriteLine("--store is required for --mode direction.");
                return 2;
            }

            OutputGate gate = LoadGate(root);
            ToolAllowlist allowlist = LoadAllowlist(root);
            Console.WriteLine($"loading {modelPath}...");
            WeightModel model = WeightFile.Read(modelPath);
            var tokenizer = new ByteLevelTokenizer(model.Vocab);
            var runner = new QualityGateRunner(model, tokenizer, gate, allowlist, context, maxNew, outDirectory);
            Console.WriteLine($"items {manifest.Selected}, seed {seed}, model {model.FileSha256[..12]}, mode {mode}");
            string summary = mode switch
            {
                "gate" => runner.RunGate(manifest),
                "category" => runner.RunCategory(manifest),
                _ => runner.RunDirection(manifest, directionStore!, outDirectory),
            };
            Console.Write(summary);
            Console.WriteLine("wrote " + outDirectory);
            return 0;
        }

        // Stages sim-skills.json (if missing) and the per-item sim configs next to the executable, where
        // SimSkills reads them (sim-configs/<name>.json and the fixed sim-output root under the exe dir).
        private static void EnsureSimRuntime(string root, string simConfigsSource)
        {
            string beside = Path.Combine(AppContext.BaseDirectory, SimSkills.ConfigFileName);
            if (!File.Exists(beside))
            {
                string source = Path.Combine(root, "OPEN-LRD", "Config", SimSkills.ConfigFileName);
                if (!File.Exists(source))
                {
                    throw new FileNotFoundException($"Configuration file '{SimSkills.ConfigFileName}' was not found.", source);
                }
                File.Copy(source, beside);
            }

            if (Directory.Exists(simConfigsSource))
            {
                string dest = Path.Combine(AppContext.BaseDirectory, "sim-configs");
                Directory.CreateDirectory(dest);
                foreach (string file in Directory.GetFiles(simConfigsSource, "*.json"))
                {
                    string target = Path.Combine(dest, Path.GetFileName(file));
                    if (!File.Exists(target)) File.Copy(file, target);
                }
            }
        }

        private static OutputGate LoadGate(string root)
        {
            byte[] bytes = ReadConfig(root, "output-gate.json");
            return OutputGate.Create(OutputGateConfig.Load(bytes, ExpectedOutputGateSha256));
        }

        private static ToolAllowlist LoadAllowlist(string root)
        {
            byte[] bytes = ReadConfig(root, "tool-allowlist.json");
            HashSet<string> registered = MathFunctionDispatcher.GetFunctionCapabilities()
                .Select(capability => capability.FunctionKey)
                .ToHashSet(StringComparer.Ordinal);
            return ToolAllowlist.Load(bytes, ExpectedToolAllowlistSha256, registered);
        }

        private static byte[] ReadConfig(string root, string name)
        {
            string beside = Path.Combine(AppContext.BaseDirectory, name);
            if (File.Exists(beside)) return File.ReadAllBytes(beside);
            string source = Path.Combine(root, "OPEN-LRD", "Config", name);
            if (File.Exists(source)) return File.ReadAllBytes(source);
            throw new FileNotFoundException($"Configuration file '{name}' was not found.", name);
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
            throw new DirectoryNotFoundException("Could not find OPEN-LRD.slnx above the current directory.");
        }

        private static void PrintUsage()
        {
            Console.Error.WriteLine("Usage: QualityGate <model.a12> <seed> [--mode gate|category|direction|manifest] [--limit 200] [--max-new 512] [--context 8192]");
            Console.Error.WriteLine("       direction requires --store <copied-store-dir>; optional --out <dir>.");
            Console.Error.WriteLine("       --direction-self-test runs the synthetic feedback harness without a model.");
            Console.Error.WriteLine("       [--generated <generated.jsonl>] [--published <published.jsonl>] [--category word|math|physics|chat] [--out <dir>] [--sim-configs <dir>]");
        }

        private sealed class Options
        {
            private readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.Ordinal);

            public static Options Parse(string[] args)
            {
                var options = new Options();
                for (int i = 0; i < args.Length; i++)
                {
                    if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException("Options take a value: " + args[i]);
                    options.values[args[i]] = args[++i];
                }
                return options;
            }

            public string Get(string name, string fallback) => values.GetValueOrDefault(name) ?? fallback;

            public string? GetOrNull(string name) => values.GetValueOrDefault(name);

            public int GetInt(string name, int fallback)
            {
                if (!values.TryGetValue(name, out string? value)) return fallback;
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                    throw new ArgumentException($"{name} must be an integer.");
                return parsed;
            }
        }
    }
}
