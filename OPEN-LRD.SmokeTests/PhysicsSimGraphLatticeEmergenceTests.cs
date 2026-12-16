using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OPEN_LRD.PhysicsSim;
using OPEN_LRD.PhysicsSim.Headless;
using OPEN_LRD.PhysicsSim.Output;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PhysicsSimGraphLatticeEmergenceTests
    {
        public static void RunAll()
        {
            Run("Graph lattice new topologies cover triangular, cubic, Platonic skeletons, and geodesic subdivision", TestNewTopologies);
            Run("Graph lattice node noise is deterministic, scheduled, masked, and clamped", TestNodeNoise);
            Run("Graph lattice edge-cost noise is opt-in, deterministic, clamped, and does not mutate topology weights", TestEdgeNoise);
            Run("Graph lattice spatial correlation smooths noise deterministically over topology adjacency", TestSpatialCorrelation);
            Run("Graph lattice emergence analyzer classifies stable, front, cyclic, and mixed structure with precursors", TestEmergenceAnalyzer);
            Run("Graph lattice headless emergence trace is emitted only for non-none classification with metadata", TestEmergenceHeadless);
            Run("Graph lattice sweep supports string and boolean axes and emergence summary columns", TestSweepTypedAxes);
        }

        private static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "lrd-gl-em-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void Cleanup(string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        private static GraphLatticeSystem ZeroWaveSystem(GraphLatticeTopology topology, int dimension,
            GraphLatticeOptions? options = null)
        {
            return new GraphLatticeSystem(topology, dimension, new ZeroWaveLaw(), new StaticCostLaw(1.0), options);
        }

        private static void SetLoad(GraphLatticeSystem system, int node, double load)
        {
            VecN state = new VecN(system.Dimension);
            state[0] = load;
            system.SetNodeState(node, state);
        }

        private static void AssertSameState(GraphLatticeSystem a, GraphLatticeSystem b, string label)
        {
            Assert(a.Topology.NodeCount == b.Topology.NodeCount, label + ": node count.");
            for (int node = 0; node < a.Topology.NodeCount; node++)
            {
                VecN sa = a.GetNodeState(node), sb = b.GetNodeState(node);
                for (int c = 0; c < a.Dimension; c++)
                    Assert(sa[c] == sb[c], $"{label}: node {node} component {c} differs ({sa[c]} vs {sb[c]}).");
            }
        }

        private static bool StatesDiffer(GraphLatticeSystem a, GraphLatticeSystem b)
        {
            for (int node = 0; node < a.Topology.NodeCount; node++)
            {
                VecN sa = a.GetNodeState(node), sb = b.GetNodeState(node);
                for (int c = 0; c < a.Dimension; c++) if (sa[c] != sb[c]) return true;
            }
            return false;
        }

        private static string TopologyConfig(string topologyJson) => """
            {
              "module": "graphlattice",
              "dimensions": 2,
              "dt": 0.05,
              "steps": 1,
              "seed": 3,
              "outputDir": "out",
              "runName": "topo",
              "format": "csv",
              "diagnosticsEvery": 1,
              "laws": { "wave": "linear", "routingCost": "static" },
              "topology": __TOPOLOGY__
            }
            """.Replace("__TOPOLOGY__", topologyJson, StringComparison.Ordinal);

        private static void TestNewTopologies()
        {
            GraphLatticeTopology triangular = GraphLatticeTopology.Triangular(3, 4);
            Assert(triangular.NodeCount == 12 && triangular.EdgeCount == 23, $"Triangular counts: {triangular.NodeCount}/{triangular.EdgeCount}.");
            Assert(triangular.LayoutDimension == 2 && triangular.HasLayoutPositions, "Triangular layout.");
            for (int e = 0; e < triangular.EdgeCount; e++)
            {
                VecN a = triangular.GetLayoutPosition(triangular.EdgeA[e]);
                VecN b = triangular.GetLayoutPosition(triangular.EdgeB[e]);
                double dx = a[0] - b[0], dy = a[1] - b[1];
                AssertEqual(Math.Sqrt(dx * dx + dy * dy), 1.0, "Triangular edge spacing", 1e-9);
            }
            GraphLatticeTopology triangularPeriodic = GraphLatticeTopology.Triangular(4, 5, periodic: true);
            Assert(triangularPeriodic.NodeCount == 20 && triangularPeriodic.EdgeCount == 60,
                $"Periodic triangular counts: {triangularPeriodic.NodeCount}/{triangularPeriodic.EdgeCount}.");
            for (int node = 0; node < triangularPeriodic.NodeCount; node++)
                Assert(triangularPeriodic.Degree(node) == 6, "Periodic triangular is 6-regular.");

            GraphLatticeTopology cubic = GraphLatticeTopology.Cubic(3, 3, 3);
            Assert(cubic.NodeCount == 27 && cubic.EdgeCount == 54, $"Cubic counts: {cubic.NodeCount}/{cubic.EdgeCount}.");
            Assert(cubic.LayoutDimension == 3, "Cubic layout dimension.");
            for (int e = 0; e < cubic.EdgeCount; e++)
            {
                VecN a = cubic.GetLayoutPosition(cubic.EdgeA[e]);
                VecN b = cubic.GetLayoutPosition(cubic.EdgeB[e]);
                double dx = a[0] - b[0], dy = a[1] - b[1], dz = a[2] - b[2];
                AssertEqual(Math.Sqrt(dx * dx + dy * dy + dz * dz), 1.0, "Cubic edge spacing", 1e-9);
            }
            GraphLatticeTopology cubicPeriodic = GraphLatticeTopology.Cubic(3, 3, 3, periodic: true);
            Assert(cubicPeriodic.EdgeCount == 81, $"Periodic cubic edges: {cubicPeriodic.EdgeCount}.");
            for (int node = 0; node < cubicPeriodic.NodeCount; node++)
                Assert(cubicPeriodic.Degree(node) == 6, "Periodic cubic is 6-regular.");

            GraphLatticeTopology octahedron = GraphLatticeTopology.Octahedron();
            Assert(octahedron.NodeCount == 6 && octahedron.EdgeCount == 12, "Octahedron skeleton counts.");
            for (int node = 0; node < octahedron.NodeCount; node++)
            {
                Assert(octahedron.Degree(node) == 4, "Octahedron degree 4.");
                VecN p = octahedron.GetLayoutPosition(node);
                AssertEqual(Math.Sqrt(p[0] * p[0] + p[1] * p[1] + p[2] * p[2]), 1.0, "Octahedron unit radius", 1e-9);
            }
            GraphLatticeTopology icosahedron = GraphLatticeTopology.Icosahedron();
            Assert(icosahedron.NodeCount == 12 && icosahedron.EdgeCount == 30, "Icosahedron skeleton counts.");
            for (int node = 0; node < icosahedron.NodeCount; node++)
            {
                Assert(icosahedron.Degree(node) == 5, "Icosahedron degree 5.");
                VecN p = icosahedron.GetLayoutPosition(node);
                AssertEqual(Math.Sqrt(p[0] * p[0] + p[1] * p[1] + p[2] * p[2]), 1.0, "Icosahedron unit radius", 1e-9);
            }
            GraphLatticeTopology dodecahedron = GraphLatticeTopology.Dodecahedron();
            Assert(dodecahedron.NodeCount == 20 && dodecahedron.EdgeCount == 30, "Dodecahedron skeleton counts.");
            for (int node = 0; node < dodecahedron.NodeCount; node++)
            {
                Assert(dodecahedron.Degree(node) == 3, "Dodecahedron degree 3.");
                VecN p = dodecahedron.GetLayoutPosition(node);
                AssertEqual(Math.Sqrt(p[0] * p[0] + p[1] * p[1] + p[2] * p[2]), 1.0, "Dodecahedron unit radius", 1e-9);
            }

            GraphLatticeTopology octa2 = GraphLatticeTopology.Octahedron(2);
            GraphLatticeTopology octa2b = GraphLatticeTopology.Octahedron(2);
            Assert(octa2.NodeCount == 18 && octa2.EdgeCount == 48, $"Octahedron freq 2 counts: {octa2.NodeCount}/{octa2.EdgeCount}.");
            Assert(octa2.EdgeCount == octa2b.EdgeCount, "Octahedron subdivision deterministic edges.");
            for (int e = 0; e < octa2.EdgeCount; e++)
                Assert(octa2.EdgeA[e] == octa2b.EdgeA[e] && octa2.EdgeB[e] == octa2b.EdgeB[e], "Subdivision edge deterministic.");
            for (int node = 0; node < octa2.NodeCount; node++)
            {
                VecN p = octa2.GetLayoutPosition(node);
                AssertEqual(Math.Sqrt(p[0] * p[0] + p[1] * p[1] + p[2] * p[2]), 1.0, "Subdivided octahedron unit radius", 1e-8);
            }
            GraphLatticeTopology octa3 = GraphLatticeTopology.Octahedron(3);
            Assert(octa3.NodeCount == 38 && octa3.EdgeCount == 108, $"Octahedron freq 3 counts: {octa3.NodeCount}/{octa3.EdgeCount}.");
            GraphLatticeTopology icosa2 = GraphLatticeTopology.Icosahedron(2);
            Assert(icosa2.NodeCount == 42 && icosa2.EdgeCount == 120, $"Icosahedron freq 2 counts: {icosa2.NodeCount}/{icosa2.EdgeCount}.");
            GraphLatticeTopology icosa3 = GraphLatticeTopology.Icosahedron(3);
            Assert(icosa3.NodeCount == 92 && icosa3.EdgeCount == 270, $"Icosahedron freq 3 counts: {icosa3.NodeCount}/{icosa3.EdgeCount}.");
            for (int node = 0; node < icosa2.NodeCount; node++)
            {
                VecN p = icosa2.GetLayoutPosition(node);
                AssertEqual(Math.Sqrt(p[0] * p[0] + p[1] * p[1] + p[2] * p[2]), 1.0, "Subdivided icosahedron unit radius", 1e-8);
            }
            AssertThrows<ArgumentOutOfRangeException>(() => GraphLatticeTopology.Octahedron(0), "Octahedron frequency must be positive.");
            AssertThrows<ArgumentOutOfRangeException>(() => GraphLatticeTopology.Triangular(1, 3), "Triangular rows must be at least 2.");

            SimConfig triangularConfig = SimConfig.Parse(TopologyConfig(
                """{ "kind": "triangular", "rows": 3, "columns": 4, "periodic": true }"""));
            Assert(triangularConfig.GraphLattice!.TopologyKind == "triangular" && triangularConfig.GraphLattice.Topology.EdgeCount == 36,
                "Triangular config parses with periodic wrap.");
            SimConfig cubicConfig = SimConfig.Parse(TopologyConfig(
                """{ "kind": "cubic", "rows": 2, "columns": 3, "depth": 4, "periodic": false }"""));
            Assert(cubicConfig.GraphLattice!.Topology.NodeCount == 24, "Cubic config parses.");
            SimConfig octaConfig = SimConfig.Parse(TopologyConfig("""{ "kind": "octahedron", "frequency": 2 }"""));
            Assert(octaConfig.GraphLattice!.Topology.NodeCount == 18, "Octahedron config parses frequency.");
            SimConfig icosaConfig = SimConfig.Parse(TopologyConfig("""{ "kind": "icosahedron", "frequency": 2 }"""));
            Assert(icosaConfig.GraphLattice!.Topology.NodeCount == 42, "Icosahedron config parses frequency.");
            SimConfig dodecaConfig = SimConfig.Parse(TopologyConfig("""{ "kind": "dodecahedron" }"""));
            Assert(dodecaConfig.GraphLattice!.Topology.NodeCount == 20, "Dodecahedron config parses.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(TopologyConfig("""{ "kind": "dodecahedron", "frequency": 2 }""")),
                "Dodecahedron rejects subdivision.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(TopologyConfig("""{ "kind": "cubic", "rows": 2, "columns": 2 }""")),
                "Cubic requires depth.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(TopologyConfig("""{ "kind": "octahedron", "frequency": 0 }""")),
                "Octahedron frequency must be at least 1.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(TopologyConfig("""{ "kind": "triangular", "rows": 1, "columns": 3 }""")),
                "Triangular requires at least two rows.");
        }

        private static GraphLatticeOptions NodeNoiseOptions(ulong seed, GraphLatticeNodeStateNoiseOptions nodeState,
            int warmup = 0, int ramp = 0)
        {
            return new GraphLatticeOptions
            {
                Noise = new GraphLatticeNoiseOptions
                {
                    Seed = seed,
                    WarmupSteps = warmup,
                    RampSteps = ramp,
                    NodeState = nodeState,
                },
            };
        }

        private static void TestNodeNoise()
        {
            GraphLatticeTopology topology = GraphLatticeTopology.SquareLattice(4, 4);
            GraphLatticeNodeStateNoiseOptions initialAndPerStep = new GraphLatticeNodeStateNoiseOptions
            {
                Mode = GraphLatticeNodeNoiseMode.InitialAndPerStep,
                Amplitude = 0.05,
                Every = 1,
            };
            GraphLatticeSystem a1 = ZeroWaveSystem(topology, 2, NodeNoiseOptions(42, initialAndPerStep));
            GraphLatticeSystem a2 = ZeroWaveSystem(topology, 2, NodeNoiseOptions(42, initialAndPerStep));
            GraphLatticeSystem b = ZeroWaveSystem(topology, 2, NodeNoiseOptions(43, initialAndPerStep));
            for (int step = 0; step < 3; step++)
            {
                a1.Step(0.05);
                a2.Step(0.05);
                b.Step(0.05);
            }
            AssertSameState(a1, a2, "node noise deterministic");
            Assert(StatesDiffer(a1, b), "different noise seed changes node states.");
            bool anyNonZero = false;
            for (int node = 0; node < topology.NodeCount; node++)
                if (Math.Abs(a1.GetSignedLoad(node)) > 0.0) anyNonZero = true;
            Assert(anyNonZero, "node noise perturbs zero state.");

            GraphLatticeNodeStateNoiseOptions initialOnly = new GraphLatticeNodeStateNoiseOptions
            {
                Mode = GraphLatticeNodeNoiseMode.Initial,
                Amplitude = 0.08,
            };
            GraphLatticeSystem initial = ZeroWaveSystem(topology, 2, NodeNoiseOptions(7, initialOnly));
            initial.Step(0.05);
            double[] afterFirst = new double[topology.NodeCount];
            for (int node = 0; node < topology.NodeCount; node++) afterFirst[node] = initial.GetSignedLoad(node);
            initial.Step(0.05);
            for (int node = 0; node < topology.NodeCount; node++)
                AssertEqual(initial.GetSignedLoad(node), afterFirst[node], "initial-only noise does not repeat", 0.0);

            GraphLatticeNodeStateNoiseOptions perStepEvery2 = new GraphLatticeNodeStateNoiseOptions
            {
                Mode = GraphLatticeNodeNoiseMode.PerStep,
                Amplitude = 0.08,
                Every = 2,
            };
            GraphLatticeSystem scheduled = ZeroWaveSystem(topology, 2, NodeNoiseOptions(9, perStepEvery2));
            scheduled.Step(0.05);
            double[] afterStep1 = new double[topology.NodeCount];
            for (int node = 0; node < topology.NodeCount; node++) afterStep1[node] = scheduled.GetSignedLoad(node);
            Assert(afterStep1.Any(value => Math.Abs(value) > 1e-12), "per-step noise injects on scheduled tick.");
            scheduled.Step(0.05);
            for (int node = 0; node < topology.NodeCount; node++)
                AssertEqual(scheduled.GetSignedLoad(node), afterStep1[node], "per-step noise skipped off-interval", 0.0);
            scheduled.Step(0.05);
            bool changed = false;
            for (int node = 0; node < topology.NodeCount; node++)
                if (Math.Abs(scheduled.GetSignedLoad(node) - afterStep1[node]) > 1e-12) changed = true;
            Assert(changed, "per-step noise resumes on the next interval.");

            GraphLatticeNodeStateNoiseOptions componentMask = new GraphLatticeNodeStateNoiseOptions
            {
                Mode = GraphLatticeNodeNoiseMode.Initial,
                Amplitude = 0.1,
                Components = new[] { 0 },
                ClampLoad = true,
            };
            GraphLatticeSystem masked = ZeroWaveSystem(GraphLatticeTopology.Chain(4), 3, NodeNoiseOptions(11, componentMask));
            masked.Step(0.05);
            bool perturbed = false;
            for (int node = 0; node < 4; node++)
            {
                VecN state = masked.GetNodeState(node);
                if (Math.Abs(state[0]) > 0.0) perturbed = true;
                AssertEqual(state[1], 0.0, "unmasked component 1 stays zero", 0.0);
                AssertEqual(state[2], 0.0, "unmasked component 2 stays zero", 0.0);
            }
            Assert(perturbed, "component mask perturbs selected component.");

            GraphLatticeNodeStateNoiseOptions huge = new GraphLatticeNodeStateNoiseOptions
            {
                Mode = GraphLatticeNodeNoiseMode.InitialAndPerStep,
                Amplitude = 10.0,
                ClampLoad = true,
            };
            GraphLatticeSystem clamped = ZeroWaveSystem(GraphLatticeTopology.Chain(8), 2, NodeNoiseOptions(13, huge));
            clamped.Step(0.05);
            for (int node = 0; node < 8; node++)
            {
                double load = clamped.GetSignedLoad(node);
                Assert(load >= -1.0 - 1e-12 && load <= 1.0 + 1e-12, $"clamped node load in bounds: {load}.");
            }

            GraphLatticeOptions warmupOptions = NodeNoiseOptions(15, new GraphLatticeNodeStateNoiseOptions
            {
                Mode = GraphLatticeNodeNoiseMode.PerStep,
                Amplitude = 0.05,
            }, warmup: 2);
            GraphLatticeSystem warmup = ZeroWaveSystem(GraphLatticeTopology.Chain(6), 2, warmupOptions);
            warmup.Step(0.05);
            warmup.Step(0.05);
            for (int node = 0; node < 6; node++)
                AssertEqual(warmup.GetSignedLoad(node), 0.0, "warmup mutes early noise", 0.0);
            warmup.Step(0.05);
            bool postWarmup = false;
            for (int node = 0; node < 6; node++)
                if (Math.Abs(warmup.GetSignedLoad(node)) > 0.0) postWarmup = true;
            Assert(postWarmup, "noise begins after warmup.");

            GraphLatticeNodeStateNoiseOptions gaussian = new GraphLatticeNodeStateNoiseOptions
            {
                Mode = GraphLatticeNodeNoiseMode.Initial,
                Amplitude = 0.05,
                Distribution = GraphLatticeNoiseDistribution.Gaussian,
            };
            GraphLatticeSystem gaussian1 = ZeroWaveSystem(topology, 2, NodeNoiseOptions(17, gaussian));
            GraphLatticeSystem gaussian2 = ZeroWaveSystem(topology, 2, NodeNoiseOptions(17, gaussian));
            gaussian1.Step(0.05);
            gaussian2.Step(0.05);
            AssertSameState(gaussian1, gaussian2, "gaussian noise deterministic");
        }

        private static void TestEdgeNoise()
        {
            GraphLatticeTopology ring = GraphLatticeTopology.Ring(16, weight: 2.5);
            GraphLatticeEdgeCostNoiseOptions edgeNoise = new GraphLatticeEdgeCostNoiseOptions
            {
                Enabled = true,
                Amplitude = 0.5,
                Every = 1,
                Multiplicative = true,
                Distribution = GraphLatticeNoiseDistribution.Uniform,
            };
            GraphLatticeOptions MakeOptions(ulong seed, GraphLatticeEdgeCostNoiseOptions edge, double cMin = 0.1, double cMax = 10.0) =>
                new GraphLatticeOptions
                {
                    CMin = cMin,
                    CMax = cMax,
                    Noise = new GraphLatticeNoiseOptions { Seed = seed, EdgeCost = edge },
                };

            GraphLatticeSystem baseline = ZeroWaveSystem(ring, 1, MakeOptions(31, new GraphLatticeEdgeCostNoiseOptions { Enabled = false, Amplitude = 0.5 }));
            for (int e = 0; e < ring.EdgeCount; e++)
                AssertEqual(baseline.GetEdgeCost(e), 1.0, "constructor cost before edge noise", 0.0);
            baseline.Step(0.05);
            for (int e = 0; e < ring.EdgeCount; e++)
                AssertEqual(baseline.GetEdgeCost(e), 1.0, "disabled edge noise leaves costs", 0.0);

            GraphLatticeSystem a1 = ZeroWaveSystem(ring, 1, MakeOptions(31, edgeNoise));
            GraphLatticeSystem a2 = ZeroWaveSystem(ring, 1, MakeOptions(31, edgeNoise));
            GraphLatticeSystem b = ZeroWaveSystem(ring, 1, MakeOptions(32, edgeNoise));
            for (int e = 0; e < ring.EdgeCount; e++)
                AssertEqual(a1.GetEdgeCost(e), 1.0, "edge noise skipped during initialization", 0.0);
            a1.Step(0.05);
            a2.Step(0.05);
            b.Step(0.05);
            bool changed = false;
            for (int e = 0; e < ring.EdgeCount; e++)
            {
                Assert(a1.GetEdgeCost(e) >= 0.1 && a1.GetEdgeCost(e) <= 10.0, "perturbed cost in bounds.");
                if (a1.GetEdgeCost(e) != 1.0) changed = true;
                if (a1.GetEdgeCost(e) != a2.GetEdgeCost(e)) throw new InvalidOperationException("edge noise deterministic across runs.");
            }
            Assert(changed, "edge noise perturbs static costs.");
            bool seedDiffers = false;
            for (int e = 0; e < ring.EdgeCount; e++) if (a1.GetEdgeCost(e) != b.GetEdgeCost(e)) seedDiffers = true;
            Assert(seedDiffers, "edge seed changes costs.");
            for (int e = 0; e < ring.EdgeCount; e++)
                AssertEqual(ring.GetBaseWeight(e), 2.5, "topology base weights stay fixed", 0.0);

            GraphLatticeEdgeCostNoiseOptions huge = new GraphLatticeEdgeCostNoiseOptions
            {
                Enabled = true,
                Amplitude = 1000.0,
                Multiplicative = true,
            };
            GraphLatticeSystem clamped = ZeroWaveSystem(ring, 1, MakeOptions(33, huge, cMin: 0.2, cMax: 3.0));
            clamped.Step(0.05);
            bool hitMin = false, hitMax = false;
            for (int e = 0; e < ring.EdgeCount; e++)
            {
                double cost = clamped.GetEdgeCost(e);
                Assert(cost >= 0.2 - 1e-12 && cost <= 3.0 + 1e-12, $"edge cost clamped: {cost}.");
                if (cost <= 0.2 + 1e-12) hitMin = true;
                if (cost >= 3.0 - 1e-12) hitMax = true;
            }
            Assert(hitMin && hitMax, $"amplified edge noise saturates both clamps (min={hitMin}, max={hitMax}).");
        }

        private static void TestSpatialCorrelation()
        {
            GraphLatticeTopology chain = GraphLatticeTopology.Chain(48);
            double[] Sample(ulong seed, bool spatial)
            {
                GraphLatticeOptions options = new GraphLatticeOptions
                {
                    Noise = new GraphLatticeNoiseOptions
                    {
                        Seed = seed,
                        NodeState = new GraphLatticeNodeStateNoiseOptions
                        {
                            Mode = GraphLatticeNodeNoiseMode.Initial,
                            Amplitude = 0.2,
                        },
                        SpatialCorrelation = new GraphLatticeSpatialCorrelationOptions
                        {
                            Enabled = spatial,
                            Kind = GraphLatticeSpatialCorrelationKind.GraphDiffusion,
                            CorrelationLength = 2.0,
                        },
                    },
                };
                GraphLatticeSystem system = ZeroWaveSystem(chain, 1, options);
                system.Step(0.05);
                double[] values = new double[chain.NodeCount];
                for (int node = 0; node < chain.NodeCount; node++) values[node] = system.GetSignedLoad(node);
                return values;
            }
            double Roughness(double[] values)
            {
                double diffSq = 0.0, valueSq = 0.0;
                for (int i = 0; i < values.Length - 1; i++)
                {
                    double d = values[i + 1] - values[i];
                    diffSq += d * d;
                }
                for (int i = 0; i < values.Length; i++) valueSq += values[i] * values[i];
                return valueSq > 0.0 ? diffSq / valueSq : 0.0;
            }
            double[] white = Sample(101, false);
            double[] smoothA = Sample(101, true);
            double[] smoothB = Sample(101, true);
            for (int i = 0; i < chain.NodeCount; i++)
                Assert(smoothA[i] == smoothB[i], "spatially correlated noise deterministic.");
            Assert(Roughness(smoothA) < 0.5 * Roughness(white),
                $"spatial correlation smooths neighbor differences (white {Roughness(white):R}, smooth {Roughness(smoothA):R}).");
            bool differs = false;
            for (int i = 0; i < chain.NodeCount; i++) if (white[i] != smoothA[i]) differs = true;
            Assert(differs, "spatial correlation changes the noise field.");
            string config = """
                {
                  "module": "graphlattice",
                  "dimensions": 2,
                  "dt": 0.05,
                  "steps": 2,
                  "seed": 44,
                  "outputDir": "out",
                  "runName": "noise",
                  "format": "csv",
                  "diagnosticsEvery": 1,
                  "laws": { "wave": "linear", "routingCost": "static" },
                  "topology": { "kind": "square", "rows": 4, "columns": 4 },
                  "noise": {
                    "nodeState": { "enabled": true, "mode": "initial+perStep", "amplitude": 0.05, "every": 1 },
                    "edgeCost": { "enabled": true, "amplitude": 0.1, "multiplicative": false },
                    "spatialCorrelation": { "enabled": true, "correlationLength": 1.5 }
                  }
                }
                """;
            SimConfig parsed = SimConfig.Parse(config);
            GraphLatticeNoiseOptions? noise = parsed.GraphLattice!.Options.Noise;
            Assert(noise is not null, "noise config parses.");
            Assert(noise!.NodeState.Mode == GraphLatticeNodeNoiseMode.InitialAndPerStep && noise.EdgeCost.Enabled &&
                   !noise.EdgeCost.Multiplicative && noise.SpatialCorrelation.Enabled, "noise config fields wired.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(config.Replace("\"amplitude\": 0.05", "\"amplitude\": -1", StringComparison.Ordinal)),
                "negative noise amplitude rejected.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(config.Replace("\"correlationLength\": 1.5", "\"correlationLength\": 0", StringComparison.Ordinal)),
                "non-positive correlation length rejected.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(config.Replace("\"mode\": \"initial+perStep\"", "\"mode\": \"bogus\"", StringComparison.Ordinal)),
                "unknown noise mode rejected.");
        }

        private static GraphLatticeSystem MakeAnalyzerSystem(GraphLatticeTopology topology)
        {
            return ZeroWaveSystem(topology, 1);
        }

        private static List<GraphLatticeDiagnostics> ConstantDiagnostics(int observations, double totalAbsoluteLoad, double peak, double dt)
        {
            List<GraphLatticeDiagnostics> diagnostics = new List<GraphLatticeDiagnostics>(observations);
            for (int step = 0; step < observations; step++)
                diagnostics.Add(new GraphLatticeDiagnostics(step, step * dt, totalAbsoluteLoad, totalAbsoluteLoad, 0.0,
                    peak, 0, 0.0, 0.0, 0.0));
            return diagnostics;
        }

        private static void TestEmergenceAnalyzer()
        {
            {
                GraphLatticeTopology topology = GraphLatticeTopology.SquareLattice(4, 4);
                GraphLatticeSystem system = MakeAnalyzerSystem(topology);
                int[] cluster = { 0, 1, 4, 5 };
                foreach (int node in cluster) SetLoad(system, node, 0.6);
                double dt = 0.1;
                GraphLatticeEmergenceAnalyzer analyzer = new GraphLatticeEmergenceAnalyzer(topology, dt);
                for (int step = 0; step <= 5; step++) analyzer.Observe(system, step, step * dt);
                double[] initialAbs = new double[topology.NodeCount];
                for (int node = 0; node < topology.NodeCount; node++) initialAbs[node] = Math.Abs(system.GetSignedLoad(node));
                GraphLatticeEmergenceReport report = analyzer.Finalize(ConstantDiagnostics(6, 2.4, 0.6, dt), dt, initialAbs, system);
                Assert(report.Classification == "stable-structure", $"Stable cluster classification: {report.Classification}.");
                Assert(report.Categories.Count == 1 && report.Categories[0] == "stable-structure", "Stable category list.");
                Assert(report.Metrics.ClusterPersistence >= 5 && report.Metrics.ClusterFormationStep == 0, "Stable persistence/formation.");
                Assert(report.Metrics.ActiveClusterCount == 1, "Stable active cluster count.");
                AssertEqual(report.Metrics.LargestClusterFraction, 0.25, "Stable largest cluster fraction", 1e-12);
                Assert(report.Metrics.FrontCentroidSpeed == 0.0, "Static cluster does not travel.");
            }
            {
                GraphLatticeTopology topology = GraphLatticeTopology.Chain(12);
                GraphLatticeSystem system = MakeAnalyzerSystem(topology);
                GraphLatticeEmergenceOptions options = new GraphLatticeEmergenceOptions
                {
                    ClusterPersistenceSteps = 100,
                    FrontPersistenceSteps = 4,
                    FrontSpeedThreshold = 0.5,
                    FrontDirectionalityThreshold = 0.5,
                    BaselineSteps = 4,
                };
                double dt = 0.1;
                GraphLatticeEmergenceAnalyzer analyzer = new GraphLatticeEmergenceAnalyzer(topology, dt, options);
                for (int step = 0; step <= 6; step++)
                {
                    for (int node = 0; node < 12; node++)
                        SetLoad(system, node, node >= step && node < step + 3 ? 0.6 : 0.0);
                    analyzer.Observe(system, step, step * dt);
                }
                double[] initialAbs = new double[topology.NodeCount];
                GraphLatticeEmergenceReport report = analyzer.Finalize(ConstantDiagnostics(7, 1.8, 0.6, dt), dt, initialAbs, system);
                Assert(report.Classification == "traveling-front", $"Traveling front classification: {report.Classification}.");
                Assert(report.Categories.Count == 1 && report.Categories[0] == "traveling-front", "Front category list.");
                Assert(report.Metrics.FrontPersistence >= 4, "Front persistence.");
                Assert(report.Metrics.FrontCentroidSpeed > 9.0, $"Front speed {report.Metrics.FrontCentroidSpeed}.");
                Assert(report.Metrics.FrontDirectionality > 0.99, $"Front directionality {report.Metrics.FrontDirectionality}.");
                Assert(report.Metrics.FrontFormationStep == 1, $"Front formation step {report.Metrics.FrontFormationStep}.");
            }
            {
                GraphLatticeTopology topology = GraphLatticeTopology.Ring(4);
                GraphLatticeSystem system = MakeAnalyzerSystem(topology);
                GraphLatticeEmergenceAnalyzer analyzer = new GraphLatticeEmergenceAnalyzer(topology, 0.1);
                int observations = 48;
                for (int step = 0; step < observations; step++)
                {
                    double loadValue = 0.5 + 0.3 * Math.Sin(2.0 * Math.PI * step / 8.0);
                    SetLoad(system, 0, loadValue);
                    for (int node = 1; node < 4; node++) SetLoad(system, node, 0.0);
                    analyzer.Observe(system, step, step * 0.1);
                }
                double[] initialAbs = new double[topology.NodeCount];
                List<GraphLatticeDiagnostics> diagnostics = new List<GraphLatticeDiagnostics>();
                for (int step = 0; step < observations; step++)
                {
                    double loadValue = 0.5 + 0.3 * Math.Sin(2.0 * Math.PI * step / 8.0);
                    diagnostics.Add(new GraphLatticeDiagnostics(step, step * 0.1, loadValue, loadValue, 0.0, loadValue, 1, 0, 0, 0));
                }
                GraphLatticeEmergenceReport report = analyzer.Finalize(diagnostics, 0.1, initialAbs, system);
                Assert(report.Classification == "cyclic", $"Cyclic classification: {report.Classification}.");
                Assert(report.Categories.Count == 1 && report.Categories[0] == "cyclic", "Cyclic category list.");
                AssertEqual(report.Metrics.DominantPeriod, 0.8, "Dominant period", 1e-6);
                Assert(report.Metrics.CycleCoherence > 0.8, $"Cycle coherence {report.Metrics.CycleCoherence}.");
                Assert(report.Metrics.SpectralPeakFraction > 0.999, $"Cycle spectral fraction {report.Metrics.SpectralPeakFraction}.");
            }
            {
                GraphLatticeTopology topology = GraphLatticeTopology.Chain(12);
                GraphLatticeSystem system = MakeAnalyzerSystem(topology);
                GraphLatticeEmergenceAnalyzer analyzer = new GraphLatticeEmergenceAnalyzer(topology, 0.1);
                for (int step = 0; step <= 6; step++)
                {
                    for (int node = 0; node < 12; node++)
                        SetLoad(system, node, node >= step && node < step + 3 ? 0.6 : 0.0);
                    analyzer.Observe(system, step, step * 0.1);
                }
                double[] initialAbs = new double[topology.NodeCount];
                GraphLatticeEmergenceReport report = analyzer.Finalize(ConstantDiagnostics(7, 1.8, 0.6, 0.1), 0.1, initialAbs, system);
                Assert(report.Classification == "mixed", $"Mixed classification: {report.Classification}.");
                Assert(report.Categories.Contains("stable-structure") && report.Categories.Contains("traveling-front"),
                    "Mixed folds stable and front categories.");
            }
            {
                GraphLatticeTopology topology = GraphLatticeTopology.Chain(6);
                GraphLatticeSystem system = MakeAnalyzerSystem(topology);
                GraphLatticeEmergenceOptions options = new GraphLatticeEmergenceOptions { BaselineSteps = 5 };
                GraphLatticeEmergenceAnalyzer analyzer = new GraphLatticeEmergenceAnalyzer(topology, 0.1, options);
                List<GraphLatticeDiagnostics> diagnostics = new List<GraphLatticeDiagnostics>();
                for (int step = 0; step < 16; step++)
                {
                    double loadValue = step < 5 ? 0.0 : 0.05 * (step - 4);
                    for (int node = 0; node < 6; node++) SetLoad(system, node, node == 0 ? loadValue : 0.0);
                    analyzer.Observe(system, step, step * 0.1);
                    diagnostics.Add(new GraphLatticeDiagnostics(step, step * 0.1, loadValue, Math.Abs(loadValue), 0.0,
                        Math.Abs(loadValue), loadValue != 0.0 ? 1 : 0, 0, 0, 0));
                }
                double[] initialAbs = new double[topology.NodeCount];
                GraphLatticeEmergenceReport report = analyzer.Finalize(diagnostics, 0.1, initialAbs, system);
                AssertEqual(report.Metrics.BaselineOrderMean, 0.0, "Precursor baseline mean", 1e-12);
                AssertEqual(report.Metrics.BaselineOrderStd, 0.0, "Precursor baseline std", 1e-12);
                Assert(report.Metrics.OrderParameterMax > 0.0, "Order parameter rises.");
                Assert(report.Metrics.PrecursorStep >= 5, $"Precursor step {report.Metrics.PrecursorStep}.");
                Assert(report.Metrics.EmergenceStep > report.Metrics.PrecursorStep,
                    $"Emergence step {report.Metrics.EmergenceStep} follows precursor {report.Metrics.PrecursorStep}.");
                Assert(report.Metrics.PrecursorLeadSteps == report.Metrics.EmergenceStep - report.Metrics.PrecursorStep,
                    "Precursor lead steps.");
                Assert(report.Metrics.PrecursorGrowthSlope > 0.0, "Precursor growth slope positive.");
            }
            {
                double dt = 0.1;
                double[] sine = new double[32];
                double[] constant = new double[32];
                for (int i = 0; i < 32; i++)
                {
                    sine[i] = Math.Sin(2.0 * Math.PI * i / 8.0);
                    constant[i] = 3.0;
                }
                GraphLatticeCycleMetrics cycle = GraphLatticeEmergenceAnalyzer.AnalyzeCycleSeries(sine, dt);
                Assert(cycle.Qualifies && Math.Abs(cycle.DominantPeriodSteps - 8.0) < 1e-6, "Direct cycle series detects period 8.");
                GraphLatticeCycleMetrics flat = GraphLatticeEmergenceAnalyzer.AnalyzeCycleSeries(constant, dt);
                Assert(!flat.Qualifies, "Constant series is not cyclic.");
            }
        }

        private static void TestEmergenceHeadless()
        {
            string dir = TempDir();
            try
            {
                string quiet = """
                    {
                      "module": "graphlattice",
                      "dimensions": 2,
                      "dt": 0.01,
                      "steps": 3,
                      "seed": 5,
                      "outputDir": "quiet",
                      "runName": "quiet",
                      "format": "csv",
                      "diagnosticsEvery": 1,
                      "laws": { "wave": "linear", "routingCost": "static" },
                      "topology": { "kind": "square", "rows": 3, "columns": 3 },
                      "lattice": { "initialAmplitude": 0.0 }
                    }
                    """;
                string quietPath = Path.Combine(dir, "quiet.json");
                File.WriteAllText(quietPath, quiet);
                SimRunResult quietResult = SimRunner.Run(quietPath, dir);
                Assert(quietResult.EmergenceClassification == "none", $"Quiet classification: {quietResult.EmergenceClassification}.");
                Assert(quietResult.EmergenceTracePath.Length == 0, "No trace path when classification is none.");
                Assert(!File.Exists(Path.Combine(dir, "quiet", "quiet.emergence.csv")), "No emergence trace file for none.");
                using (JsonDocument quietMeta = JsonDocument.Parse(File.ReadAllText(quietResult.MetadataPath)))
                {
                    JsonElement emergence = quietMeta.RootElement.GetProperty("emergence");
                    Assert(emergence.GetProperty("classification").GetString() == "none", "Metadata none classification.");
                    Assert(emergence.GetProperty("traceFile").GetString() == string.Empty, "Metadata empty trace file.");
                    Assert(emergence.GetProperty("options").GetProperty("profile").GetString() == "noise-mesh-emergence", "Metadata default profile.");
                    Assert(emergence.GetProperty("categories").GetArrayLength() == 0, "Metadata empty categories.");
                    Assert(emergence.GetProperty("metrics").GetProperty("orderParameterMax").GetDouble() == 0.0, "Metadata emergence metrics.");
                }

                string stable = """
                    {
                      "module": "graphlattice",
                      "dimensions": 1,
                      "dt": 0.01,
                      "steps": 4,
                      "seed": 5,
                      "outputDir": "stable",
                      "runName": "cluster",
                      "format": "csv",
                      "diagnosticsEvery": 1,
                      "laws": { "wave": "linear", "routingCost": "static" },
                      "topology": { "kind": "square", "rows": 3, "columns": 3 },
                      "lattice": {
                        "initialState": [[0.8],[0.8],[0.8],[0.8],[0.8],[0.8],[0.8],[0.8],[0.8]]
                      },
                      "emergence": {
                        "profile": "stable-structure-formation",
                        "clusterMinSize": 4,
                        "clusterPersistenceSteps": 3
                      }
                    }
                    """;
                string stablePath = Path.Combine(dir, "stable.json");
                File.WriteAllText(stablePath, stable);
                SimConfig parsedDefault = SimConfig.Parse(stable);
                SimConfig parsedChanged = SimConfig.Parse(stable.Replace("\"clusterMinSize\": 4", "\"clusterMinSize\": 5", StringComparison.Ordinal));
                Assert(parsedDefault.GraphLattice!.ConfigHash != parsedChanged.GraphLattice!.ConfigHash,
                    "Emergence options participate in config hash.");
                Assert(parsedDefault.GraphLattice.Emergence.Profile == "stable-structure-formation" &&
                       parsedDefault.GraphLattice.Emergence.ClusterMinSize == 4, "Emergence config parsed.");
                SimRunResult stableResult = SimRunner.Run(stablePath, dir);
                Assert(stableResult.EmergenceClassification == "stable-structure", $"Stable classification: {stableResult.EmergenceClassification}.");
                Assert(stableResult.EmergenceTracePath.EndsWith("cluster.emergence.csv", StringComparison.Ordinal), "Trace path returned.");
                Assert(File.Exists(stableResult.EmergenceTracePath), "Trace file written for non-none classification.");
                SimResultTable trace = SimResultFile.ReadCsv(stableResult.EmergenceTracePath);
                Assert(trace.Columns.SequenceEqual(new[]
                {
                    "step", "time", "orderParameter", "totalAbsoluteLoad", "activeFraction", "clusterCount",
                    "largestClusterFraction", "centroidX", "centroidY", "centroidZ", "frontSpeed", "frontWidth",
                }), "Emergence trace columns.");
                Assert(trace.Rows.Count == 5, $"Trace rows for steps 0..4: {trace.Rows.Count}.");
                Assert(trace.Rows[0][0] == 0.0 && trace.Rows[4][0] == 4.0, "Trace step sequence.");
                AssertEqual(trace.Rows[4][2], 0.0, "Uniform load order parameter", 1e-12);
                AssertEqual(trace.Rows[4][4], 1.0, "Uniform load active fraction", 1e-12);
                Assert(trace.Rows[4][5] == 1.0, "Uniform load single cluster.");
                AssertEqual(trace.Rows[4][6], 1.0, "Uniform load cluster fraction", 1e-12);
                AssertEqual(trace.Rows[4][7], 1.0, "Centroid x", 1e-12);
                AssertEqual(trace.Rows[4][8], 1.0, "Centroid y", 1e-12);
                AssertEqual(trace.Rows[4][9], 0.0, "Centroid z", 1e-12);
                using (JsonDocument stableMeta = JsonDocument.Parse(File.ReadAllText(stableResult.MetadataPath)))
                {
                    JsonElement emergence = stableMeta.RootElement.GetProperty("emergence");
                    Assert(emergence.GetProperty("classification").GetString() == "stable-structure", "Metadata stable classification.");
                    Assert(emergence.GetProperty("traceFile").GetString() == "cluster.emergence.csv", "Metadata trace file name.");
                    Assert(emergence.GetProperty("categories").EnumerateArray().Select(e => e.GetString()).SequenceEqual(new[] { "stable-structure" }),
                        "Metadata categories.");
                    Assert(emergence.GetProperty("options").GetProperty("profile").GetString() == "stable-structure-formation", "Metadata profile.");
                    Assert(emergence.GetProperty("options").GetProperty("clusterMinSize").GetInt32() == 4, "Metadata clusterMinSize.");
                    Assert(emergence.GetProperty("metrics").GetProperty("clusterPersistence").GetDouble() == 5.0, "Metadata persistence.");
                    AssertEqual(emergence.GetProperty("metrics").GetProperty("largestClusterFraction").GetDouble(), 1.0, "Metadata largest cluster", 1e-12);
                    Assert(emergence.GetProperty("metrics").GetProperty("precursorStep").GetInt32() >= -1, "Metadata precursor step.");
                }

                AssertThrows<SimConfigException>(() => SimConfig.Parse(stable.Replace("stable-structure-formation", "bogus", StringComparison.Ordinal)),
                    "Unknown emergence profile rejected.");
                AssertThrows<SimConfigException>(() => SimConfig.Parse(stable.Replace("\"clusterMinSize\": 4", "\"clusterMinSize\": 0", StringComparison.Ordinal)),
                    "Invalid emergence cluster size rejected.");
                AssertThrows<SimConfigException>(() => SimConfig.Parse(stable.Replace("\"clusterPersistenceSteps\": 3", "\"clusterPersistenceSteps\": 0", StringComparison.Ordinal)),
                    "Invalid emergence persistence rejected.");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestSweepTypedAxes()
        {
            string dir = TempDir();
            try
            {
                string sweepJson = """
                    {
                      "module": "graphlattice-sweep",
                      "outputDir": "sweep",
                      "runNamePrefix": "typed",
                      "base": {
                        "module": "graphlattice",
                        "dimensions": 2,
                        "dt": 0.05,
                        "steps": 3,
                        "seed": 17,
                        "outputDir": "runs",
                        "runName": "base",
                        "format": "csv",
                        "diagnosticsEvery": 1,
                        "laws": { "wave": "linear", "routingCost": "static" },
                        "topology": { "kind": "triangular", "rows": 3, "columns": 3, "depth": 2 },
                        "lattice": { "splashPropagation": true, "initialAmplitude": 0.02 },
                        "noise": {
                          "nodeState": { "enabled": true, "mode": "none", "amplitude": 0.05 }
                        }
                      },
                      "sweep": {
                        "topology.kind": ["triangular", "cubic"],
                        "topology.periodic": [false, true],
                        "lattice.splashPropagation": [true, false],
                        "noise.nodeState.mode": ["none", "initial"]
                      }
                    }
                    """;
                GraphLatticeSweepResult result = GraphLatticeSweepRunner.Run(sweepJson, dir);
                Assert(result.Rows.Count == 16, $"Typed sweep rows: {result.Rows.Count}.");
                Assert(result.Axes.Count == 4, "Typed sweep axis count.");
                GraphLatticeSweepAxis kindAxis = result.Axes[0];
                GraphLatticeSweepAxis periodicAxis = result.Axes[1];
                GraphLatticeSweepAxis splashAxis = result.Axes[2];
                GraphLatticeSweepAxis modeAxis = result.Axes[3];
                Assert(kindAxis.IsString && !kindAxis.IsNumeric && kindAxis.ValueKind == "string" &&
                       kindAxis.Values.Count == 0 && kindAxis.TextValues.SequenceEqual(new[] { "triangular", "cubic" }),
                    "String axis parsed.");
                Assert(periodicAxis.IsBoolean && periodicAxis.TextValues.SequenceEqual(new[] { "false", "true" }),
                    "Boolean axis parsed.");
                Assert(splashAxis.IsBoolean && splashAxis.TextValues.SequenceEqual(new[] { "true", "false" }),
                    "Second boolean axis parsed.");
                Assert(modeAxis.IsString && modeAxis.TextValues.SequenceEqual(new[] { "none", "initial" }),
                    "String noise mode axis parsed.");

                GraphLatticeSweepRow first = result.Rows[0];
                Assert(first.AxisTextValues["topology.kind"] == "triangular" && first.AxisValues.Count == 0,
                    "Typed axis text values and numeric map.");
                Assert(result.Rows[1].AxisTextValues["noise.nodeState.mode"] == "initial", "Last axis varies fastest.");
                Assert(result.Rows[2].AxisTextValues["lattice.splashPropagation"] == "false", "Boolean axis order.");
                Assert(result.Rows[4].AxisTextValues["topology.periodic"] == "true", "Periodic axis order.");
                Assert(result.Rows[8].AxisTextValues["topology.kind"] == "cubic", "Mixed-radix topology axis order.");
                Assert(result.Rows.Select(row => row.Run.ConfigHash).Distinct().Count() == 16,
                    "Every typed axis combination has a distinct config hash.");
                for (int i = 0; i < result.Rows.Count; i++)
                {
                    GraphLatticeSweepRow row = result.Rows[i];
                    Assert(row.Run.EmergenceClassification == row.Metrics.EmergenceClassification,
                        "Sweep row classification matches run result.");
                    Assert(row.Run.EmergenceClassification == "none", $"Short run classified none: {row.Run.EmergenceClassification}.");
                    Assert(double.IsFinite(row.Metrics.OrderParameterMax), "Sweep emergence metric finite.");
                    Assert(row.Run.EmergenceTracePath.Length == 0, "None classification writes no trace in sweep.");
                }

                using (JsonDocument metaTri = JsonDocument.Parse(File.ReadAllText(first.Run.MetadataPath)))
                {
                    Assert(metaTri.RootElement.GetProperty("topology").GetProperty("kind").GetString() == "triangular", "Triangular axis applied.");
                    Assert(metaTri.RootElement.GetProperty("topology").GetProperty("nodes").GetInt32() == 9, "Triangular node count.");
                    Assert(metaTri.RootElement.GetProperty("noise").GetProperty("nodeState").GetProperty("mode").GetString() == "none", "Noise mode axis applied.");
                    Assert(metaTri.RootElement.GetProperty("lattice").GetProperty("splashPropagation").GetBoolean(), "Boolean splash axis applied.");
                }
                GraphLatticeSweepRow cubicInitial = result.Rows[11];
                using (JsonDocument metaCubic = JsonDocument.Parse(File.ReadAllText(cubicInitial.Run.MetadataPath)))
                {
                    Assert(metaCubic.RootElement.GetProperty("topology").GetProperty("kind").GetString() == "cubic", "Cubic axis applied.");
                    Assert(metaCubic.RootElement.GetProperty("topology").GetProperty("nodes").GetInt32() == 18, "Cubic node count.");
                    Assert(metaCubic.RootElement.GetProperty("noise").GetProperty("nodeState").GetProperty("mode").GetString() == "initial", "Noise mode initial applied.");
                    Assert(metaCubic.RootElement.GetProperty("lattice").GetProperty("splashPropagation").GetBoolean() == false, "Splash false applied.");
                }

                string[] lines = File.ReadAllLines(result.SummaryPath);
                Assert(lines.Length == 17, $"Typed sweep summary lines: {lines.Length}.");
                string[] header = lines[0].Split(',');
                Assert(header.Contains("axis.topology.kind") && header.Contains("axis.topology.periodic") &&
                       header.Contains("axis.noise.nodeState.mode") && header.Contains("emergenceClassification") &&
                       header.Contains("orderParameterMax") && header.Contains("clusterPersistence") &&
                       header.Contains("frontCentroidSpeed") && header.Contains("cycleCoherence") &&
                       header.Contains("emergenceTraceFile"), "Typed sweep summary columns.");
                List<string> headerList = header.ToList();
                string[] row0 = lines[1].Split(',');
                Assert(row0.Length == header.Length, "Typed sweep row cell count.");
                Assert(row0[headerList.IndexOf("axis.topology.kind")] == "triangular", "Summary string axis cell.");
                Assert(row0[headerList.IndexOf("axis.topology.periodic")] == "false", "Summary boolean axis cell.");
                Assert(row0[headerList.IndexOf("axis.noise.nodeState.mode")] == "none", "Summary noise axis cell.");
                Assert(row0[headerList.IndexOf("emergenceClassification")] == "none", "Summary classification cell.");
                Assert(row0[headerList.IndexOf("emergenceTraceFile")] == string.Empty, "Summary trace cell empty for none.");
                Assert(row0[headerList.IndexOf("outcome")] == "generic", "Summary outcome preserved.");

                AssertThrows<SimConfigException>(() => GraphLatticeSweepRunner.Run(
                    sweepJson.Replace("\"topology.kind\": [\"triangular\", \"cubic\"]", "\"topology.kind\": [\"triangular\", 1]", StringComparison.Ordinal), dir),
                    "Mixed typed axis rejected.");
                AssertThrows<SimConfigException>(() => GraphLatticeSweepRunner.Run(
                    sweepJson.Replace("\"topology.periodic\": [false, true]", "\"steps\": [true]", StringComparison.Ordinal), dir),
                    "Boolean axis on integer path rejected.");
                AssertThrows<SimConfigException>(() => GraphLatticeSweepRunner.Run(
                    sweepJson.Replace("\"topology.kind\": [\"triangular\", \"cubic\"]", "\"wave.rate\": [\"fast\"]", StringComparison.Ordinal), dir),
                    "String axis on law parameter rejected.");
                AssertThrows<SimConfigException>(() => GraphLatticeSweepRunner.Run(
                    sweepJson.Replace("\"topology.kind\": [\"triangular\", \"cubic\"]",
                        "\"topology.kind\": { \"start\": \"triangular\", \"stop\": \"cubic\", \"step\": \"one\" }", StringComparison.Ordinal), dir),
                    "String range axis rejected.");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private sealed class ZeroWaveLaw : IWaveLaw
        {
            public string Name => "test-zero";
            public IReadOnlyDictionary<string, double> Parameters { get; } = new Dictionary<string, double>();
            public void ComputeFlux(WaveLawContext context, double[] edgeFlux) => Array.Clear(edgeFlux, 0, edgeFlux.Length);
        }
    }
}
