using System;
using System.IO;
using System.Linq;
using OPEN_LRD.Foundations;
using OPEN_LRD.PhysicsSim;
using OPEN_LRD.PhysicsSim.Bridge;
using OPEN_LRD.PhysicsSim.Output;
using OPEN_LRD.Skills;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    // Tests for the model-facing skills: SymbolicSkills (string expressions) and SimSkills (fixed output root).
    internal static class SkillsIntegrationTests
    {
        public static void RunAll()
        {
            Run("Symbolic skills: dispatched string round trips", TestSymbolicRoundTrips);
            Run("Symbolic skills: invalid input is refused", TestSymbolicRefusals);
            Run("Symbolic skills: parser limits apply", TestSymbolicLimits);
            Run("Symbolic skills: new functions are in the dispatcher registry", TestRegistry);
            Run("Sim skills: config must load before use", TestSimNotLoaded);
            Run("Sim skills: config file names are plain and fixed-directory only", TestSimConfigNames);
            Run("Sim skills: run and summary inside the fixed output root", TestSimRunAndSummary);
            Run("Sim skills: graph configs are refused through the tool path", TestSimSkillsGraphLaw);
            Run("Sim skills: custom law labels are refused with a clear error", TestSimCustomLawRejected);
            Run("Sim skills: all PhysicsSim modules run through the tool path (graphlattice with noise, emergence, rewiring)", TestSimGraphLatticeThroughToolPath);
            Run("Sim skills: result paths cannot escape the output root", TestSimPathContainment);
            Run("Sim skills: sim-skills.json validation fails closed", TestSimConfigValidation);
        }

        private static void TestSymbolicRoundTrips()
        {
            AssertEqual(double.Parse(MathFunctionDispatcher.Dispatch<string>("SymbolicSkills.EvaluateAt", "x^2+1", "x", 3.0)), 10.0, "evaluate x^2+1 at 3");
            string d = MathFunctionDispatcher.Dispatch<string>("SymbolicSkills.Differentiate", "x^3+2*x", "x", 1);
            Assert(d.Contains("x ^ 2") || d.Contains("x^2") || d.Contains("x * x"), $"derivative of x^3+2x should contain the x^2 term, got {d}");
            string coeffs = MathFunctionDispatcher.Dispatch<string>("SymbolicSkills.PolynomialCoefficients", "x^2+3*x+2", "x");
            Assert(coeffs == "2,3,1", $"coefficients should be 2,3,1, got {coeffs}");
            string integral = MathFunctionDispatcher.Dispatch<string>("SymbolicSkills.Integrate", "2*x", "x");
            Assert(integral.Contains("x ^ 2") || integral.Contains("x^2") || integral.Contains("x * x"), $"integral of 2x should contain x^2, got {integral}");
            string sub = MathFunctionDispatcher.Dispatch<string>("SymbolicSkills.Substitute", "x+y", "x", 2.0);
            Assert(sub.Contains("y"), $"substitution should leave y, got {sub}");
        }

        private static void TestSymbolicRefusals()
        {
            AssertThrows<ArgumentException>(() => SymbolicSkills.Differentiate("x", "1bad", 1), "bad identifier refused");
            AssertThrows<ArgumentOutOfRangeException>(() => SymbolicSkills.Differentiate("x", "x", 0), "order 0 refused");
            AssertThrows<ArgumentOutOfRangeException>(() => SymbolicSkills.Differentiate("x", "x", SymbolicSkills.MaximumDerivativeOrder + 1), "order over cap refused");
            AssertThrows<ArgumentOutOfRangeException>(() => SymbolicSkills.EvaluateAt("x", "x", double.NaN), "NaN value refused");
            AssertThrows<FormatException>(() => SymbolicSkills.Simplify("x +* 2"), "malformed expression refused");
            AssertThrows<ArgumentNullException>(() => SymbolicSkills.Simplify(null!), "null expression refused");
        }

        private static void TestSymbolicLimits()
        {
            string huge = new string('x', 20_000);
            AssertThrows<Exception>(() => SymbolicSkills.Simplify(huge), "input over the length cap refused");
        }

        private static void TestRegistry()
        {
            var names = MathFunctionDispatcher.GetFunctionCapabilities().Select(c => c.FunctionKey).ToList();
            foreach (string key in new[] { "SymbolicSkills.Simplify", "SymbolicSkills.Differentiate", "SymbolicSkills.Integrate",
                         "SymbolicSkills.EvaluateAt", "SymbolicSkills.PolynomialCoefficients", "SimSkills.RunSimulation", "SimSkills.ReadResultSummary" })
                Assert(names.Contains(key), $"{key} should be registered");
            Assert(!names.Any(n => n.StartsWith("SimSkills.Load", StringComparison.Ordinal)), "SimSkills.Load must not be dispatchable");
        }

        private static string TempRoot()
        {
            string d = Path.Combine(Path.GetTempPath(), "simskills-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        private static void WriteSimSkillsConfig(string baseDir, string outputRoot, int maxRows = 20)
        {
            File.WriteAllText(Path.Combine(baseDir, "sim-skills.json"),
                "{\"version\":1,\"outputRoot\":\"" + outputRoot + "\",\"maxSummaryRows\":" + maxRows + "}");
        }

        private static void TestSimNotLoaded()
        {
            SimSkills.Reset();
            AssertThrows<InvalidOperationException>(() => SimSkills.ReadResultSummary("a.csv"), "summary before Load refused");
            AssertThrows<InvalidOperationException>(() => SimSkills.RunSimulation("a.json"), "run before Load refused");
        }

        private static void TestSimConfigNames()
        {
            string b = TempRoot();
            try
            {
                WriteSimSkillsConfig(b, "out");
                SimSkills.Load(b);
                AssertThrows<ArgumentException>(() => SimSkills.RunSimulation("../escape.json"), "path traversal name refused");
                AssertThrows<ArgumentException>(() => SimSkills.RunSimulation("/abs/x.json"), "absolute name refused");
                AssertThrows<ArgumentException>(() => SimSkills.RunSimulation("run.txt"), "non-json refused");
                AssertThrows<FileNotFoundException>(() => SimSkills.RunSimulation("missing.json"), "missing config refused");
            }
            finally { SimSkills.Reset(); Directory.Delete(b, true); }
        }

        private static void TestSimRunAndSummary()
        {
            string b = TempRoot();
            try
            {
                WriteSimSkillsConfig(b, "out", 4);
                SimSkills.Load(b);
                // Summary of a hand-written CSV inside the root.
                string outDir = Path.Combine(b, "out");
                Directory.CreateDirectory(outDir);
                string csv = Path.Combine(outDir, "table.csv");
                var rows = Enumerable.Range(0, 10).Select(i => new[] { (double)i, i * 2.0 }).ToList();
                SimResultFile.WriteCsv(csv, new SimResultTable(new[] { "t", "v" }, rows));
                string summary = SimSkills.ReadResultSummary("table.csv");
                Assert(summary.Contains("rows: 10"), "summary reports row count");
                Assert(summary.Contains("v: min 0, max 18"), "summary reports column min and max");
                int shown = summary.Split('\n').Count(l => l.StartsWith("0,") || l.StartsWith("1,") || l.StartsWith("2,") || l.StartsWith("3,") || l.StartsWith("4,") || l.StartsWith("5,") || l.StartsWith("6,") || l.StartsWith("7,") || l.StartsWith("8,") || l.StartsWith("9,"));
                Assert(shown <= 4, $"summary shows at most maxSummaryRows (4) rows, showed {shown}");
            }
            finally { SimSkills.Reset(); Directory.Delete(b, true); }
        }

        private static void TestSimSkillsGraphLaw()
        {
            string b = TempRoot();
            string configDirectory = Path.Combine(AppContext.BaseDirectory, "sim-configs");
            Directory.CreateDirectory(configDirectory);
            string configName = "graphlaw-" + Guid.NewGuid().ToString("N") + ".json";
            string configPath = Path.Combine(configDirectory, configName);
            const string lawText = "-m1*m2/r^2\n-m1*m2/r";
            LRD_Core core = LRD_Core.Instance;
            try
            {
                WriteSimSkillsConfig(b, "out");
                SimSkills.Load(b);

                string json = """
                    {
                      "module": "nbody",
                      "dimensions": 2,
                      "dt": 0.01,
                      "steps": 5,
                      "seed": 7,
                      "outputDir": "results",
                      "graphDir": "graph",
                      "runName": "skillrun",
                      "format": "csv",
                      "diagnosticsEvery": 5,
                      "laws": { "pairForce": "skill-law" },
                      "particles": [
                        { "mass": 1.0, "position": [1.0, 0.0], "velocity": [0.0, 0.5] },
                        { "mass": 1.0, "position": [-1.0, 0.0], "velocity": [0.0, -0.5] }
                      ]
                    }
                    """;
                File.WriteAllText(configPath, json);

                core.ResetCore();
                core.InitializeCore();
                SimGraphBridge.RegisterLaw(core, "skill-law", lawText);
                core.StreamTrustedDictionariesToDisk(Path.Combine(b, "out", "graph"));
                core.ResetCore();
                core.InitializeCore();
                Guid sentinel = Guid.NewGuid();
                Assert(core.AddTrustedSense(new SenseBox(sentinel)), "The host sentinel sense should be trusted.");

                // R-17: a model tool call must never reset or write the host graph, so graph configs are refused.
                AssertThrows<OPEN_LRD.PhysicsSim.Headless.SimConfigException>(
                    () => SimSkills.RunSimulation(configName),
                    "A graphDir config must be refused through the tool path.");
                Assert(core.GetTrustedSenseBox(sentinel) != null,
                    "The host core must be unchanged after a refused graph tool call.");
                Assert(!File.Exists(Path.Combine(b, "out", "results", "skillrun.csv")),
                    "A refused graph tool call must not write a result file.");
                Assert(SimGraphBridge.FindLawText(core, "skill-law") == null,
                    "The host core must not load the graph store.");
            }
            finally
            {
                SimSkills.Reset();
                core.ResetCore();
                if (File.Exists(configPath)) File.Delete(configPath);
                Directory.Delete(b, true);
            }
        }

        private static void TestSimCustomLawRejected()
        {
            string b = TempRoot();
            string configDirectory = Path.Combine(AppContext.BaseDirectory, "sim-configs");
            Directory.CreateDirectory(configDirectory);
            string configName = "customlaw-" + Guid.NewGuid().ToString("N") + ".json";
            string configPath = Path.Combine(configDirectory, configName);
            const string template = """
                {
                  "module": "nbody",
                  "dimensions": 2,
                  "dt": 0.01,
                  "steps": 5,
                  "seed": 7,
                  "outputDir": "results",
                  "runName": "customrun",
                  "format": "csv",
                  "diagnosticsEvery": 5,
                  "laws": { "pairForce": "LAW" },
                  "particles": [
                    { "mass": 1.0, "position": [1.0, 0.0], "velocity": [0.0, 0.5] },
                    { "mass": 1.0, "position": [-1.0, 0.0], "velocity": [0.0, -0.5] }
                  ]
                }
                """;
            try
            {
                WriteSimSkillsConfig(b, "out");
                SimSkills.Load(b);

                File.WriteAllText(configPath, template.Replace("LAW", "custom-law", StringComparison.Ordinal));
                Program.AssertThrows<OPEN_LRD.PhysicsSim.Headless.SimConfigException>(
                    () => SimSkills.RunSimulation(configName),
                    "A custom law label must be refused through the skill path with a clear error.");
                Program.Assert(!File.Exists(Path.Combine(b, "out", "results", "customrun.csv")),
                    "A refused custom-law skill run must not write a result file.");

                // Built-in laws still run through the same skill path.
                File.WriteAllText(configPath, template.Replace("LAW", "Newtonian gravity", StringComparison.Ordinal));
                string relative = SimSkills.RunSimulation(configName);
                Program.Assert(File.Exists(Path.Combine(b, "out", relative)),
                    "A built-in law should still run through the skill path.");
            }
            finally
            {
                SimSkills.Reset();
                if (File.Exists(configPath)) File.Delete(configPath);
                Directory.Delete(b, true);
            }
        }

        private static void TestSimGraphLatticeThroughToolPath()
        {
            string b = TempRoot();
            string configDirectory = Path.Combine(AppContext.BaseDirectory, "sim-configs");
            Directory.CreateDirectory(configDirectory);
            string configName = "graphlattice-" + Guid.NewGuid().ToString("N") + ".json";
            string configPath = Path.Combine(configDirectory, configName);
            const string template = """
                {
                  "module": "graphlattice",
                  "dimensions": 2,
                  "dt": 0.05,
                  "steps": 6,
                  "seed": 91,
                  "outputDir": "results",
                  "runName": "glskill",
                  "format": "csv",
                  "diagnosticsEvery": 1,
                  "laws": { "wave": "linear", "routingCost": "load-compressed" },
                  "topology": { "kind": "square", "rows": 3, "columns": 3 },
                  "lattice": { "initialAmplitude": 0.04, "rewiring": { "every": 2, "addPerPass": 1, "maxAddedEdges": 2 } },
                  "noise": { "nodeState": { "mode": "initial+perStep", "amplitude": 0.05 } },
                  "emergence": { "profile": "noise-mesh-emergence" }
                }
                """;
            try
            {
                WriteSimSkillsConfig(b, "out");
                SimSkills.Load(b);
                File.WriteAllText(configPath, template);

                string relative = SimSkills.RunSimulation(configName);
                Assert(!string.IsNullOrEmpty(relative) && !Path.IsPathRooted(relative), "Tool path returns a relative result path.");
                string resultFile = Path.Combine(b, "out", relative.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(resultFile), "Graphlattice result file written through the tool path.");
                string metaPath = Path.Combine(Path.GetDirectoryName(resultFile)!, "glskill.meta.json");
                Assert(File.Exists(metaPath), "Graphlattice metadata sidecar written.");
                string meta = File.ReadAllText(metaPath);
                Assert(meta.Contains("\"emergence\"", StringComparison.Ordinal), "Metadata carries emergence section.");
                Assert(meta.Contains("\"rewiring\"", StringComparison.Ordinal), "Metadata carries rewiring section.");
                Assert(meta.Contains("\"noise\"", StringComparison.Ordinal), "Metadata carries noise section.");
                string summary = SimSkills.ReadResultSummary(relative);
                Assert(summary.Contains("rows: 7", StringComparison.Ordinal), $"Summary reports 7 diagnostics rows: {summary}");
                Assert(summary.Contains("totalLoad", StringComparison.Ordinal), "Summary lists graphlattice columns.");

                // A graphlattice config that writes to the host graph is still refused (R-17 unchanged).
                File.WriteAllText(configPath, template.Replace("\"outputDir\": \"results\",", "\"outputDir\": \"results\", \"graphDir\": \"graph\",", StringComparison.Ordinal));
                AssertThrows<OPEN_LRD.PhysicsSim.Headless.SimConfigException>(
                    () => SimSkills.RunSimulation(configName),
                    "A graphDir graphlattice config must still be refused through the tool path.");
            }
            finally
            {
                SimSkills.Reset();
                if (File.Exists(configPath)) File.Delete(configPath);
                Directory.Delete(b, true);
            }
        }

        private static void TestSimPathContainment()
        {
            string b = TempRoot();
            try
            {
                WriteSimSkillsConfig(b, "out");
                SimSkills.Load(b);
                AssertThrows<ArgumentException>(() => SimSkills.ReadResultSummary("../secret.csv"), "dotdot escape refused");
                AssertThrows<ArgumentException>(() => SimSkills.ReadResultSummary(Path.Combine(b, "x.csv")), "absolute result path refused");
                AssertThrows<FileNotFoundException>(() => SimSkills.ReadResultSummary("nothing.csv"), "missing result refused");
            }
            finally { SimSkills.Reset(); Directory.Delete(b, true); }
        }

        private static void TestSimConfigValidation()
        {
            string b = TempRoot();
            try
            {
                string path = Path.Combine(b, "sim-skills.json");
                File.WriteAllText(path, "{\"version\":2,\"outputRoot\":\"out\",\"maxSummaryRows\":5}");
                AssertThrows<InvalidDataException>(() => SimSkills.Load(b), "wrong version refused");
                File.WriteAllText(path, "{\"version\":1,\"outputRoot\":\"../out\",\"maxSummaryRows\":5}");
                AssertThrows<InvalidDataException>(() => SimSkills.Load(b), "dotdot outputRoot refused");
                File.WriteAllText(path, "{\"version\":1,\"outputRoot\":\"out\",\"maxSummaryRows\":0}");
                AssertThrows<InvalidDataException>(() => SimSkills.Load(b), "zero maxSummaryRows refused");
                File.WriteAllText(path, "{\"version\":1,\"outputRoot\":\"out\",\"maxSummaryRows\":5}");
                SimSkills.Load(b);   // valid file loads
                SimSkills.Reset();
            }
            finally { SimSkills.Reset(); Directory.Delete(b, true); }
        }
    }
}
