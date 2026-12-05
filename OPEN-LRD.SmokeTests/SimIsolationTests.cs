using System;
using System.IO;
using OPEN_LRD.Foundations;
using OPEN_LRD.PhysicsSim.Bridge;
using OPEN_LRD.PhysicsSim.Headless;
using OPEN_LRD.Reasoning;

namespace OPEN_LRD.SmokeTests
{
    // R-17: graph-backed simulation must never reset or mutate the process-wide LRD_Core.Instance.
    internal static class SimIsolationTests
    {
        private const string LawText = "-m1*m2/r^2\n-m1*m2/r";

        internal static void RunAll()
        {
            Program.Run("Sim isolation: headless graph run leaves host nodes, sessions, and gate unchanged", HeadlessRunDoesNotTouchHost());
            Program.Run("Sim isolation: CLI --sim graph run completes without touching the host core", CliGraphRunIsIsolated());
        }

        private static Action HeadlessRunDoesNotTouchHost()
        {
            return () =>
            {
                string directory = UniqueTempDirectory("open-lrd-sim-isolation");
                LRD_Core core = LRD_Core.Instance;
                try
                {
                    Guid sentinelSense = SeedHostCoreAndGraph(core, directory);
                    Guid sessionId = Guid.NewGuid();
                    Program.Assert(core.AddRcSession(new RcSession(sessionId, new[]
                    {
                        new RcTurn(Guid.NewGuid(), RcTurnKind.Reasoning, "host turn", 1, 1, "boxed", null)
                    })), "The host fixture should add an RC session.");
                    int nodesBefore = core.BuildTrustedKnowledgeGraphSnapshot().Nodes.Count;
                    bool gateBefore = core.OutputGateLoaded;

                    SimRunResult result = SimGraphBridge.RunWithGraph(SimConfig.Parse(GraphConfig("iso-headless")), directory);

                    Program.Assert(result.RowCount > 0, "The isolated graph run should still write rows.");
                    Program.Assert(File.Exists(result.FilePath), "The isolated graph run should write its result file.");
                    Program.Assert(core.GetTrustedSenseBox(sentinelSense) != null,
                        "The host sentinel sense must survive a headless graph run.");
                    Program.Assert(core.GetRcSession(sessionId) != null,
                        "Host RC sessions must survive a headless graph run.");
                    Program.Assert(core.BuildTrustedKnowledgeGraphSnapshot().Nodes.Count == nodesBefore,
                        "The host node count must be unchanged by a headless graph run.");
                    Program.Assert(core.OutputGateLoaded == gateBefore,
                        "The host output-gate state must be unchanged by a headless graph run.");
                    Program.Assert(SimGraphBridge.FindLawText(core, "iso-law") == null,
                        "The headless run must not load the graph store into the host core.");
                }
                finally
                {
                    core.ResetCore();
                    DeleteIfExists(directory);
                }
            };
        }

        private static Action CliGraphRunIsIsolated()
        {
            return () =>
            {
                string directory = UniqueTempDirectory("open-lrd-sim-cli-isolation");
                LRD_Core core = LRD_Core.Instance;
                try
                {
                    Guid sentinelSense = SeedHostCoreAndGraph(core, directory);
                    int nodesBefore = core.BuildTrustedKnowledgeGraphSnapshot().Nodes.Count;
                    string configPath = Path.Combine(directory, "run.json");
                    File.WriteAllText(configPath, GraphConfig("iso-cli"));

                    using StringWriter stdout = new StringWriter();
                    using StringWriter stderr = new StringWriter();
                    int exit = SimEntry.Run(new[] { SimEntry.SimSwitch, configPath }, directory, stdout, stderr);

                    Program.Assert(exit == 0, $"The CLI graph run should succeed, stderr: {stderr}");
                    Program.Assert(core.GetTrustedSenseBox(sentinelSense) != null,
                        "The CLI graph run must not reset the host core.");
                    Program.Assert(core.BuildTrustedKnowledgeGraphSnapshot().Nodes.Count == nodesBefore,
                        "The CLI graph run must not add nodes to the host core.");
                }
                finally
                {
                    core.ResetCore();
                    DeleteIfExists(directory);
                }
            };
        }

        // Seeds a host core with a sentinel and a persisted graph store containing "iso-law"; returns the sentinel ID.
        private static Guid SeedHostCoreAndGraph(LRD_Core core, string directory)
        {
            core.ResetCore();
            core.InitializeCore();
            SimGraphBridge.RegisterLaw(core, "iso-law", LawText);
            core.StreamTrustedDictionariesToDisk(Path.Combine(directory, "graph"));
            core.ResetCore();
            core.InitializeCore();
            Guid sentinelSense = Guid.NewGuid();
            Program.Assert(core.AddTrustedSense(new SenseBox(sentinelSense)), "The host sentinel sense should be trusted.");
            return sentinelSense;
        }

        private static string GraphConfig(string runName)
        {
            return """
                {
                  "module": "nbody",
                  "dimensions": 2,
                  "dt": 0.01,
                  "steps": 5,
                  "seed": 7,
                  "outputDir": "out",
                  "graphDir": "graph",
                  "runName": "NAME",
                  "format": "csv",
                  "diagnosticsEvery": 5,
                  "laws": { "pairForce": "iso-law" },
                  "particles": [
                    { "mass": 1.0, "position": [1.0, 0.0], "velocity": [0.0, 0.5] },
                    { "mass": 1.0, "position": [-1.0, 0.0], "velocity": [0.0, -0.5] }
                  ]
                }
                """.Replace("NAME", runName, StringComparison.Ordinal);
        }

        private static string UniqueTempDirectory(string prefix)
        {
            return Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N"));
        }

        private static void DeleteIfExists(string directory)
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
