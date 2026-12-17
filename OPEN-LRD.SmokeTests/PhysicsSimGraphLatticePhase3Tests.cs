using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OPEN_LRD.PhysicsSim;
using OPEN_LRD.PhysicsSim.Headless;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PhysicsSimGraphLatticePhase3Tests
    {
        public static void RunAll()
        {
            Run("Poisson-disc topology is blue-noise, deterministic, connected, and configurable", TestPoissonDiscTopology);
            Run("Graph lattice analysis computes harmonic fit, temporal spectrum, and metric aggregation", TestAnalysisHelpers);
            Run("Soliton preset runs ring, chain, and square geometries deterministically", TestSolitonExperiment);
            Run("Geodesic-bending preset reports deflection, stability, and deterministic hashes", TestGeodesicExperiment);
            Run("Interferometer preset reports detectors and responds to blocking, phase, and shortcut", TestInterferometerExperiment);
            Run("D=4 two-packet collision preset records deterministic numeric outcomes", TestTwoPacketCollision);
            Run("Experiment RunPreset dispatch works for every named preset", TestRunPresetDispatch);
            Run("Sweep runner expands list/range axes, writes summary rows, and validates config", TestSweepRunner);
        }

        private static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "lrd-gl3-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void Cleanup(string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        private static void AssertArrayEqual(double[] a, double[] b, string label, double tol = 0.0)
        {
            Assert(a.Length == b.Length, label + " length");
            for (int i = 0; i < a.Length; i++)
            {
                if (tol == 0.0) Assert(a[i] == b[i], $"{label}[{i}] differs: {a[i]} vs {b[i]}");
                else AssertEqual(a[i], b[i], $"{label}[{i}]", tol);
            }
        }

        private static void TestPoissonDiscTopology()
        {
            GraphLatticeTopology a = GraphLatticeTopology.PoissonDisc(48, 0.15, 7, 2, true);
            GraphLatticeTopology b = GraphLatticeTopology.PoissonDisc(48, 0.15, 7, 2, true);
            Assert(a.NodeCount == 48, "Poisson-disc node count.");
            Assert(a.EdgeCount > 0, "Poisson-disc graph has edges.");
            Assert(a.HasLayoutPositions && a.LayoutDimension == 2, "Poisson-disc stores 2D layout positions.");
            for (int node = 0; node < 48; node++)
            {
                VecN pa = a.GetLayoutPosition(node), pb = b.GetLayoutPosition(node);
                Assert(pa[0] == pb[0] && pa[1] == pb[1], $"Position {node} is deterministic.");
            }
            Assert(a.EdgeCount == b.EdgeCount, "Same seed edge count.");
            for (int e = 0; e < a.EdgeCount; e++)
                Assert(a.EdgeA[e] == b.EdgeA[e] && a.EdgeB[e] == b.EdgeB[e], $"Edge {e} deterministic.");
            for (int i = 0; i < 48; i++)
            {
                VecN pi = a.GetLayoutPosition(i);
                for (int j = i + 1; j < 48; j++)
                {
                    VecN pj = a.GetLayoutPosition(j);
                    double dx = pi[0] - pj[0], dy = pi[1] - pj[1];
                    double distance = Math.Sqrt(dx * dx + dy * dy);
                    Assert(distance >= 0.15 * (1.0 - 1e-9), $"Poisson-disc spacing violated between {i} and {j}: {distance}.");
                }
            }
            bool[] visited = new bool[48];
            Queue<int> queue = new Queue<int>();
            visited[0] = true;
            queue.Enqueue(0);
            int reached = 1;
            while (queue.Count > 0)
            {
                int u = queue.Dequeue();
                foreach (int v in a.GetNeighbors(u))
                {
                    if (visited[v]) continue;
                    visited[v] = true;
                    reached++;
                    queue.Enqueue(v);
                }
            }
            Assert(reached == 48, $"Poisson-disc graph should be connected, reached {reached}.");
            GraphLatticeTopology otherSeed = GraphLatticeTopology.PoissonDisc(48, 0.15, 8, 2, true);
            bool seedDiffers = a.EdgeCount != otherSeed.EdgeCount;
            for (int e = 0; e < Math.Min(a.EdgeCount, otherSeed.EdgeCount) && !seedDiffers; e++)
                if (a.EdgeA[e] != otherSeed.EdgeA[e] || a.EdgeB[e] != otherSeed.EdgeB[e]) seedDiffers = true;
            Assert(seedDiffers, "Different seed changes the topology.");
            GraphLatticeTopology threeD = GraphLatticeTopology.PoissonDisc(20, 0.3, 3, 3, true);
            Assert(threeD.LayoutDimension == 3, "3D Poisson-disc layout dimension.");
            Assert(threeD.EdgeCount > 0, "3D Poisson-disc graph has edges.");

            string config = """
                {
                  "module": "graphlattice",
                  "dimensions": 2,
                  "dt": 0.05,
                  "steps": 2,
                  "seed": 9,
                  "outputDir": "out",
                  "runName": "pd",
                  "format": "csv",
                  "diagnosticsEvery": 1,
                  "laws": { "wave": "linear", "routingCost": "static" },
                  "topology": {
                    "kind": "poisson-disc", "nodes": 16, "radius": 0.2,
                    "layoutDimensions": 2, "connectionRadius": 0.35
                  }
                }
                """;
            SimConfig parsed = SimConfig.Parse(config);
            Assert(parsed.GraphLattice!.Topology.HasLayoutPositions && parsed.GraphLattice.Topology.NodeCount == 16, "Poisson-disc config parsed.");
            string badDims = config.Replace("\"layoutDimensions\": 2", "\"layoutDimensions\": 4", StringComparison.Ordinal);
            AssertThrows<SimConfigException>(() => SimConfig.Parse(badDims), "Poisson-disc rejects unsupported layout dimension.");
            string badRadius = config.Replace("\"connectionRadius\": 0.35", "\"connectionRadius\": -1", StringComparison.Ordinal);
            AssertThrows<SimConfigException>(() => SimConfig.Parse(badRadius), "Poisson-disc rejects non-positive connection radius.");
        }

        private static void TestAnalysisHelpers()
        {
            const int n = 16;
            double[] cosine = new double[n];
            double[] constant = new double[n];
            for (int i = 0; i < n; i++)
            {
                cosine[i] = Math.Cos(2.0 * Math.PI * 3 * i / n);
                constant[i] = 4.0;
            }
            double fit = GraphLatticeAnalysis.ComputeEigenmodeFit(cosine);
            Assert(fit > 0.999999, $"Pure cosine eigenmode fit should be 1, got {fit}.");
            Assert(GraphLatticeAnalysis.ComputeEigenmodeFit(constant) == 0.0, "Constant field has zero nonzero-mode power.");

            List<GraphLatticeDiagnostics> diagnostics = new List<GraphLatticeDiagnostics>();
            for (int step = 0; step <= 8; step++)
            {
                double time = step * 0.1;
                double overflow = step == 3 ? 0.25 : 0.0;
                double conservationError = 1e-13;
                diagnostics.Add(new GraphLatticeDiagnostics(step, time, 1.0, 2.0 + step, conservationError, step == 0 ? 0.8 : 0.5, 4,
                    overflow, step == 3 ? 0.25 : 0.0, overflow));
            }
            GraphLatticeRunMetrics metrics = GraphLatticeAnalysis.FromDiagnostics(diagnostics, 0.1);
            AssertEqual(metrics.CumulativeOverflowVolume, 0.25, "Cumulative overflow sum", 1e-15);
            Assert(metrics.MaxAbsoluteOverflowResidual == 0.25, "Max overflow residual.");
            Assert(metrics.MaxConservationResidual <= 1e-12, "Conservation residual matches reported overflow residual.");
            Assert(metrics.ClusterLifetime > 0.0 && metrics.ClusterLifetime <= 0.8 + 1e-12, "Cluster lifetime tracks half initial peak.");
            AssertEqual(GraphLatticeAnalysis.ComputeStabilityOverlap(new[] { 1.0, 0.0 }, new[] { 2.0, 0.0 }), 1.0, "Identical direction overlap", 1e-12);
            Assert(GraphLatticeAnalysis.ComputeStabilityOverlap(new[] { 1.0, 0.0 }, new[] { 0.0, 1.0 }) == 0.0, "Orthogonal overlap zero.");
            (double frequency, double fraction) = GraphLatticeAnalysis.ComputeTemporalSpectrum(diagnostics, 0.1);
            Assert(double.IsFinite(frequency) && fraction >= 0.0 && fraction <= 1.0, "Temporal spectrum finite.");
        }

        private static void TestSolitonExperiment()
        {
            SolitonExperimentOptions options = new SolitonExperimentOptions
            {
                Geometry = "ring", Size = 16, Dimension = 4, Dt = 0.02, Steps = 30, DiagnosticsEvery = 1, Seed = 11,
            };
            GraphLatticeExperimentResult a = GraphLatticeExperiments.RunSolitonStability(options);
            GraphLatticeExperimentResult b = GraphLatticeExperiments.RunSolitonStability(options);
            Assert(a.Preset == "soliton-stability" && a.ConfigHash.Length == 64 && a.ConfigHash == b.ConfigHash, "Soliton hash deterministic.");
            Assert(a.Diagnostics.Count == 31, "Soliton diagnostic count.");
            Assert(a.Metrics.Outcome is "stable" or "mixed" or "dispersed" or "vacuum", "Soliton outcome classification.");
            Assert(a.Metrics.StabilityScore >= 0.0 && a.Metrics.StabilityScore <= 1.0, "Soliton stability in [0,1].");
            Assert(a.Metrics.EigenmodeFit >= 0.0 && a.Metrics.EigenmodeFit <= 1.0, "Soliton eigenmode fit in [0,1].");
            Assert(double.IsFinite(a.Metrics.SpectralDominantFrequency) && double.IsFinite(a.Metrics.SpectralPeakFraction), "Soliton spectrum finite.");
            for (int node = 0; node < 16; node++)
            {
                VecN sa = a.System.GetNodeState(node), sb = b.System.GetNodeState(node);
                for (int c = 0; c < 4; c++) Assert(sa[c] == sb[c], "Soliton final state is bit-identical.");
            }
            SolitonExperimentOptions chain = new SolitonExperimentOptions { Geometry = "chain", Size = 12, Dimension = 3, Steps = 12, Seed = 11 };
            SolitonExperimentOptions square = new SolitonExperimentOptions { Geometry = "square", Size = 5, Dimension = 4, Steps = 8, Seed = 11 };
            GraphLatticeExperimentResult chainResult = GraphLatticeExperiments.RunSolitonStability(chain);
            GraphLatticeExperimentResult squareResult = GraphLatticeExperiments.RunSolitonStability(square);
            Assert(chainResult.System.Topology.NodeCount == 12 && squareResult.System.Topology.NodeCount == 25, "Soliton geometries build expected node counts.");
            Assert(chainResult.Metrics.Outcome.Length > 0 && squareResult.Metrics.Outcome.Length > 0, "Soliton geometries produce outcomes.");
            Assert(chainResult.ConfigHash != squareResult.ConfigHash && chainResult.ConfigHash != a.ConfigHash, "Soliton config hashes differ by geometry.");
        }

        private static void TestGeodesicExperiment()
        {
            GeodesicBendingOptions options = new GeodesicBendingOptions
            {
                Rows = 12, Columns = 18, Steps = 15, Dt = 0.05, DiagnosticsEvery = 1,
                ImpactDistance = 2.0, ClusterRadius = 2.0, PacketAmplitude = 0.15, Seed = 7,
            };
            GraphLatticeExperimentResult a = GraphLatticeExperiments.RunGeodesicBending(options);
            GraphLatticeExperimentResult b = GraphLatticeExperiments.RunGeodesicBending(options);
            Assert(a.Preset == "geodesic-bending" && a.ConfigHash == b.ConfigHash && a.ConfigHash.Length == 64, "Geodesic hash deterministic.");
            Assert(double.IsFinite(a.Metrics.DeflectionAngleDegrees) && a.Metrics.DeflectionAngleDegrees >= -180.0 && a.Metrics.DeflectionAngleDegrees <= 180.0,
                "Geodesic deflection angle is finite and normalized.");
            Assert(a.Metrics.StabilityScore >= 0.0 && a.Metrics.StabilityScore <= 1.0, "Geodesic stability in [0,1].");
            Assert(a.Metrics.Outcome.Contains("deflection=", StringComparison.Ordinal), "Geodesic outcome label.");
            Assert(a.Diagnostics.Count == 16, "Geodesic diagnostics count.");
            for (int node = 0; node < a.System.Topology.NodeCount; node++)
            {
                VecN sa = a.System.GetNodeState(node), sb = b.System.GetNodeState(node);
                for (int c = 0; c < 4; c++) Assert(sa[c] == sb[c], "Geodesic final state bit-identical.");
            }
            GeodesicBendingOptions shifted = new GeodesicBendingOptions
            {
                Rows = 12, Columns = 18, Steps = 15, Dt = 0.05, DiagnosticsEvery = 1,
                ImpactDistance = 4.0, ClusterRadius = 2.0, PacketAmplitude = 0.15, Seed = 7,
            };
            GraphLatticeExperimentResult shiftedResult = GraphLatticeExperiments.RunGeodesicBending(shifted);
            Assert(a.ConfigHash != shiftedResult.ConfigHash, "Geodesic hash includes impact distance.");
            Assert(a.Metrics.Outcome != shiftedResult.Metrics.Outcome, "Geodesic outcome records impact distance.");

            // Inverse-impact scaling: with a propagating second-order packet bent by the high-load cluster,
            // the small deflection angle times impact distance stays within tolerance between two impacts.
            GeodesicBendingOptions LensOptions(double impact) => new GeodesicBendingOptions
            {
                Rows = 51, Columns = 25, Steps = 800, Dt = 0.02, DiagnosticsEvery = 800,
                ImpactDistance = impact, ClusterRadius = 2.0, ClusterLoad = 0.03, PacketAmplitude = 0.03,
                PacketWidth = 1.0, Seed = 7, WaveLaw = new SecondOrderWaveLaw(1.0),
                RoutingCostLaw = new LoadCompressedCostLaw(1.0, 8.0, 2.0, 0.0),
            };
            GraphLatticeExperimentResult lens6 = GraphLatticeExperiments.RunGeodesicBending(LensOptions(6.0));
            GraphLatticeExperimentResult lens8 = GraphLatticeExperiments.RunGeodesicBending(LensOptions(8.0));
            double deflection6 = lens6.Metrics.DeflectionAngleDegrees;
            double deflection8 = lens8.Metrics.DeflectionAngleDegrees;
            Assert(deflection6 != 0.0 && deflection8 != 0.0, "Lens run produces a nonzero deflection angle.");
            Assert(Math.Abs(deflection6) > Math.Abs(deflection8), "Larger impact bends the packet less.");
            double scaled6 = deflection6 * 6.0;
            double scaled8 = deflection8 * 8.0;
            double relativeDifference = Math.Abs(scaled6 - scaled8) / Math.Max(Math.Abs(scaled6), Math.Abs(scaled8));
            Assert(relativeDifference <= 0.10,
                $"Deflection scales inversely with impact within tolerance (scaled {scaled6:F4} vs {scaled8:F4}, diff {relativeDifference:F3}).");
        }

        private static void TestInterferometerExperiment()
        {
            InterferometerOptions baseline = new InterferometerOptions
            {
                ArmLength = 5, DetectorSize = 2, Steps = 30, Dt = 0.05, DiagnosticsEvery = 1, Seed = 3,
            };
            GraphLatticeExperimentResult normal = GraphLatticeExperiments.RunInterferometer(baseline);
            GraphLatticeExperimentResult normalAgain = GraphLatticeExperiments.RunInterferometer(baseline);
            Assert(normal.Preset == "interferometer" && normal.ConfigHash == normalAgain.ConfigHash, "Interferometer hash deterministic.");
            Assert(double.IsFinite(normal.Metrics.DetectorA) && double.IsFinite(normal.Metrics.DetectorB), "Detector counts finite.");
            Assert(normal.Metrics.DetectorA > 0.0 && normal.Metrics.DetectorB > 0.0, "Active arms reach both detectors.");
            Assert(normal.Metrics.CoincidenceRate >= 0.0 && normal.Metrics.CoincidenceRate <= 1.0, "Coincidence rate bounds.");
            Assert(normal.Metrics.AntiCoincidenceRate >= 0.0 && normal.Metrics.AntiCoincidenceRate <= 1.0, "Anti-coincidence rate bounds.");
            Assert(normal.Metrics.InterferenceVisibility >= 0.0 && normal.Metrics.InterferenceVisibility <= 1.0, "Visibility bounds.");
            Assert(normal.Metrics.Outcome.Contains("detectorA=", StringComparison.Ordinal), "Interferometer outcome label.");

            InterferometerOptions blocked = new InterferometerOptions
            {
                ArmLength = 5, DetectorSize = 2, Steps = 30, Dt = 0.05, DiagnosticsEvery = 1, Seed = 3, BlockedArm = "a",
            };
            GraphLatticeExperimentResult blockedResult = GraphLatticeExperiments.RunInterferometer(blocked);
            Assert(blockedResult.Metrics.DetectorA == 0.0 && blockedResult.Metrics.DetectorB > 0.0, "Blocking arm A leaves detector A silent.");
            Assert(blockedResult.Metrics.CoincidenceRate == 0.0 && blockedResult.Metrics.AntiCoincidenceRate == 1.0, "Blocked arm yields anti-coincidence.");
            Assert(blockedResult.Metrics.Outcome.Contains("blocked=a", StringComparison.Ordinal), "Blocked outcome recorded.");

            InterferometerOptions shortcut = new InterferometerOptions
            {
                ArmLength = 5, DetectorSize = 2, Steps = 30, Dt = 0.05, DiagnosticsEvery = 1, Seed = 3, IncludeShortcut = true,
            };
            InterferometerOptions phase = new InterferometerOptions
            {
                ArmLength = 5, DetectorSize = 2, Steps = 30, Dt = 0.05, DiagnosticsEvery = 1, Seed = 3, PhaseShiftRadians = Math.PI,
            };
            GraphLatticeExperimentResult shortcutResult = GraphLatticeExperiments.RunInterferometer(shortcut);
            GraphLatticeExperimentResult phaseResult = GraphLatticeExperiments.RunInterferometer(phase);
            Assert(shortcutResult.ConfigHash != normal.ConfigHash && phaseResult.ConfigHash != normal.ConfigHash, "Shortcut/phase change config hash.");
            Assert(shortcutResult.System.Topology.EdgeCount > normal.System.Topology.EdgeCount, "Shortcut adds an edge.");
            Assert(shortcutResult.Metrics.DetectorA != normal.Metrics.DetectorA || shortcutResult.Metrics.DetectorB != normal.Metrics.DetectorB,
                "Shortcut changes detector response.");
            Assert(phaseResult.Metrics.DetectorA != normal.Metrics.DetectorA || phaseResult.Metrics.DetectorB != normal.Metrics.DetectorB,
                "Phase shift changes detector response.");
            Assert(shortcutResult.Metrics.Outcome.Contains("shortcut=true", StringComparison.Ordinal), "Shortcut outcome recorded.");
        }

        private static void TestTwoPacketCollision()
        {
            TwoPacketCollisionOptions options = new TwoPacketCollisionOptions
            {
                NodeCount = 120, Radius = 0.24, Dt = 0.05, Steps = 25, DiagnosticsEvery = 1,
                Seed = 17, PacketWidth = 0.14, PacketAmplitude = 0.3,
            };
            GraphLatticeExperimentResult a = GraphLatticeExperiments.RunTwoPacketCollision(options);
            GraphLatticeExperimentResult b = GraphLatticeExperiments.RunTwoPacketCollision(options);
            Assert(a.Preset == "two-packet-collision" && a.ConfigHash == b.ConfigHash && a.ConfigHash.Length == 64, "Collision hash deterministic.");
            Assert(a.System.Dimension == 4 && a.System.Topology.NodeCount == 120, "Collision prototype uses D=4 and expected node count.");
            Assert(a.Metrics.PeakSaturation > 0.0 && a.Metrics.StabilityScore >= 0.0 && a.Metrics.StabilityScore <= 1.0, "Collision metrics finite.");
            Assert(a.Metrics.MaxConservationResidual < 1e-9, "Collision conservation residual tight.");
            Assert(a.Metrics.Outcome.Contains("collided=", StringComparison.Ordinal) && a.Metrics.Outcome.Contains("splash=", StringComparison.Ordinal) &&
                   a.Metrics.Outcome.Contains("clusters=", StringComparison.Ordinal), "Collision outcome records numeric classification.");
            Assert(a.Diagnostics.Count == 26, "Collision diagnostics count.");
            for (int node = 0; node < 120; node++)
            {
                VecN sa = a.System.GetNodeState(node), sb = b.System.GetNodeState(node);
                for (int c = 0; c < 4; c++) Assert(sa[c] == sb[c], "Collision final state bit-identical.");
            }
            Assert(a.Metrics.Outcome == b.Metrics.Outcome, "Collision outcome string deterministic.");

            TwoPacketCollisionOptions opposite = new TwoPacketCollisionOptions
            {
                NodeCount = 120, Radius = 0.24, Dt = 0.05, Steps = 25, DiagnosticsEvery = 1,
                Seed = 17, PacketWidth = 0.14, PacketAmplitude = 0.3, OppositePolarity = true,
            };
            GraphLatticeExperimentResult oppositeResult = GraphLatticeExperiments.RunTwoPacketCollision(opposite);
            Assert(a.ConfigHash != oppositeResult.ConfigHash && a.Metrics.Outcome != oppositeResult.Metrics.Outcome,
                "Opposite polarity changes collision run/outcome.");
        }

        private static void TestRunPresetDispatch()
        {
            GraphLatticeExperimentResult soliton = GraphLatticeExperiments.RunPreset("soliton-stability", seed: 5, steps: 3);
            GraphLatticeExperimentResult geodesic = GraphLatticeExperiments.RunPreset("geodesic-bending", seed: 5, steps: 2);
            GraphLatticeExperimentResult interferometer = GraphLatticeExperiments.RunPreset("interferometer", seed: 5, steps: 2);
            GraphLatticeExperimentResult collision = GraphLatticeExperiments.RunPreset("two-packet-collision", seed: 5, steps: 1);
            Assert(soliton.Preset == "soliton-stability" && soliton.Seed == 5, "Soliton preset dispatch.");
            Assert(geodesic.Preset == "geodesic-bending" && geodesic.Seed == 5, "Geodesic preset dispatch.");
            Assert(interferometer.Preset == "interferometer" && interferometer.Seed == 5, "Interferometer preset dispatch.");
            Assert(collision.Preset == "two-packet-collision" && collision.Seed == 5, "Collision preset dispatch.");
            AssertThrows<ArgumentException>(() => GraphLatticeExperiments.RunPreset("unknown"), "Unknown preset rejected.");
        }

        private static void TestSweepRunner()
        {
            string dir = TempDir();
            try
            {
                string sweepPath = Path.Combine(dir, "sweep.json");
                string sweepJson = """
                    {
                      "module": "graphlattice-sweep",
                      "outputDir": "sweep",
                      "runNamePrefix": "gl",
                      "base": {
                        "module": "graphlattice",
                        "dimensions": 2,
                        "dt": 0.05,
                        "steps": 4,
                        "seed": 21,
                        "outputDir": "runs",
                        "runName": "base",
                        "format": "csv",
                        "diagnosticsEvery": 2,
                        "laws": { "wave": "linear", "routingCost": "load-compressed" },
                        "lawParameters": { "wave": { "rate": 0.5 }, "routingCost": { "loadGain": 1.0 } },
                        "topology": { "kind": "ring", "nodes": 6 },
                        "lattice": { "initialAmplitude": 0.05 }
                      },
                      "sweep": {
                        "wave.rate": [0.5, 1.0],
                        "routingCost.loadGain": { "start": 1.0, "stop": 3.0, "step": 2.0 },
                        "dt": [0.05, 0.1],
                        "steps": [4]
                      }
                    }
                    """;
                File.WriteAllText(sweepPath, sweepJson);
                GraphLatticeSweepResult result = GraphLatticeSweepRunner.Run(sweepJson, dir);
                Assert(result.Rows.Count == 8, $"Sweep should expand to 8 runs, got {result.Rows.Count}.");
                Assert(result.Axes.Count == 4, "Sweep axis count.");
                AssertArrayEqual(result.Axes[1].Values.ToArray(), new[] { 1.0, 3.0 }, "Range axis values");
                Assert(File.Exists(result.SummaryPath), "Summary CSV written.");
                string[] lines = File.ReadAllLines(result.SummaryPath);
                Assert(lines.Length == 9, $"Summary should have header plus 8 rows, got {lines.Length} lines.");
                string[] header = lines[0].Split(',');
                Assert(header.Contains("axis.wave.rate") && header.Contains("axis.routingCost.loadGain") && header.Contains("axis.dt") &&
                       header.Contains("stabilityScore") && header.Contains("spectralPeakFraction") && header.Contains("runtimeSeconds") &&
                       header.Contains("configHash") && header.Contains("outcome"), "Summary includes axis and metric columns.");
                for (int i = 0; i < result.Rows.Count; i++)
                {
                    GraphLatticeSweepRow row = result.Rows[i];
                    Assert(row.RunIndex == i, "Sweep row index.");
                    Assert(row.RunName == "gl_" + i.ToString("D4"), $"Sweep run name {row.RunName}.");
                    Assert(row.Run.Steps == 4 && row.Run.Module == "graphlattice", "Sweep run result fields.");
                    Assert(File.Exists(row.Run.FilePath) && File.Exists(row.Run.MetadataPath), "Sweep per-run files exist.");
                    Assert(row.Run.WaveLaw == "linear" && row.Run.RoutingCostLaw == "load-compressed", "Sweep law labels.");
                    Assert(row.Metrics.StabilityScore >= 0.0 && row.Metrics.StabilityScore <= 1.0, "Sweep stability metric.");
                    Assert(double.IsFinite(row.Metrics.PeakSaturation) && double.IsFinite(row.Metrics.MaxConservationResidual),
                        "Sweep common metrics finite.");
                    Assert(row.Metrics.MaxConservationResidual < 1e-9, "Sweep conservation residual tight.");
                    Assert(row.RuntimeSeconds >= 0.0, "Sweep runtime non-negative.");
                }
                Assert(result.Rows.Select(r => r.Run.ConfigHash).Distinct().Count() == 8, "Every sweep combination has a distinct config hash.");
                Assert(result.Rows[0].AxisValues["wave.rate"] == 0.5 && result.Rows[4].AxisValues["wave.rate"] == 1.0,
                    "Sweep mixed-radix order varies the last non-singleton axis fastest.");
                Assert(result.Rows[1].AxisValues["dt"] == 0.1 && result.Rows[2].AxisValues["routingCost.loadGain"] == 3.0,
                    "Sweep axis order follows declaration order.");
                string[] row1 = lines[1].Split(',');
                Assert(row1.Length == header.Length, "Summary row has one cell per header column.");
                Assert(row1[header.ToList().IndexOf("axis.wave.rate")] == "0.5", "Summary records wave.rate axis.");
                Assert(row1[header.ToList().IndexOf("axis.routingCost.loadGain")] == "1", "Summary records routingCost.loadGain axis.");
                Assert(row1[header.ToList().IndexOf("outcome")] == "generic", "Summary records outcome.");

                GraphLatticeSweepResult viaFile = GraphLatticeSweepRunner.RunFile(sweepPath, dir);
                Assert(viaFile.Rows.Count == 8 && viaFile.Rows[0].Run.FilePath.EndsWith(".csv", StringComparison.Ordinal),
                    "Sweep file entry point runs the same rows.");

                AssertThrows<SimConfigException>(() => GraphLatticeSweepRunner.Run(sweepJson.Replace("\"module\": \"graphlattice-sweep\"", "\"module\": \"nope\"", StringComparison.Ordinal), dir),
                    "Sweep module validation.");
                AssertThrows<SimConfigException>(() => GraphLatticeSweepRunner.Run(sweepJson.Replace("\"steps\": [4]", "\"steps\": [4], \"bad.axis\": [1]", StringComparison.Ordinal), dir),
                    "Unknown sweep parameter path fails config validation.");
                AssertThrows<SimConfigException>(() => GraphLatticeSweepRunner.Run(sweepJson.Replace("\"step\": 2.0", "\"step\": 0.0", StringComparison.Ordinal), dir),
                    "Zero range step rejected.");
                AssertThrows<SimConfigException>(() => GraphLatticeSweepRunner.Run(sweepJson.Replace("\"module\": \"graphlattice-sweep\"", "\"module\": \"graphlattice-sweep\", \"extra\": 1", StringComparison.Ordinal), dir),
                    "Unknown sweep root field rejected.");
                AssertThrows<SimConfigException>(() => GraphLatticeSweepRunner.Run(sweepJson.Replace("\"runNamePrefix\": \"gl\"", "\"runNamePrefix\": \"bad name\"", StringComparison.Ordinal), dir),
                    "Invalid run name prefix rejected.");
            }
            finally
            {
                Cleanup(dir);
            }
        }
    }
}
