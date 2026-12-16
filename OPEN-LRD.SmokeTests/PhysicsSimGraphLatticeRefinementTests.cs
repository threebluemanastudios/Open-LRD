using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using OPEN_LRD.Foundations;
using OPEN_LRD.PhysicsSim;
using OPEN_LRD.PhysicsSim.Headless;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PhysicsSimGraphLatticeRefinementTests
    {
        public static void RunAll()
        {
            Run("Graph lattice dynamic shortcut edges are deterministic, bounded, and recorded", TestRewiring);
            Run("Graph lattice optional component bound clamps non-canonical components and conserves load", TestComponentBound);
            Run("Graph lattice parallel wave application is bit-identical to the serial path", TestParallelWave);
            Run("Quantum lattice saturation cap bounds probabilities and conserves norm modulo residual", TestQuantumSaturation);
            Run("Graph lattice emergence sweep studies noise across topologies with classification columns", TestEmergenceSweepStudy);
        }

        private static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "lrd-gl-ref-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void Cleanup(string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        private static double MaxConservationResidual(List<GraphLatticeDiagnostics> diagnostics)
        {
            double max = 0.0;
            foreach (GraphLatticeDiagnostics d in diagnostics)
                max = Math.Max(max, Math.Abs(d.ConservationError + d.OverflowResidual));
            return max;
        }

        private static void AssertSameState(GraphLatticeSystem a, GraphLatticeSystem b, string label)
        {
            Assert(a.Topology.NodeCount == b.Topology.NodeCount && a.Topology.EdgeCount == b.Topology.EdgeCount,
                label + ": topology shape.");
            for (int e = 0; e < a.Topology.EdgeCount; e++)
                Assert(a.Topology.EdgeA[e] == b.Topology.EdgeA[e] && a.Topology.EdgeB[e] == b.Topology.EdgeB[e],
                    $"{label}: edge {e} differs.");
            for (int node = 0; node < a.Topology.NodeCount; node++)
            {
                VecN sa = a.GetNodeState(node), sb = b.GetNodeState(node);
                for (int c = 0; c < a.Dimension; c++)
                    Assert(sa[c] == sb[c], $"{label}: node {node} component {c} differs.");
            }
        }

        private static GraphLatticeSystem RewiredSystem(ulong seed)
        {
            return new GraphLatticeSystem(GraphLatticeTopology.Ring(12), 2, new LinearWaveLaw(0.5), new StaticCostLaw(1.0),
                new GraphLatticeOptions
                {
                    Rewiring = new GraphLatticeRewiringOptions
                    {
                        Seed = seed, Every = 2, AddPerPass = 2, MaxAddedEdges = 6, ShortcutWeight = 2.0,
                    },
                });
        }

        private static void SeedInitial(GraphLatticeSystem system, ulong seed)
        {
            SeededRandom random = new SeededRandom(seed);
            for (int node = 0; node < system.Topology.NodeCount; node++)
            {
                VecN state = new VecN(system.Dimension);
                for (int c = 0; c < system.Dimension; c++) state[c] = (2.0 * random.NextDouble() - 1.0) * 0.05;
                system.SetNodeState(node, state);
            }
        }

        private static void TestRewiring()
        {
            GraphLatticeSystem fixedSystem = new GraphLatticeSystem(GraphLatticeTopology.Ring(12), 2,
                new LinearWaveLaw(0.5), new StaticCostLaw(1.0), new GraphLatticeOptions());
            SeedInitial(fixedSystem, 3);
            int baseEdges = fixedSystem.Topology.EdgeCount;
            fixedSystem.Simulate(0.05, 20, 1);
            Assert(fixedSystem.Topology.EdgeCount == baseEdges && fixedSystem.ShortcutEdgeCount == 0,
                "Rewiring disabled keeps the topology fixed.");

            GraphLatticeSystem a = RewiredSystem(5);
            GraphLatticeSystem b = RewiredSystem(5);
            GraphLatticeSystem c = RewiredSystem(6);
            SeedInitial(a, 3);
            SeedInitial(b, 3);
            SeedInitial(c, 3);
            List<GraphLatticeDiagnostics> diagA = a.Simulate(0.05, 20, 1);
            b.Simulate(0.05, 20, 1);
            c.Simulate(0.05, 20, 1);
            Assert(a.ShortcutEdgeCount > 0 && a.ShortcutEdgeCount <= 6,
                $"Shortcut edges bounded by MaxAddedEdges: {a.ShortcutEdgeCount}.");
            Assert(a.Topology.EdgeCount == baseEdges + a.ShortcutEdgeCount, "Active edge count includes shortcuts.");
            int shortcutSeen = 0;
            for (int e = 0; e < a.Topology.EdgeCount; e++)
            {
                if (!a.IsShortcutEdge(e)) continue;
                shortcutSeen++;
                Assert(a.Topology.GetBaseWeight(e) == 2.0, "Shortcut edges carry the configured weight.");
            }
            Assert(shortcutSeen == a.ShortcutEdgeCount, "Shortcut edge flags match the count.");
            AssertSameState(a, b, "rewiring deterministic");
            bool differs = a.Topology.EdgeCount != c.Topology.EdgeCount;
            for (int e = 0; e < Math.Min(a.Topology.EdgeCount, c.Topology.EdgeCount) && !differs; e++)
                if (a.Topology.EdgeA[e] != c.Topology.EdgeA[e] || a.Topology.EdgeB[e] != c.Topology.EdgeB[e]) differs = true;
            Assert(differs, "Rewiring seed changes the shortcut edge set.");
            Assert(MaxConservationResidual(diagA) < 1e-9, "Rewired run conserves total load modulo residual.");
            GraphLatticeSnapshot snapshot = a.CreateSnapshot(5);
            Assert(snapshot.EdgeCount == a.Topology.EdgeCount, "Snapshots capture the active (rewired) edge set.");

            GraphLatticeTopology ring = GraphLatticeTopology.Ring(8);
            AssertThrows<ArgumentOutOfRangeException>(
                () => new GraphLatticeSystem(ring, 2, new LinearWaveLaw(), new StaticCostLaw(),
                    new GraphLatticeOptions { Rewiring = new GraphLatticeRewiringOptions { Every = 0 } }),
                "Rewiring interval must be positive.");
            AssertThrows<ArgumentOutOfRangeException>(
                () => new GraphLatticeSystem(ring, 2, new LinearWaveLaw(), new StaticCostLaw(),
                    new GraphLatticeOptions { Rewiring = new GraphLatticeRewiringOptions { MaxAddedEdges = -1 } }),
                "Negative shortcut cap rejected.");
            AssertThrows<ArgumentOutOfRangeException>(
                () => new GraphLatticeSystem(ring, 2, new LinearWaveLaw(), new StaticCostLaw(),
                    new GraphLatticeOptions { Rewiring = new GraphLatticeRewiringOptions { ShortcutWeight = 0.0 } }),
                "Non-positive shortcut weight rejected.");

            string dir = TempDir();
            try
            {
                string config = """
                    {
                      "module": "graphlattice",
                      "dimensions": 2,
                      "dt": 0.05,
                      "steps": 12,
                      "seed": 77,
                      "outputDir": "out",
                      "runName": "rw",
                      "format": "csv",
                      "diagnosticsEvery": 1,
                      "laws": { "wave": "linear", "routingCost": "static" },
                      "topology": { "kind": "ring", "nodes": 12 },
                      "lattice": {
                        "initialAmplitude": 0.05,
                        "componentBound": 0.8,
                        "parallelWaveThreshold": 0,
                        "rewiring": { "every": 2, "addPerPass": 2, "maxAddedEdges": 5, "shortcutWeight": 2.0 }
                      }
                    }
                    """;
                SimConfig parsed = SimConfig.Parse(config);
                Assert(parsed.GraphLattice!.Options.Rewiring is not null, "Rewiring config parses.");
                Assert(parsed.GraphLattice.Options.ComponentBound == 0.8 && parsed.GraphLattice.Options.ParallelWaveThreshold == 0,
                    "Component bound and parallel threshold parse.");
                SimConfig changed = SimConfig.Parse(config.Replace("\"maxAddedEdges\": 5", "\"maxAddedEdges\": 4", StringComparison.Ordinal));
                Assert(parsed.GraphLattice!.ConfigHash != changed.GraphLattice!.ConfigHash,
                    "Rewiring participates in the config hash.");
                SimConfig noRewiring = SimConfig.Parse(config.Replace(
                    "\"rewiring\": { \"every\": 2, \"addPerPass\": 2, \"maxAddedEdges\": 5, \"shortcutWeight\": 2.0 }", "\"rewiring\": { \"enabled\": false }", StringComparison.Ordinal));
                Assert(noRewiring.GraphLattice!.Options.Rewiring is null, "Rewiring can be disabled explicitly.");

                string configPath = Path.Combine(dir, "rw.json");
                File.WriteAllText(configPath, config);
                SimRunResult result = SimRunner.Run(configPath, dir);
                using JsonDocument meta = JsonDocument.Parse(File.ReadAllText(result.MetadataPath));
                JsonElement rewiring = meta.RootElement.GetProperty("rewiring");
                int shortcutEdges = rewiring.GetProperty("shortcutEdges").GetInt32();
                Assert(shortcutEdges >= 0 && shortcutEdges <= 5, $"Metadata shortcut edge count in bounds: {shortcutEdges}.");
                Assert(meta.RootElement.GetProperty("lattice").GetProperty("activeEdges").GetInt32() == 12 + shortcutEdges,
                    "Metadata active edge count includes shortcuts.");
                Assert(meta.RootElement.GetProperty("componentBound").GetDouble() == 0.8, "Metadata component bound.");
                Assert(meta.RootElement.GetProperty("lattice").GetProperty("parallelWaveThreshold").GetInt32() == 0,
                    "Metadata parallel threshold.");

                AssertThrows<SimConfigException>(() => SimConfig.Parse(config.Replace("\"every\": 2", "\"every\": 0", StringComparison.Ordinal)),
                    "Zero rewiring interval rejected.");
                AssertThrows<SimConfigException>(() => SimConfig.Parse(config.Replace("\"componentBound\": 0.8", "\"componentBound\": -1", StringComparison.Ordinal)),
                    "Negative component bound rejected.");
                AssertThrows<SimConfigException>(() => SimConfig.Parse(config.Replace("\"parallelWaveThreshold\": 0", "\"parallelWaveThreshold\": -1", StringComparison.Ordinal)),
                    "Negative parallel threshold rejected.");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestComponentBound()
        {
            GraphLatticeTopology chain = GraphLatticeTopology.Chain(6);
            OverflowRedistributor redistributor = new OverflowRedistributor(chain, 2, canonicalLoadChannel: 1,
                maxCascadeHops: 4, componentBound: 0.3);
            double[] state = new double[chain.NodeCount * 2];
            // Node 0: component 0 = 2.0 (above the 0.3 bound), canonical = 0.0, signed load = 2.0.
            state[0] = 2.0;
            state[1] = 0.0;
            double loadBefore = 0.0;
            for (int i = 0; i < state.Length; i++) loadBefore += state[i];
            double[] costs = new double[chain.EdgeCount];
            Array.Fill(costs, 1.0);
            OverflowStats stats = redistributor.Redistribute(state, costs);
            AssertEqual(state[0], 0.3, "Non-canonical component clamped to the bound", 1e-15);
            AssertEqual(state[1], 0.7, "Excess moved into the canonical channel, then load-clamped", 1e-12);
            double loadAfter = 0.0;
            for (int i = 0; i < state.Length; i++) loadAfter += state[i];
            AssertEqual(loadAfter, loadBefore, "Component-bound clamp conserves signed load", 1e-12);
            Assert(stats.OverflowNodeCount == 1 && Math.Abs(stats.OverflowVolume - 1.0) < 1e-12,
                "Moved excess overflows the +/-1 bound and is redistributed, not dropped.");
            Assert(Math.Abs(stats.ResidualMagnitude) < 1e-12, "Chain has capacity, so no residual.");

            for (int node = 0; node < chain.NodeCount; node++)
                Assert(Math.Abs(state[node * 2]) <= 0.3 + 1e-12, $"Node {node} component 0 within bound after redistribution.");

            GraphLatticeSystem system = new GraphLatticeSystem(chain, 2, new LinearWaveLaw(2.0), new StaticCostLaw(1.0),
                new GraphLatticeOptions { ComponentBound = 0.25 });
            SeedInitial(system, 9);
            List<GraphLatticeDiagnostics> diagnostics = system.Simulate(0.05, 15, 1);
            for (int node = 0; node < chain.NodeCount; node++)
            {
                VecN nodeState = system.GetNodeState(node);
                Assert(Math.Abs(nodeState[0]) <= 0.25 + 1e-9, $"System keeps component 0 within bound at node {node}: {nodeState[0]}.");
            }
            Assert(MaxConservationResidual(diagnostics) < 1e-9, "Component-bound system conserves load.");

            AssertThrows<ArgumentOutOfRangeException>(
                () => new OverflowRedistributor(chain, 2, 1, 4, componentBound: 0.0),
                "Non-positive component bound rejected.");
        }

        private static void TestParallelWave()
        {
            GraphLatticeTopology topology = GraphLatticeTopology.SquareLattice(5, 6);
            GraphLatticeSystem Make(int threshold) => new GraphLatticeSystem(topology, 3, new LinearWaveLaw(0.8),
                new LoadCompressedCostLaw(), new GraphLatticeOptions { ParallelWaveThreshold = threshold });
            GraphLatticeSystem parallel = Make(0);
            GraphLatticeSystem serial = Make(int.MaxValue);
            SeedInitial(parallel, 21);
            SeedInitial(serial, 21);
            List<GraphLatticeDiagnostics> parallelDiag = parallel.Simulate(0.05, 12, 1);
            List<GraphLatticeDiagnostics> serialDiag = serial.Simulate(0.05, 12, 1);
            AssertSameState(parallel, serial, "parallel vs serial wave application");
            Assert(parallelDiag.Count == serialDiag.Count, "Same diagnostics count.");
            for (int i = 0; i < parallelDiag.Count; i++)
                Assert(parallelDiag[i].TotalLoad == serialDiag[i].TotalLoad &&
                       parallelDiag[i].TotalAbsoluteLoad == serialDiag[i].TotalAbsoluteLoad,
                    $"Diagnostics row {i} bit-identical.");
            Assert(MaxConservationResidual(parallelDiag) < 1e-9, "Parallel wave application conserves load.");
        }

        private static void TestQuantumSaturation()
        {
            GraphLatticeTopology ring = GraphLatticeTopology.Ring(8);
            QuantumLatticeSystem Make(double? cap) => new QuantumLatticeSystem(ring, coupling: 1.0, hbar: 1.0, saturationCap: cap);

            QuantumLatticeSystem unitary = Make(null);
            unitary.SetAmplitude(0, new Complex(1.0, 0.0));
            unitary.Step(0.1);
            Assert(unitary.LastSaturationResidual == 0.0, "No saturation pass when cap is null.");
            AssertEqual(unitary.NormSquared(), 1.0, "Unitary step preserves norm", 1e-9);

            QuantumLatticeSystem a = Make(0.5);
            QuantumLatticeSystem b = Make(0.5);
            a.SetAmplitude(0, new Complex(1.0, 0.0));
            b.SetAmplitude(0, new Complex(1.0, 0.0));
            for (int i = 0; i < 6; i++)
            {
                a.Step(0.1);
                b.Step(0.1);
            }
            Complex[] amplitudesA = a.CopyAmplitudes();
            Complex[] amplitudesB = b.CopyAmplitudes();
            for (int i = 0; i < ring.NodeCount; i++)
                Assert(amplitudesA[i] == amplitudesB[i], $"Saturated quantum evolution deterministic at node {i}.");
            for (int i = 0; i < ring.NodeCount; i++)
            {
                double p = (amplitudesA[i].Real * amplitudesA[i].Real + amplitudesA[i].Imaginary * amplitudesA[i].Imaginary);
                Assert(p <= 0.5 + 1e-9, $"Site probability {p} within the cap.");
            }
            double residual = a.LastSaturationResidual;
            Assert(residual >= 0.0, "Saturation residual non-negative.");
            AssertEqual(a.NormSquared(), 1.0 - residual, "Norm conserved modulo reported residual", 1e-9);

            QuantumLatticeSystem tight = Make(0.01);
            tight.SetAmplitude(0, new Complex(1.0, 0.0));
            tight.Step(0.1);
            double capacity = 7 * 0.01;
            Assert(tight.LastSaturationResidual > 0.9 - capacity,
                $"Tiny cap reports the unabsorbable residual: {tight.LastSaturationResidual}.");
            AssertEqual(tight.NormSquared(), 1.0 - tight.LastSaturationResidual, "Tight-cap norm matches residual", 1e-9);

            AssertThrows<ArgumentOutOfRangeException>(() => Make(0.0), "Non-positive saturation cap rejected.");
        }

        private static void TestEmergenceSweepStudy()
        {
            string dir = TempDir();
            try
            {
                string sweepJson = """
                    {
                      "module": "graphlattice-sweep",
                      "outputDir": "sweep",
                      "runNamePrefix": "em",
                      "base": {
                        "module": "graphlattice",
                        "dimensions": 2,
                        "dt": 0.05,
                        "steps": 6,
                        "seed": 31,
                        "outputDir": "runs",
                        "runName": "base",
                        "format": "csv",
                        "diagnosticsEvery": 1,
                        "laws": { "wave": "linear", "routingCost": "load-compressed" },
                        "topology": { "kind": "square", "rows": 3, "columns": 3 },
                        "lattice": { "initialAmplitude": 0.04 },
                        "noise": { "nodeState": { "mode": "initial+perStep", "amplitude": 0.0 } }
                      },
                      "sweep": {
                        "topology.kind": ["square", "triangular"],
                        "noise.nodeState.amplitude": [0.0, 0.05]
                      }
                    }
                    """;
                GraphLatticeSweepResult result = GraphLatticeSweepRunner.Run(sweepJson, dir);
                Assert(result.Rows.Count == 4, $"Emergence study sweep rows: {result.Rows.Count}.");
                string[] allowed = { "none", "stable-structure", "traveling-front", "cyclic", "mixed" };
                foreach (GraphLatticeSweepRow row in result.Rows)
                {
                    Assert(allowed.Contains(row.Metrics.EmergenceClassification),
                        $"Classification label valid: {row.Metrics.EmergenceClassification}.");
                    Assert(row.Run.EmergenceClassification == row.Metrics.EmergenceClassification, "Run result classification matches metrics.");
                    if (row.Run.EmergenceClassification == "none")
                        Assert(row.Run.EmergenceTracePath.Length == 0, "No trace path for none classification.");
                    else
                        Assert(File.Exists(row.Run.EmergenceTracePath), "Trace file exists for non-none classification.");
                }
                Assert(result.Rows.Select(r => r.Run.ConfigHash).Distinct().Count() == 4, "Each noise/topology combination hashes distinctly.");
                string[] lines = File.ReadAllLines(result.SummaryPath);
                string[] header = lines[0].Split(',');
                List<string> headerList = header.ToList();
                Assert(header.Contains("axis.topology.kind") && header.Contains("emergenceClassification") &&
                       header.Contains("orderParameterMax") && header.Contains("emergenceTraceFile"),
                    "Summary carries topology axis and emergence columns.");
                string[] row0 = lines[1].Split(',');
                Assert(row0[headerList.IndexOf("axis.topology.kind")] == "square", "String topology axis cell.");
                Assert(row0[headerList.IndexOf("emergenceClassification")] == result.Rows[0].Metrics.EmergenceClassification,
                    "Summary classification cell matches row.");

                // A rewired run inside the sweep exercises the dynamic edge path end to end.
                string rewiredSweep = sweepJson.Replace(
                    "\"lattice\": { \"initialAmplitude\": 0.04 },",
                    "\"lattice\": { \"initialAmplitude\": 0.04, \"rewiring\": { \"every\": 2, \"addPerPass\": 1, \"maxAddedEdges\": 3 } },",
                    StringComparison.Ordinal);
                GraphLatticeSweepResult rewired = GraphLatticeSweepRunner.Run(rewiredSweep, dir);
                Assert(rewired.Rows.Count == 4, "Rewired sweep rows.");
                foreach (GraphLatticeSweepRow row in rewired.Rows)
                {
                    using JsonDocument meta = JsonDocument.Parse(File.ReadAllText(row.Run.MetadataPath));
                    int shortcuts = meta.RootElement.GetProperty("rewiring").GetProperty("shortcutEdges").GetInt32();
                    Assert(shortcuts >= 0 && shortcuts <= 3, $"Sweep rewiring shortcut count in bounds: {shortcuts}.");
                    Assert(row.Metrics.MaxConservationResidual < 1e-9, "Rewired sweep run conserves load.");
                }
            }
            finally
            {
                Cleanup(dir);
            }
        }
    }
}
