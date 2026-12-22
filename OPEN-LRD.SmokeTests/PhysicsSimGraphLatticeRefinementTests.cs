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
            Run("Graph lattice rewiring keeps edge weights, flux, and wave energy on the rewire tick", TestRewirePreservesWaveState);
            Run("Graph lattice optional component bound clamps non-canonical components and conserves load", TestComponentBound);
            Run("Graph lattice parallel wave application is bit-identical to the serial path", TestParallelWave);
            Run("Quantum lattice saturation cap bounds probabilities and conserves norm modulo residual", TestQuantumSaturation);
            Run("Graph lattice emergence sweep studies noise across topologies with classification columns", TestEmergenceSweepStudy);
            Run("Graph lattice rewiring preserves layout coordinates and snapshot layout", TestLayoutPreservedByRewiring);
            Run("Overflow residual is carried forward and conserved without load loss", TestResidualCarryConservation);
            Run("Shortcut correlation clusters and spreads by energy and prunes inactive shortcuts", TestCorrelatedShortcuts);
            Run("Graph lattice diagnostics report wave energy for dynamic laws and norm for all states", TestEnergyAndNormDiagnostics);
            Run("BiCGSTAB solves the nonsymmetric system and quantum CN stays unitary", TestDirectLinearSolve);
            Run("Graph lattice time step obeys the wave CFL stability bound at runtime and in config", TestStabilityBound);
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
                max = Math.Max(max, Math.Abs(d.ConservationError));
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

        private static void TestRewirePreservesWaveState()
        {
            GraphLatticeSystem system = RewiredSystem(5);
            SeedInitial(system, 3);
            const int steps = 6;
            List<GraphLatticeDiagnostics> diagnostics = system.Simulate(0.05, steps, 1);
            Assert(diagnostics.Count == steps + 1, "one diagnostic record per step plus the initial state.");

            // Rewiring runs every two steps and happens after the wave, so those ticks must still report the wave
            // that just ran instead of a zeroed topology.
            for (int step = 2; step <= steps; step += 2)
            {
                GraphLatticeDiagnostics diagnosticsAtRewire = diagnostics[step];
                Assert(diagnosticsAtRewire.WaveEnergy > 0.0,
                    $"wave energy is lost on rewire tick {step}: {diagnosticsAtRewire.WaveEnergy}.");
            }

            for (int edge = 0; edge < system.Topology.EdgeCount; edge++)
            {
                Assert(system.GetEdgeWeight(edge) > 0.0, $"edge {edge} lost its dispersion weight after rewiring.");
            }

            double fluxMagnitude = 0.0;
            for (int edge = 0; edge < system.Topology.EdgeCount; edge++)
            {
                for (int component = 0; component < system.Dimension; component++)
                {
                    fluxMagnitude += Math.Abs(system.GetLastEdgeFlux(edge, component));
                }
            }
            Assert(fluxMagnitude > 0.0, "edge flux is preserved across the final rewiring pass.");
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

        private static void TestLayoutPreservedByRewiring()
        {
            GraphLatticeTopology ring = GraphLatticeTopology.Ring(12);
            VecN[] expected = new VecN[ring.NodeCount];
            for (int node = 0; node < ring.NodeCount; node++) expected[node] = ring.GetLayoutPosition(node);
            GraphLatticeSystem system = new GraphLatticeSystem(ring, 2, new LinearWaveLaw(0.5), new StaticCostLaw(1.0),
                new GraphLatticeOptions
                {
                    Rewiring = new GraphLatticeRewiringOptions { Seed = 5, Every = 1, AddPerPass = 1, MaxAddedEdges = 4 },
                });
            SeedInitial(system, 3);
            system.Simulate(0.05, 6, 1);
            Assert(system.ShortcutEdgeCount > 0, "Rewiring pass added shortcuts.");
            Assert(system.Topology.HasLayoutPositions && system.Topology.LayoutDimension == 2,
                "Rewiring keeps the base layout coordinates.");
            for (int node = 0; node < ring.NodeCount; node++)
            {
                VecN position = system.Topology.GetLayoutPosition(node);
                for (int d = 0; d < 2; d++) Assert(position[d] == expected[node][d], $"Layout coordinate {node}:{d} preserved.");
            }
            GraphLatticeSnapshot snapshot = system.CreateSnapshot(5);
            Assert(snapshot.LayoutDimension == 2 && snapshot.LayoutPositions.Count == ring.NodeCount * 2,
                "Snapshot retains the layout dimension and coordinates after rewiring.");
            for (int node = 0; node < ring.NodeCount; node++)
            {
                Assert(snapshot.LayoutPositions[node * 2] == expected[node][0] &&
                       snapshot.LayoutPositions[node * 2 + 1] == expected[node][1],
                    $"Snapshot layout coordinate {node} preserved.");
            }
        }

        private static void TestResidualCarryConservation()
        {
            GraphLatticeTopology chain = GraphLatticeTopology.Chain(3);
            double[] costs = { 1.0, 1.0 };
            OverflowRedistributor redistributor = new OverflowRedistributor(chain, 1, 0, maxCascadeHops: 1);
            double[] state = { 1.5, 1.0, 0.0 };
            double conserved = 2.5;
            OverflowStats first = redistributor.Redistribute(state, costs);
            AssertEqual(first.ResidualLoad, 0.5, "First residual is reported", 1e-12);
            AssertEqual(first.PendingResidual, 0.5, "Residual enters pending accumulator", 1e-12);
            AssertEqual(redistributor.PendingResidual, 0.5, "Redistributor exposes pending residual", 1e-12);
            AssertEqual(state[0], 1.0, "Origin remains clamped", 1e-12);
            AssertEqual(state[1], 1.0, "Neighbor remains clamped", 1e-12);
            AssertEqual(state.Sum() + first.PendingResidual, conserved, "State plus pending conserves load", 1e-12);

            // A second pass with no new capacity keeps the residual pending and creates no new overflow.
            OverflowStats second = redistributor.Redistribute(state, costs);
            AssertEqual(second.OverflowVolume, 0.0, "No new overflow on a clamped state", 1e-12);
            AssertEqual(second.ResidualLoad, 0.0, "No new residual generated", 1e-12);
            AssertEqual(second.PendingResidual, 0.5, "Pending residual remains conserved", 1e-12);
            AssertEqual(state.Sum() + second.PendingResidual, conserved, "State plus pending still conserves load", 1e-12);

            // Freeing the neighbor lets the carried residual be absorbed on the next pass.
            state[1] = 0.0;
            conserved = 1.5;
            OverflowStats third = redistributor.Redistribute(state, costs);
            AssertEqual(third.PendingResidual, 0.0, "Pending residual absorbed when capacity opens", 1e-12);
            AssertEqual(third.ResidualLoad, 0.0, "No new residual when carry is absorbed", 1e-12);
            AssertEqual(state[0], 1.0, "Origin unchanged during carry absorption", 1e-12);
            AssertEqual(state[1], 0.5, "Absorbed carry lands in the free neighbor", 1e-12);
            AssertEqual(state.Sum(), conserved, "Absorbed state restores the conserved total", 1e-12);

            // Saturated triangle keeps the residual pending without losing it.
            GraphLatticeTopology triangle = new GraphLatticeTopology(3, new[]
            {
                new GraphLatticeEdge(0, 1), new GraphLatticeEdge(1, 2), new GraphLatticeEdge(0, 2),
            });
            OverflowRedistributor full = new OverflowRedistributor(triangle, 1, 0, 3);
            double[] fullState = { 2.0, 1.0, 1.0 };
            OverflowStats fullFirst = full.Redistribute(fullState, new[] { 1.0, 1.0, 1.0 });
            AssertEqual(fullFirst.PendingResidual, 1.0, "Full graph reports pending residual", 1e-12);
            full.Redistribute(fullState, new[] { 1.0, 1.0, 1.0 });
            AssertEqual(full.PendingResidual, 1.0, "Full graph keeps residual pending", 1e-12);
            AssertEqual(fullState.Sum() + full.PendingResidual, 4.0, "Full graph state plus pending conserves total", 1e-12);
        }

        private static void TestCorrelatedShortcuts()
        {
            GraphLatticeTopology ring = GraphLatticeTopology.Ring(8);
            GraphLatticeSystem cluster = new GraphLatticeSystem(ring, 1, new NoFluxWaveLaw(), new StaticCostLaw(1.0),
                new GraphLatticeOptions
                {
                    CanonicalLoadChannel = 0,
                    Rewiring = new GraphLatticeRewiringOptions
                    {
                        Seed = 11, Every = 1, AddPerPass = 1, MaxAddedEdges = 1, ShortcutWeight = 1.5,
                        Mode = GraphLatticeShortcutMode.Clustering, EnergyWeight = 1.0, ForceWeight = 0.0,
                    },
                });
            cluster.SetNodeState(0, new VecN(0.5));
            cluster.SetNodeState(3, new VecN(0.4));
            cluster.Step(0.05);
            Assert(cluster.ShortcutEdgeCount == 1, "Clustering selects one shortcut.");
            int clusterEdge = -1;
            for (int e = 0; e < cluster.Topology.EdgeCount; e++) if (cluster.IsShortcutEdge(e)) clusterEdge = e;
            Assert(clusterEdge >= 0, "Shortcut edge marked.");
            int a = cluster.Topology.EdgeA[clusterEdge], b = cluster.Topology.EdgeB[clusterEdge];
            Assert(a == 0 && b == 3, $"Clustering links the two highest-energy nodes (got {a},{b}).");
            AssertEqual(cluster.Topology.GetBaseWeight(clusterEdge), 1.5, "Shortcut carries configured weight", 1e-15);

            GraphLatticeSystem spread = new GraphLatticeSystem(ring, 1, new NoFluxWaveLaw(), new StaticCostLaw(1.0),
                new GraphLatticeOptions
                {
                    CanonicalLoadChannel = 0,
                    Rewiring = new GraphLatticeRewiringOptions
                    {
                        Seed = 12, Every = 1, AddPerPass = 1, MaxAddedEdges = 1,
                        Mode = GraphLatticeShortcutMode.Spreading, EnergyWeight = 1.0, ForceWeight = 0.0,
                    },
                });
            spread.SetNodeState(0, new VecN(0.5));
            spread.Step(0.05);
            Assert(spread.ShortcutEdgeCount == 1, "Spreading selects one shortcut.");
            int spreadEdge = -1;
            for (int e = 0; e < spread.Topology.EdgeCount; e++) if (spread.IsShortcutEdge(e)) spreadEdge = e;
            Assert(spreadEdge >= 0, "Spread shortcut marked.");
            int sa = spread.Topology.EdgeA[spreadEdge], sb = spread.Topology.EdgeB[spreadEdge];
            Assert(sa == 0 && sb == 2, $"Spreading links the high-energy node to the nearest low-energy node (got {sa},{sb}).");

            // Spreading must not jump to the most distant zero-energy node when lower-energy nodes sit nearby.
            GraphLatticeSystem spreadNear = new GraphLatticeSystem(ring, 1, new NoFluxWaveLaw(), new StaticCostLaw(1.0),
                new GraphLatticeOptions
                {
                    CanonicalLoadChannel = 0,
                    Rewiring = new GraphLatticeRewiringOptions
                    {
                        Seed = 12, Every = 1, AddPerPass = 1, MaxAddedEdges = 1,
                        Mode = GraphLatticeShortcutMode.Spreading, EnergyWeight = 1.0, ForceWeight = 0.0,
                    },
                });
            spreadNear.SetNodeState(0, new VecN(0.9));
            spreadNear.SetNodeState(2, new VecN(0.05));
            spreadNear.SetNodeState(6, new VecN(0.05));
            spreadNear.Step(0.05);
            int nearEdge = -1;
            for (int e = 0; e < spreadNear.Topology.EdgeCount; e++) if (spreadNear.IsShortcutEdge(e)) nearEdge = e;
            Assert(nearEdge >= 0, "Spreading near shortcut marked.");
            int na = spreadNear.Topology.EdgeA[nearEdge], nb = spreadNear.Topology.EdgeB[nearEdge];
            Assert(na == 0 && nb == 2, $"Spreading prefers a nearby low-energy node over a distant zero-energy node (got {na},{nb}).");

            // Pruning: inactive shortcuts expire at the threshold and the cap stays enforced.
            GraphLatticeSystem pruned = new GraphLatticeSystem(ring, 1, new NoFluxWaveLaw(), new StaticCostLaw(1.0),
                new GraphLatticeOptions
                {
                    CanonicalLoadChannel = 0,
                    Rewiring = new GraphLatticeRewiringOptions
                    {
                        Seed = 21, Every = 1, AddPerPass = 1, MaxAddedEdges = 1, PruneThreshold = 1e-6,
                    },
                });
            pruned.SetNodeState(0, new VecN(0.5));
            for (int step = 0; step < 5; step++) pruned.Step(0.05);
            Assert(pruned.ShortcutEdgeCount <= 1, "Pruning respects the shortcut cap.");
            Assert(pruned.ShortcutPrunedCount >= 2, $"Inactive shortcuts are pruned repeatedly (got {pruned.ShortcutPrunedCount}).");
            Assert(pruned.Topology.EdgeCount == ring.EdgeCount + pruned.ShortcutEdgeCount, "Base edges remain after pruning.");
            Assert(pruned.Topology.HasLayoutPositions, "Pruning preserves layout coordinates.");

            GraphLatticeSystem aged = new GraphLatticeSystem(ring, 1, new NoFluxWaveLaw(), new StaticCostLaw(1.0),
                new GraphLatticeOptions
                {
                    CanonicalLoadChannel = 0,
                    Rewiring = new GraphLatticeRewiringOptions
                    {
                        Seed = 22, Every = 1, AddPerPass = 1, MaxAddedEdges = 1, MaxAgeTicks = 2,
                    },
                });
            aged.SetNodeState(0, new VecN(0.5));
            for (int step = 0; step < 8; step++) aged.Step(0.05);
            Assert(aged.ShortcutPrunedCount > 0 && aged.ShortcutEdgeCount <= 1, "Age pruning expires old shortcuts and respects the cap.");

            // A law-declared affinity drives selection when the config mode is omitted.
            GraphLatticeSystem lawDriven = new GraphLatticeSystem(ring, 1, new ClusteringNoFluxLaw(), new StaticCostLaw(1.0),
                new GraphLatticeOptions
                {
                    CanonicalLoadChannel = 0,
                    Rewiring = new GraphLatticeRewiringOptions
                    {
                        Seed = 23, Every = 1, AddPerPass = 1, MaxAddedEdges = 1, EnergyWeight = 1.0, ForceWeight = 0.0,
                    },
                });
            lawDriven.SetNodeState(0, new VecN(0.5));
            lawDriven.SetNodeState(3, new VecN(0.4));
            lawDriven.Step(0.05);
            int lawEdge = -1;
            for (int e = 0; e < lawDriven.Topology.EdgeCount; e++) if (lawDriven.IsShortcutEdge(e)) lawEdge = e;
            Assert(lawEdge >= 0 && lawDriven.Topology.EdgeA[lawEdge] == 0 && lawDriven.Topology.EdgeB[lawEdge] == 3,
                "Law-declared clustering affinity selects the hot pair.");
            Assert(((IWaveLaw)new LinearWaveLaw()).ShortcutAffinity.Mode == GraphLatticeShortcutMode.Uniform,
                "Built-in wave laws default to neutral uniform affinity.");

            AssertThrows<ArgumentOutOfRangeException>(
                () => new GraphLatticeSystem(ring, 1, new NoFluxWaveLaw(), new StaticCostLaw(),
                    new GraphLatticeOptions { Rewiring = new GraphLatticeRewiringOptions { Mode = (GraphLatticeShortcutMode)99 } }),
                "Invalid correlation mode is rejected.");

            string dir = TempDir();
            try
            {
                string json = """
                    {
                      "module": "graphlattice",
                      "dimensions": 1,
                      "dt": 0.05,
                      "steps": 8,
                      "seed": 77,
                      "outputDir": "out",
                      "runName": "corr",
                      "format": "csv",
                      "diagnosticsEvery": 1,
                      "laws": { "wave": "linear", "routingCost": "static" },
                      "topology": { "kind": "ring", "nodes": 8 },
                      "lattice": {
                        "initialAmplitude": 0.05,
                        "rewiring": {
                          "every": 2, "addPerPass": 1, "maxAddedEdges": 3,
                          "correlation": "cluster", "forceWeight": 0.5, "energyWeight": 0.25,
                          "pruneThreshold": 0.02, "maxAgeTicks": 7
                        }
                      }
                    }
                    """;
                SimConfig parsed = SimConfig.Parse(json);
                GraphLatticeRewiringOptions options = parsed.GraphLattice!.Options.Rewiring!;
                Assert(options.Mode == GraphLatticeShortcutMode.Clustering && options.ForceWeight == 0.5 &&
                       options.EnergyWeight == 0.25 && options.PruneThreshold == 0.02 && options.MaxAgeTicks == 7,
                    "Correlated rewiring config parses all fields.");
                SimConfig spreadConfig = SimConfig.Parse(json.Replace("\"correlation\": \"cluster\"", "\"correlation\": \"spread\"", StringComparison.Ordinal));
                Assert(spreadConfig.GraphLattice!.Options.Rewiring!.Mode == GraphLatticeShortcutMode.Spreading &&
                       spreadConfig.GraphLattice.ConfigHash != parsed.GraphLattice.ConfigHash,
                    "Correlation mode participates in the config hash.");
                AssertThrows<SimConfigException>(() => SimConfig.Parse(json.Replace("\"correlation\": \"cluster\"", "\"correlation\": \"sideways\"", StringComparison.Ordinal)),
                    "Unknown correlation rejected.");
                AssertThrows<SimConfigException>(() => SimConfig.Parse(json.Replace("\"forceWeight\": 0.5", "\"forceWeight\": -1", StringComparison.Ordinal)),
                    "Negative force weight rejected.");
                AssertThrows<SimConfigException>(() => SimConfig.Parse(json.Replace("\"pruneThreshold\": 0.02", "\"pruneThreshold\": -1", StringComparison.Ordinal)),
                    "Negative prune threshold rejected.");
                string configPath = Path.Combine(dir, "corr.json");
                File.WriteAllText(configPath, json);
                SimRunResult result = SimRunner.Run(configPath, dir);
                using JsonDocument meta = JsonDocument.Parse(File.ReadAllText(result.MetadataPath));
                JsonElement rewiring = meta.RootElement.GetProperty("rewiring");
                Assert(rewiring.GetProperty("correlation").GetString() == "cluster", "Metadata records correlation mode.");
                AssertEqual(rewiring.GetProperty("forceWeight").GetDouble(), 0.5, "Metadata records force weight", 1e-15);
                AssertEqual(rewiring.GetProperty("pruneThreshold").GetDouble(), 0.02, "Metadata records prune threshold", 1e-15);
                Assert(rewiring.TryGetProperty("shortcutPrunedEdges", out _), "Metadata records pruned shortcut count.");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestEnergyAndNormDiagnostics()
        {
            // Second-order ring mode: full wave energy is finite and approximately conserved; norm matches state.
            const int nodes = 16;
            GraphLatticeTopology ring = GraphLatticeTopology.Ring(nodes);
            double k = 2.0 * Math.PI / nodes;
            GraphLatticeSystem second = new GraphLatticeSystem(ring, 2, new SecondOrderWaveLaw(1.0), new StaticCostLaw(1.0));
            for (int node = 0; node < nodes; node++)
            {
                VecN state = new VecN(2);
                state[0] = 0.02 * Math.Cos(k * node);
                second.SetNodeState(node, state);
            }
            double initialEnergy = second.Diagnostics().WaveEnergy;
            Assert(double.IsFinite(initialEnergy) && initialEnergy > 0.0, "Second-order law reports full wave energy.");
            AssertEqual(second.Diagnostics().NormSquared, 0.5 * 0.02 * 0.02 * nodes, "Initial norm matches state squares", 1e-14);
            List<GraphLatticeDiagnostics> secondDiag = second.Simulate(0.05, 40, 10);
            foreach (GraphLatticeDiagnostics diag in secondDiag)
            {
                Assert(double.IsFinite(diag.WaveEnergy), "Second-order energy stays finite.");
                Assert(Math.Abs(diag.WaveEnergy - initialEnergy) <= 1e-3 * initialEnergy,
                    $"Second-order wave energy is conserved ({diag.WaveEnergy} vs {initialEnergy}).");
            }
            double finalNorm = 0.0;
            for (int node = 0; node < nodes; node++)
            {
                VecN state = second.GetNodeState(node);
                finalNorm += state[0] * state[0] + state[1] * state[1];
            }
            AssertEqual(secondDiag[secondDiag.Count - 1].NormSquared, finalNorm, "Norm squared matches state squares", 1e-12);

            // Complex NLS energy is sum |psi|^2 and equals the minimal norm field.
            GraphLatticeSystem nls = new GraphLatticeSystem(ring, 2, new ComplexNlsWaveLaw(1.911, 0.0), new StaticCostLaw(1.0));
            nls.SetNodeState(0, new VecN(0.4, 0.0));
            nls.Step(0.02);
            GraphLatticeDiagnostics nlsDiag = nls.Diagnostics();
            double nlsNorm = 0.0;
            for (int node = 0; node < nodes; node++)
            {
                VecN state = nls.GetNodeState(node);
                nlsNorm += state[0] * state[0] + state[1] * state[1];
            }
            Assert(double.IsFinite(nlsDiag.WaveEnergy) && nlsDiag.WaveEnergy > 0.0, "Complex NLS reports energy.");
            AssertEqual(nlsDiag.WaveEnergy, nlsNorm, "NLS energy is the pair norm sum", 1e-12);
            AssertEqual(nlsDiag.NormSquared, nlsNorm, "NLS minimal norm field matches state squares", 1e-12);

            // A law with no defined energy still supplies the minimal norm field.
            GraphLatticeSystem fluxOnly = new GraphLatticeSystem(ring, 1, new FirstOrderEdgeFluxWaveLaw(1.0), new StaticCostLaw(1.0));
            fluxOnly.SetNodeState(0, new VecN(0.5));
            GraphLatticeDiagnostics fluxDiag = fluxOnly.Diagnostics();
            Assert(double.IsNaN(fluxDiag.WaveEnergy), "Law without energy definition reports NaN wave energy.");
            AssertEqual(fluxDiag.NormSquared, 0.25, "Minimal norm field is always available", 1e-15);
            GraphLatticeRunMetrics metrics = GraphLatticeAnalysis.FromDiagnostics(new List<GraphLatticeDiagnostics> { fluxDiag }, 0.05);
            AssertEqual(metrics.FinalNormSquared, 0.25, "Metrics carry final norm squared", 1e-15);
            Assert(double.IsNaN(metrics.FinalWaveEnergy), "Metrics keep NaN wave energy for non-energy laws.");
            GraphLatticeRunMetrics secondMetrics = GraphLatticeAnalysis.FromDiagnostics(secondDiag, 0.05);
            AssertEqual(secondMetrics.FinalWaveEnergy, secondDiag[secondDiag.Count - 1].WaveEnergy,
                "Metrics carry final wave energy", 1e-15);
        }

        private static void TestDirectLinearSolve()
        {
            CgResult direct = BiConjugateGradientStabilized.Solve(
                v => new[] { 2.0 * v[0] + v[1], 3.0 * v[1] }, new[] { 4.0, 6.0 }, 1e-13, 100);
            Assert(direct.Converged, "BiCGSTAB solves a nonsymmetric 2x2 system.");
            AssertEqual(direct.Solution[0], 1.0, "Direct solve x0", 1e-11);
            AssertEqual(direct.Solution[1], 2.0, "Direct solve x1", 1e-11);

            GraphLatticeTopology ring = GraphLatticeTopology.Ring(24);
            QuantumLatticeSystem quantum = new QuantumLatticeSystem(ring, coupling: 1.0, hbar: 1.0);
            quantum.SetAmplitude(0, new Complex(1.0, 0.0));
            double before = quantum.NormSquared();
            quantum.Advance(0.2, 10);
            AssertEqual(quantum.NormSquared(), before, "Direct CN solve keeps the quantum state unitary at larger dt", 1e-10);
            double energy = quantum.ExpectationEnergy();
            Assert(double.IsFinite(energy), "Quantum energy finite after direct CN solve.");
        }

        private static void TestStabilityBound()
        {
            GraphLatticeTopology ring = GraphLatticeTopology.Ring(8);
            GraphLatticeSystem linear = new GraphLatticeSystem(ring, 1, new LinearWaveLaw(1.0), new StaticCostLaw(1.0));
            linear.SetNodeState(0, new VecN(0.1));
            AssertThrows<SimulationException>(() => linear.Step(2.0), "Unstable linear dt is rejected before stepping.");
            AssertThrows<SimulationException>(() => linear.Simulate(2.0, 3, 1), "Unstable linear dt is rejected by Simulate.");
            Assert(linear.StepCount == 0 && linear.GetNodeState(0)[0] == 0.1,
                "Rejected unstable step leaves state and step count untouched.");
            AssertThrows<SimulationException>(() => linear.Step(1.0), "Equality at the strict CFL boundary is rejected.");
            linear.Step(0.5);
            Assert(linear.StepCount == 1, "A stable linear step succeeds.");

            // A triangle's normalized Laplacian spectral radius is 1.5, so dt = 1.0 is stable even though the
            // conservative Gershgorin bound 2 would reject it.
            GraphLatticeTopology triangle = new GraphLatticeTopology(3, new[]
            {
                new GraphLatticeEdge(0, 1), new GraphLatticeEdge(1, 2), new GraphLatticeEdge(0, 2),
            });
            double[] triangleWeights = new double[3];
            double[] triangleDegree = new double[3];
            for (int e = 0; e < 3; e++)
            {
                triangleWeights[e] = triangle.BaseWeights[e];
                triangleDegree[triangle.EdgeA[e]] += triangleWeights[e];
                triangleDegree[triangle.EdgeB[e]] += triangleWeights[e];
            }
            double maxDegree = Math.Max(triangleDegree[0], Math.Max(triangleDegree[1], triangleDegree[2]));
            for (int e = 0; e < 3; e++) triangleWeights[e] /= maxDegree;
            AssertEqual(GraphLatticeStability.EstimateLambdaMax(triangle, triangleWeights), 1.5,
                "Triangle Laplacian spectral radius estimate", 1e-6);
            GraphLatticeSystem triangleSystem = new GraphLatticeSystem(triangle, 1, new LinearWaveLaw(1.0), new StaticCostLaw(1.0));
            triangleSystem.SetNodeState(0, new VecN(0.1));
            triangleSystem.Step(1.0);
            Assert(triangleSystem.StepCount == 1, "Triangle accepts dt = 1.0 below its actual spectral limit.");
            AssertThrows<SimulationException>(() => triangleSystem.Step(1.4), "Triangle rejects a step beyond its actual limit.");

            GraphLatticeSystem secondOrder = new GraphLatticeSystem(ring, 2, new SecondOrderWaveLaw(1.0), new StaticCostLaw(1.0));
            secondOrder.SetNodeState(0, new VecN(0.1, 0.0));
            AssertThrows<SimulationException>(() => secondOrder.Step(1.5),
                "Second-order wave rejects dt beyond 2/sqrt(rate*lambdaMax).");
            secondOrder.Step(1.0);
            Assert(secondOrder.StepCount == 1, "Second-order wave accepts a step below its stability bound.");

            GraphLatticeSystem nonlinear = new GraphLatticeSystem(ring, 1, new NonlinearLocalPotentialWaveLaw(1.0, 2.0),
                new StaticCostLaw(1.0));
            nonlinear.SetNodeState(0, new VecN(0.1));
            AssertThrows<SimulationException>(() => nonlinear.Step(2.0), "Nonlinear local-potential wave rejects unstable dt.");
            GraphLatticeSystem nls = new GraphLatticeSystem(ring, 2, new ComplexNlsWaveLaw(1.0, 0.0), new StaticCostLaw(1.0));
            nls.SetNodeState(0, new VecN(0.1, 0.0));
            AssertThrows<SimulationException>(() => nls.Step(2.0), "Complex NLS wave rejects unstable dt.");

            string unstable = """
                {
                  "module": "graphlattice", "dimensions": 1, "dt": 2.0, "steps": 4, "seed": 7,
                  "outputDir": "out", "runName": "cfl", "format": "csv", "diagnosticsEvery": 1,
                  "laws": { "wave": "linear", "routingCost": "static" },
                  "lawParameters": { "wave": { "rate": 1.0 } },
                  "topology": { "kind": "ring", "nodes": 8 },
                  "lattice": { "initialAmplitude": 0.05 }
                }
                """;
            AssertThrows<SimConfigException>(() => SimConfig.Parse(unstable), "Config rejects an unstable wave time step.");
            SimConfig stable = SimConfig.Parse(unstable.Replace("\"dt\": 2.0", "\"dt\": 0.5", StringComparison.Ordinal));
            Assert(stable.Dt == 0.5 && stable.GraphLattice!.ConfigHash.Length == 64, "Config accepts a stable time step.");
            string secondUnstable = unstable
                .Replace("\"dimensions\": 1", "\"dimensions\": 2", StringComparison.Ordinal)
                .Replace("\"wave\": \"linear\"", "\"wave\": \"second-order\"", StringComparison.Ordinal);
            AssertThrows<SimConfigException>(() => SimConfig.Parse(secondUnstable), "Config rejects an unstable second-order step.");
        }

        private sealed class NoFluxWaveLaw : IWaveLaw
        {
            public string Name => "no-flux";
            public IReadOnlyDictionary<string, double> Parameters { get; } = new Dictionary<string, double>();
            public void ComputeFlux(WaveLawContext context, double[] edgeFlux) { }
        }

        private sealed class ClusteringNoFluxLaw : IWaveLaw
        {
            public string Name => "clustering-no-flux";
            public IReadOnlyDictionary<string, double> Parameters { get; } = new Dictionary<string, double>();
            public ShortcutAffinity ShortcutAffinity => new ShortcutAffinity(GraphLatticeShortcutMode.Clustering, 2.0);
            public void ComputeFlux(WaveLawContext context, double[] edgeFlux) { }
        }
    }
}
