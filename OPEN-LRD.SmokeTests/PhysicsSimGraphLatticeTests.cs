using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OPEN_LRD.Foundations;
using OPEN_LRD.PhysicsSim;
using OPEN_LRD.PhysicsSim.Bridge;
using OPEN_LRD.PhysicsSim.Headless;
using OPEN_LRD.PhysicsSim.Output;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PhysicsSimGraphLatticeTests
    {
        private const string GraphConfig = """
            {
              "module": "graphlattice",
              "dimensions": 3,
              "dt": 0.05,
              "steps": 10,
              "seed": 123,
              "outputDir": "glout",
              "runName": "glrun",
              "format": "csv",
              "diagnosticsEvery": 5,
              "laws": { "wave": "linear", "routingCost": "load-compressed" },
              "lawParameters": {
                "wave": { "rate": 0.5 },
                "routingCost": { "loadGain": 2.0 }
              },
              "topology": { "kind": "ring", "nodes": 8 },
              "lattice": {
                "canonicalLoadChannel": 2,
                "cMin": 0.2,
                "cMax": 5.0,
                "maxCascadeHops": 4,
                "costTiming": "postWave",
                "splashPropagation": true,
                "activeThreshold": 1e-10,
                "initialAmplitude": 0.03
              }
            }
            """;

        public static void RunAll()
        {
            Run("Graph lattice topology validation and canonical neighborhoods", TestTopologyValidation);
            Run("Graph lattice random geometric topology is seeded, connected, and isotropic enough", TestRandomGeometricTopology);
            Run("Wave law registry validates names, schemas, and parameters", TestWaveRegistry);
            Run("Routing-cost registry validates names, schemas, and parameters", TestRoutingCostRegistry);
            Run("Linear conservative wave matches the analytic ring mode", TestLinearWaveAnalytic);
            Run("Every built-in wave law conserves each component sum", TestAllWaveLawsConservative);
            Run("Complex NLS ring mode rotates with the analytic dispersion", TestComplexNlsRingDispersion);
            Run("Second-order wave oscillates with the analytic dispersion and conserved energy", TestSecondOrderWaveAnalytic);
            Run("Directional saturation blocks positive and negative excess at the bounds", TestDirectionalBlocking);
            Run("Opposite-sign flux is accepted at the bounds", TestOppositeSignAcceptance);
            Run("Capacity-aware overflow splits by 1/C and re-splits after a neighbor fills", TestCapacityAwareSplitting);
            Run("Overflow prefers the lowest-cost neighbor when capacity is scarce", TestLowestCostDiversion);
            Run("Overflow cascades within the bounded hop cap and reports residual", TestCascadeAndResidual);
            Run("Isolated and full-graph saturation reports residual equal to conservation error", TestResidualConservation);
            Run("Routing costs clamp to CMin and CMax", TestCostClamping);
            Run("Stateful relaxed cost follows its exponential time constant", TestRelaxedCost);
            Run("Routing costs update once per tick per law call", TestCostFrozenPerTick);
            Run("Pre-wave and post-wave cost timing produce the expected frozen costs", TestCostTiming);
            Run("Splash propagation includes the canonical channel; inert ballast freezes it", TestSplashPropagation);
            Run("Graph lattice replay is bit-identical for the same seed and config", TestSystemReplayDeterminism);
            Run("Graph lattice config validation rejects unknown laws, parameters, and topologies", TestGraphConfigValidation);
            Run("Graph lattice headless run writes diagnostics and metadata deterministically", TestGraphHeadlessRun);
            Run("Graph lattice binary output round-trips and matches CSV", TestGraphBinaryRun);
            Run("Graph lattice run records parameters and summary through SimGraphBridge", TestGraphBridgeRun);
        }

        // ---------- helpers ----------

        private static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "lrd-gl-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void Cleanup(string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        private static string WriteConfig(string dir, string json, string name = "config.json")
        {
            string path = Path.Combine(dir, name);
            File.WriteAllText(path, json);
            return path;
        }

        private static GraphLatticeSystem NewSystem(GraphLatticeTopology topology, int dimension, IWaveLaw wave,
            IRoutingCostLaw cost, GraphLatticeOptions? options = null)
        {
            return new GraphLatticeSystem(topology, dimension, wave, cost, options ?? new GraphLatticeOptions());
        }

        private static double[] State(params double[] values) => values;

        private static void AssertArrayEqual(double[] actual, double[] expected, string label, double tolerance = 1e-10)
        {
            Assert(actual.Length == expected.Length, $"{label}: length {actual.Length} != {expected.Length}.");
            for (int i = 0; i < actual.Length; i++) AssertEqual(actual[i], expected[i], $"{label}[{i}]", tolerance);
        }

        // ---------- tests ----------

        private static void TestTopologyValidation()
        {
            GraphLatticeTopology chain = GraphLatticeTopology.Chain(4);
            Assert(chain.NodeCount == 4 && chain.EdgeCount == 3, "Chain topology counts.");
            Assert(chain.Degree(0) == 1 && chain.Degree(2) == 2, "Chain degrees.");
            AssertArrayEqual(chain.GetNeighbors(2).Select(v => (double)v).ToArray(), new[] { 1.0, 3.0 }, "chain neighbors");

            GraphLatticeTopology ring = GraphLatticeTopology.Ring(5);
            Assert(ring.EdgeCount == 5 && ring.Degree(0) == 2, "Ring topology counts.");
            Assert(ring.GetNeighbors(0).SequenceEqual(new[] { 1, 4 }), "Ring neighbor sort order.");

            GraphLatticeTopology square = GraphLatticeTopology.SquareLattice(3, 4);
            Assert(square.NodeCount == 12 && square.EdgeCount == 17, $"Expected square lattice 12 nodes, 17 edges, got {square.EdgeCount}.");
            GraphLatticeTopology torus = GraphLatticeTopology.SquareLattice(3, 3, periodic: true);
            Assert(torus.EdgeCount == 18 && torus.GetNeighbors(0).SequenceEqual(new[] { 1, 2, 3, 6 }), "Periodic square lattice edges.");

            AssertThrows<ArgumentOutOfRangeException>(() => GraphLatticeTopology.Chain(1), "Chain needs 2 nodes.");
            AssertThrows<ArgumentOutOfRangeException>(() => GraphLatticeTopology.Ring(2), "Ring needs 3 nodes.");
            AssertThrows<ArgumentException>(() => new GraphLatticeTopology(2, new[] { new GraphLatticeEdge(0, 0) }), "Self-loop rejected.");
            AssertThrows<ArgumentException>(() => new GraphLatticeTopology(2, new[] { new GraphLatticeEdge(0, 1), new GraphLatticeEdge(1, 0) }), "Duplicate edge rejected.");
            AssertThrows<ArgumentException>(() => new GraphLatticeTopology(2, new[] { new GraphLatticeEdge(0, 1, 0.0) }), "Non-positive weight rejected.");
            AssertThrows<ArgumentException>(() => new GraphLatticeTopology(2, new[] { new GraphLatticeEdge(0, 2) }), "Endpoint outside node count rejected.");

            GraphLatticeTopology explicitTopology = new GraphLatticeTopology(3, new[]
            {
                new GraphLatticeEdge(2, 1, 2.0),
                new GraphLatticeEdge(0, 1, 1.0),
            });
            Assert(explicitTopology.EdgeA.SequenceEqual(new[] { 0, 1 }) && explicitTopology.EdgeB.SequenceEqual(new[] { 1, 2 }),
                "Edges normalize endpoint order and sort deterministically.");
            AssertEqual(explicitTopology.GetBaseWeight(1), 2.0, "Base weight preserved");
        }

        private static void TestRandomGeometricTopology()
        {
            GraphLatticeTopology a = GraphLatticeTopology.RandomGeometric(40, 0.35, 77, 2, ensureConnected: true);
            GraphLatticeTopology b = GraphLatticeTopology.RandomGeometric(40, 0.35, 77, 2, ensureConnected: true);
            Assert(a.NodeCount == 40 && a.EdgeCount > 0, "Random geometric graph has edges.");
            Assert(a.EdgeCount == b.EdgeCount, "Same seed produces the same edge count.");
            for (int e = 0; e < a.EdgeCount; e++)
            {
                Assert(a.EdgeA[e] == b.EdgeA[e] && a.EdgeB[e] == b.EdgeB[e], $"Edge {e} differs for the same seed.");
            }
            GraphLatticeTopology c = GraphLatticeTopology.RandomGeometric(40, 0.35, 78, 2, ensureConnected: true);
            bool differs = a.EdgeCount != c.EdgeCount;
            for (int e = 0; e < Math.Min(a.EdgeCount, c.EdgeCount) && !differs; e++)
                if (a.EdgeA[e] != c.EdgeA[e] || a.EdgeB[e] != c.EdgeB[e]) differs = true;
            Assert(differs, "Different seed changes the random geometric topology.");

            // Connectivity check (ensureConnected true): BFS must visit all 40 nodes.
            bool[] visited = new bool[40];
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
            Assert(reached == 40, $"Connected random geometric graph reached only {reached} nodes.");

            // With a huge radius every pair is connected; with tiny radius the repair joins components.
            GraphLatticeTopology dense = GraphLatticeTopology.RandomGeometric(10, 10.0, 1, 2);
            Assert(dense.EdgeCount == 45, $"Huge radius should create K10, got {dense.EdgeCount} edges.");
            GraphLatticeTopology repaired = GraphLatticeTopology.RandomGeometric(12, 1e-6, 5, 3, ensureConnected: true);
            Assert(repaired.EdgeCount == 11, $"Disconnected points should be joined with N-1 repair edges, got {repaired.EdgeCount}.");

            // The spatial-hash neighbour search must produce exactly the brute-force radius pair set.
            const double radius = 0.35;
            GraphLatticeTopology grid = GraphLatticeTopology.RandomGeometric(200, radius, 91, 2, ensureConnected: false);
            int bruteForcePairs = 0;
            for (int i = 0; i < grid.NodeCount; i++)
            {
                VecN first = grid.GetLayoutPosition(i);
                for (int j = i + 1; j < grid.NodeCount; j++)
                {
                    VecN second = grid.GetLayoutPosition(j);
                    double dx = first[0] - second[0], dy = first[1] - second[1];
                    if (dx * dx + dy * dy <= radius * radius) bruteForcePairs++;
                }
            }
            Assert(grid.EdgeCount == bruteForcePairs,
                $"Spatial grid pairs match brute force ({grid.EdgeCount} vs {bruteForcePairs}).");
        }

        private static void TestWaveRegistry()
        {
            WaveLawRegistry registry = WaveLawRegistry.Default;
            Assert(registry.Names.Contains("linear") && registry.Names.Contains("complex-nls")
                && registry.Names.Contains("second-order"), "Built-in wave laws registered.");
            IWaveLaw linear = registry.Create("linear", new Dictionary<string, double> { ["rate"] = 2.5 });
            AssertEqual(linear.Parameters["rate"], 2.5, "Wave override applies");
            AssertEqual(((LinearWaveLaw)linear).Rate, 2.5, "Wave rate property");
            IWaveLaw defaults = registry.Create("nonlinear-local-potential");
            Assert(defaults.Parameters.ContainsKey("rate") && defaults.Parameters.ContainsKey("nonlinearity"), "Defaults include all parameters.");
            AssertThrows<SimConfigException>(() => registry.Create("nope"), "Unknown wave law rejected.");
            AssertThrows<SimConfigException>(() => registry.Create("linear", new Dictionary<string, double> { ["bogus"] = 1 }), "Unknown wave parameter rejected.");
            AssertThrows<SimConfigException>(() => registry.Create("linear", new Dictionary<string, double> { ["rate"] = 0 }), "Exclusive lower bound enforced.");
            AssertThrows<SimConfigException>(() => registry.Create("linear", new Dictionary<string, double> { ["rate"] = double.NaN }), "Non-finite parameter rejected.");
            string schema = registry.GetSchemaJson();
            using JsonDocument doc = JsonDocument.Parse(schema);
            Assert(doc.RootElement.TryGetProperty("linear", out _), "Wave schema JSON lists linear.");
        }

        private static void TestRoutingCostRegistry()
        {
            RoutingCostLawRegistry registry = RoutingCostLawRegistry.Default;
            Assert(registry.Names.Contains("static") && registry.Names.Contains("stateful-relaxed"), "Built-in routing laws registered.");
            IRoutingCostLaw load = registry.Create("load-compressed", new Dictionary<string, double> { ["loadGain"] = 2.0 });
            AssertEqual(load.Parameters["loadGain"], 2.0, "Routing cost override applies.");
            AssertThrows<SimConfigException>(() => registry.Create("nope"), "Unknown routing law rejected.");
            AssertThrows<SimConfigException>(() => registry.Create("load-compressed", new Dictionary<string, double> { ["bogus"] = 1 }), "Unknown routing parameter rejected.");
            AssertThrows<SimConfigException>(() => registry.Create("stateful-relaxed", new Dictionary<string, double> { ["relaxationTime"] = 0 }), "Exclusive relaxation bound enforced.");
            AssertThrows<SimConfigException>(() => registry.Create("wave-modulated", new Dictionary<string, double> { ["waveChannel"] = 1.5 }), "Non-integer wave channel rejected.");
            using JsonDocument doc = JsonDocument.Parse(registry.GetSchemaJson());
            Assert(doc.RootElement.TryGetProperty("static", out _), "Routing schema JSON lists static.");
        }

        private static void TestLinearWaveAnalytic()
        {
            const int nodes = 8;
            GraphLatticeTopology topology = GraphLatticeTopology.Ring(nodes);
            double dt = 0.05, rate = 2.0;
            double k = 2.0 * Math.PI / nodes;
            double multiplier = 1.0 - dt * rate * (1.0 - Math.Cos(k));
            GraphLatticeSystem system = NewSystem(topology, 1, new LinearWaveLaw(rate), new StaticCostLaw(1.0),
                new GraphLatticeOptions { CMin = 0.1, CMax = 10.0 });
            for (int i = 0; i < nodes; i++) system.SetNodeState(i, new VecN(Math.Cos(k * i)));
            double expectedMultiplier = 1.0;
            for (int step = 1; step <= 5; step++)
            {
                system.Step(dt);
                expectedMultiplier *= multiplier;
                GraphLatticeDiagnostics diag = system.Diagnostics();
                Assert(diag.OverflowVolume == 0.0, "Linear ring test stays unsaturated.");
                AssertEqual(diag.TotalLoad, 0.0, $"signed total stays zero at step {step}", 1e-12);
                for (int i = 0; i < nodes; i++)
                {
                    double expected = expectedMultiplier * Math.Cos(k * i);
                    AssertEqual(system.GetNodeState(i)[0], expected, $"analytic ring mode step {step} node {i}", 1e-12);
                }
            }
        }

        private static void TestAllWaveLawsConservative()
        {
            var laws = new (string Name, IWaveLaw Law, int Dimension)[]
            {
                ("linear", new LinearWaveLaw(1.0), 3),
                ("nonlinear-local-potential", new NonlinearLocalPotentialWaveLaw(1.0, 2.0), 3),
                ("first-order-edge-flux", new FirstOrderEdgeFluxWaveLaw(1.0), 3),
                ("complex-nls", new ComplexNlsWaveLaw(1.0, 1.5), 4),
                ("second-order", new SecondOrderWaveLaw(1.0), 4),
            };
            foreach ((string name, IWaveLaw law, int dimension) in laws)
            {
                GraphLatticeTopology topology = GraphLatticeTopology.Ring(7);
                GraphLatticeSystem system = NewSystem(topology, dimension, law, new StaticCostLaw(1.0),
                    new GraphLatticeOptions { CMin = 0.1, CMax = 10.0 });
                for (int node = 0; node < 7; node++)
                {
                    VecN state = new VecN(dimension);
                    for (int c = 0; c < dimension; c++)
                        state[c] = 0.04 * Math.Sin(0.7 * node + 0.3 * c);
                    system.SetNodeState(node, state);
                }
                double[] before = new double[dimension];
                for (int c = 0; c < dimension; c++)
                    for (int node = 0; node < 7; node++) before[c] += system.GetNodeState(node)[c];
                for (int step = 0; step < 4; step++) system.Step(0.02);
                double[] after = new double[dimension];
                for (int c = 0; c < dimension; c++)
                    for (int node = 0; node < 7; node++) after[c] += system.GetNodeState(node)[c];
                AssertArrayEqual(after, before, $"{name} component sums", 1e-12);
                GraphLatticeDiagnostics diag = system.Diagnostics();
                Assert(diag.OverflowVolume == 0.0, $"{name} small initial state must not overflow.");
                Assert(Math.Abs(diag.ConservationError) < 1e-12, $"{name} conservation error is tiny ({diag.ConservationError:E3}).");
            }
        }

        private static void TestComplexNlsRingDispersion()
        {
            const int nodes = 16;
            GraphLatticeTopology ring = GraphLatticeTopology.Ring(nodes);
            double k = 2.0 * Math.PI / nodes;
            // Regular ring, unit base weight, static unit cost: every normalized edge weight is 1/2, so the
            // Laplacian eigenvalue of plane-wave mode k is 2 * (1/2) * (1 - cos k).
            double lambda = 1.0 - Math.Cos(k);
            const double amplitude = 0.05;

            GraphLatticeSystem Make()
            {
                GraphLatticeSystem system = NewSystem(ring, 2, new ComplexNlsWaveLaw(rate: 1.0, nonlinearity: 0.0),
                    new StaticCostLaw(1.0));
                for (int node = 0; node < nodes; node++)
                {
                    VecN state = new VecN(2);
                    state[0] = amplitude * Math.Cos(k * node);
                    state[1] = 0.0;
                    system.SetNodeState(node, state);
                }
                return system;
            }

            // One step of the linear rotation: re is unchanged and im = -dt * lambda * re (d im/dt = -L re).
            double dt = 0.01;
            GraphLatticeSystem oneStep = Make();
            oneStep.Step(dt);
            for (int node = 0; node < nodes; node++)
            {
                VecN state = oneStep.GetNodeState(node);
                AssertEqual(state[0], amplitude * Math.Cos(k * node), $"NLS one-step re at node {node}", 1e-15);
                AssertEqual(state[1], -dt * lambda * state[0], $"NLS one-step im at node {node}", 1e-14);
            }

            // A purely imaginary mode drives the real component with the opposite sign.
            GraphLatticeSystem imaginary = NewSystem(ring, 2, new ComplexNlsWaveLaw(rate: 1.0, nonlinearity: 0.0),
                new StaticCostLaw(1.0));
            for (int node = 0; node < nodes; node++)
            {
                VecN state = new VecN(2);
                state[0] = 0.0;
                state[1] = amplitude * Math.Cos(k * node);
                imaginary.SetNodeState(node, state);
            }
            imaginary.Step(dt);
            for (int node = 0; node < nodes; node++)
            {
                VecN state = imaginary.GetNodeState(node);
                AssertEqual(state[1], amplitude * Math.Cos(k * node), $"NLS imaginary mode stays imaginary at node {node}", 1e-15);
                AssertEqual(state[0], dt * lambda * state[1], $"NLS one-step re response at node {node}", 1e-14);
            }

            // Multi-step: per mode the explicit rotation is M = [[1, a], [-a, 1]] with a = lambda * dt, so
            // M^m = r^m [[cos(m phi), sin(m phi)], [-sin(m phi), cos(m phi)]], r = sqrt(1 + a^2), phi = atan(a).
            const int steps = 200;
            GraphLatticeSystem many = Make();
            for (int step = 0; step < steps; step++) many.Step(dt);
            double a = lambda * dt;
            double radius = Math.Sqrt(1.0 + a * a);
            double phi = Math.Atan(a);
            double scale = Math.Pow(radius, steps);
            for (int node = 0; node < nodes; node++)
            {
                VecN state = many.GetNodeState(node);
                double expectedRe = amplitude * Math.Cos(k * node) * scale * Math.Cos(steps * phi);
                double expectedIm = -amplitude * Math.Cos(k * node) * scale * Math.Sin(steps * phi);
                AssertEqual(state[0], expectedRe, $"NLS rotation re at node {node}", 1e-12);
                AssertEqual(state[1], expectedIm, $"NLS rotation im at node {node}", 1e-12);
            }

            // Dispersion: the explicit phase per unit time is phi/dt = lambda - lambda^3 dt^2/3 + O(dt^4), so
            // halving dt must cut the frequency error by about four (second order).
            double FrequencyError(double step)
            {
                GraphLatticeSystem system = Make();
                const int count = 50;
                for (int i = 0; i < count; i++) system.Step(step);
                double real = 0.0, imag = 0.0;
                for (int node = 0; node < nodes; node++)
                {
                    double projection = Math.Cos(k * node);
                    VecN state = system.GetNodeState(node);
                    real += state[0] * projection;
                    imag += state[1] * projection;
                }
                double measuredPhase = Math.Atan2(-imag, real);
                return Math.Abs(measuredPhase / (count * step) - lambda);
            }
            double coarseError = FrequencyError(0.02);
            double fineError = FrequencyError(0.01);
            Assert(coarseError > 0.0, "Coarse NLS frequency error is measurable.");
            double ratio = coarseError / fineError;
            Assert(ratio > 3.5 && ratio < 4.5, $"NLS phase error is second order (ratio {ratio:F3}).");
        }

        private static void TestSecondOrderWaveAnalytic()
        {
            const int nodes = 16;
            GraphLatticeTopology ring = GraphLatticeTopology.Ring(nodes);
            double k = 2.0 * Math.PI / nodes;
            // Regular ring with unit base weight and static unit cost: every normalized edge weight is 1/2,
            // so the Laplacian eigenvalue of plane-wave mode k is 1 - cos k.
            double lambda = 1.0 - Math.Cos(k);
            double omega = Math.Sqrt(lambda);
            const double amplitude = 0.02;

            GraphLatticeSystem Make()
            {
                GraphLatticeSystem system = NewSystem(ring, 2, new SecondOrderWaveLaw(rate: 1.0), new StaticCostLaw(1.0));
                for (int node = 0; node < nodes; node++)
                {
                    VecN state = new VecN(2);
                    state[0] = amplitude * Math.Cos(k * node);
                    state[1] = 0.0;
                    system.SetNodeState(node, state);
                }
                return system;
            }

            // Position-Verlet on the mode: v = -dt * lambda * (u + dt v / 2) by edge transfer, then
            // u = u + dt (v + v) / 2 by local update. The ring mode has zero mean velocity, so the gauge is inert.
            double dt = 0.1;
            double a = dt * dt * lambda;
            double theta = Math.Acos(1.0 - 0.5 * a);
            double omegaD = Math.Sqrt(lambda) / Math.Sqrt(1.0 - 0.25 * a);
            GraphLatticeSystem one = Make();
            one.Step(dt);
            for (int node = 0; node < nodes; node++)
            {
                VecN state = one.GetNodeState(node);
                double u0 = amplitude * Math.Cos(k * node);
                AssertEqual(state[1], -omegaD * Math.Sin(theta) * u0, $"second-order one-step v at node {node}", 1e-14);
                AssertEqual(state[0], Math.Cos(theta) * u0, $"second-order one-step u at node {node}", 1e-14);
            }

            // Multi-step: the mode is (u_m, v_m) = (cos(m theta), -omegaD sin(m theta)) times the mode shape.
            const int steps = 20;
            GraphLatticeSystem many = Make();
            for (int step = 0; step < steps; step++) many.Step(dt);
            double expectedU = Math.Cos(steps * theta);
            double expectedV = -omegaD * Math.Sin(steps * theta);
            for (int node = 0; node < nodes; node++)
            {
                VecN state = many.GetNodeState(node);
                double mode = amplitude * Math.Cos(k * node);
                AssertEqual(state[0], mode * expectedU, $"second-order rotation u at node {node}", 1e-13);
                AssertEqual(state[1], mode * expectedV, $"second-order rotation v at node {node}", 1e-13);
            }

            // The exactly conserved quadratic invariant is V^2 + omegaD^2 U^2, so the mode neither decays nor grows.
            double invariant = expectedV * expectedV + omegaD * omegaD * expectedU * expectedU;
            AssertEqual(invariant, omegaD * omegaD, "second-order wave preserves its discrete energy", 1e-12);

            // Second-order global error: halving dt must cut the error against the exact
            // u = A cos(omega t), v = -A omega sin(omega t) solution by about four.
            double SolutionError(double step)
            {
                GraphLatticeSystem system = Make();
                int count = (int)Math.Round(2.0 / step);
                for (int i = 0; i < count; i++) system.Step(step);
                double time = count * step;
                double total = 0.0;
                for (int node = 0; node < nodes; node++)
                {
                    VecN state = system.GetNodeState(node);
                    double mode = Math.Cos(k * node);
                    double exactU = amplitude * mode * Math.Cos(omega * time);
                    double exactV = -amplitude * mode * omega * Math.Sin(omega * time);
                    double du = state[0] - exactU;
                    double dv = (state[1] - exactV) / omega;
                    total += du * du + dv * dv;
                }
                return Math.Sqrt(total);
            }
            double coarse = SolutionError(0.2);
            double fine = SolutionError(0.1);
            Assert(coarse > 0.0, "Second-order coarse error is measurable.");
            double ratio = coarse / fine;
            Assert(ratio > 3.5 && ratio < 4.5, $"Second-order wave error is second order (ratio {ratio:F3}).");

            // Headless path: dimension 2 with the velocity channel as the canonical load channel.
            string dir = TempDir();
            try
            {
                string json = GraphConfig
                    .Replace("\"dimensions\": 3", "\"dimensions\": 2", StringComparison.Ordinal)
                    .Replace("\"wave\": \"linear\"", "\"wave\": \"second-order\"", StringComparison.Ordinal)
                    .Replace("\"rate\": 0.5", "\"rate\": 1.0", StringComparison.Ordinal)
                    .Replace("\"canonicalLoadChannel\": 2", "\"canonicalLoadChannel\": 1", StringComparison.Ordinal);
                SimRunResult result = SimRunner.Run(WriteConfig(dir, json), dir);
                Assert(result.WaveLaw == "second-order" && result.RowCount == 3,
                    "Second-order wave runs through the headless runner.");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestDirectionalBlocking()
        {
            // Positive flux into a node at +1: blocked at +1 and the excess is redirected to the neighbor.
            {
                GraphLatticeTopology topology = GraphLatticeTopology.Chain(2);
                GraphLatticeSystem system = NewSystem(topology, 2, new TransferWaveLaw(0.2), new StaticCostLaw(1.0),
                    new GraphLatticeOptions { CanonicalLoadChannel = 1, CMin = 0.1, CMax = 10.0, MaxCascadeHops = 4 });
                system.SetNodeState(0, new VecN(0.0, 0.9));
                system.SetNodeState(1, new VecN(0.0, 1.0));
                system.Step(0.01);
                AssertEqual(system.GetSignedLoad(0), 0.9, "positive blocked overflow returns to the donor", 1e-12);
                AssertEqual(system.GetSignedLoad(1), 1.0, "positive bound clamps node 1", 1e-12);
                GraphLatticeDiagnostics diag = system.Diagnostics();
                AssertEqual(diag.OverflowVolume, 0.2, "positive overflow volume", 1e-12);
                AssertEqual(diag.OverflowResidual, 0.0, "positive overflow absorbed", 1e-12);
                Assert(Math.Abs(diag.ConservationError + diag.OverflowResidual) < 1e-12, "conservation equals minus overflow residual.");
            }

            // Negative flux into a node at -1: blocked at -1 and redirected.
            {
                GraphLatticeTopology topology = GraphLatticeTopology.Chain(2);
                GraphLatticeSystem system = NewSystem(topology, 2, new TransferWaveLaw(-0.2), new StaticCostLaw(1.0),
                    new GraphLatticeOptions { CanonicalLoadChannel = 1, CMin = 0.1, CMax = 10.0, MaxCascadeHops = 4 });
                system.SetNodeState(0, new VecN(0.0, -0.9));
                system.SetNodeState(1, new VecN(0.0, -1.0));
                system.Step(0.01);
                AssertEqual(system.GetSignedLoad(0), -0.9, "negative blocked overflow returns to the donor", 1e-12);
                AssertEqual(system.GetSignedLoad(1), -1.0, "negative bound clamps node 1", 1e-12);
                GraphLatticeDiagnostics diag = system.Diagnostics();
                AssertEqual(diag.OverflowVolume, 0.2, "negative overflow volume", 1e-12);
                AssertEqual(diag.OverflowResidual, 0.0, "negative overflow absorbed", 1e-12);
            }
        }

        private static void TestOppositeSignAcceptance()
        {
            // Node at +1 receiving negative flux moves away from the bound and is accepted.
            {
                GraphLatticeTopology topology = GraphLatticeTopology.Chain(2);
                GraphLatticeSystem system = NewSystem(topology, 2, new TransferWaveLaw(-0.2), new StaticCostLaw(1.0),
                    new GraphLatticeOptions { CanonicalLoadChannel = 1, CMin = 0.1, CMax = 10.0 });
                system.SetNodeState(0, new VecN(0.0, -0.9));
                system.SetNodeState(1, new VecN(0.0, 1.0));
                system.Step(0.01);
                AssertEqual(system.GetSignedLoad(1), 0.8, "negative flux accepted at +1", 1e-12);
                Assert(system.Diagnostics().OverflowVolume == 0.0, "no overflow when flux moves away from +1.");
            }
            {
                GraphLatticeTopology topology = GraphLatticeTopology.Chain(2);
                GraphLatticeSystem system = NewSystem(topology, 2, new TransferWaveLaw(0.2), new StaticCostLaw(1.0),
                    new GraphLatticeOptions { CanonicalLoadChannel = 1, CMin = 0.1, CMax = 10.0 });
                system.SetNodeState(0, new VecN(0.0, 0.9));
                system.SetNodeState(1, new VecN(0.0, -1.0));
                system.Step(0.01);
                AssertEqual(system.GetSignedLoad(1), -0.8, "positive flux accepted at -1", 1e-12);
                Assert(system.Diagnostics().OverflowVolume == 0.0, "no overflow when flux moves away from -1.");
            }
        }

        private static void TestCapacityAwareSplitting()
        {
            GraphLatticeTopology topology = new GraphLatticeTopology(3, new[]
            {
                new GraphLatticeEdge(0, 1), new GraphLatticeEdge(0, 2),
            });
            OverflowRedistributor redistributor = new OverflowRedistributor(topology, 1, 0, 4);
            double[] state = { 2.0, 0.5, 0.0 };
            double[] costs = { 1.0, 2.0 };
            OverflowStats stats = redistributor.Redistribute(state, costs);
            AssertEqual(stats.OverflowVolume, 1.0, "overflow volume", 1e-12);
            AssertEqual(stats.RedistributedVolume, 1.0, "redistributed volume", 1e-12);
            AssertEqual(stats.ResidualLoad, 0.0, "no residual", 1e-12);
            AssertArrayEqual(state, new[] { 1.0, 1.0, 0.5 }, "capacity-aware final state");
        }

        private static void TestLowestCostDiversion()
        {
            GraphLatticeTopology topology = new GraphLatticeTopology(3, new[]
            {
                new GraphLatticeEdge(0, 1), new GraphLatticeEdge(0, 2),
            });
            OverflowRedistributor redistributor = new OverflowRedistributor(topology, 1, 0, 4);
            double[] state = { 1.25, 0.9, 0.8 };
            OverflowStats stats = redistributor.Redistribute(state, new[] { 1.0, 2.0 });
            AssertEqual(stats.ResidualLoad, 0.0, "low-cost diversion residual", 1e-12);
            AssertArrayEqual(state, new[] { 1.0, 1.0, 0.95 }, "lower-cost neighbor fills first");

            double[] reverseState = { 1.25, 0.9, 0.8 };
            redistributor.Redistribute(reverseState, new[] { 2.0, 1.0 });
            AssertArrayEqual(reverseState, new[] { 1.0, 0.9833333333333333, 0.9666666666666667 }, "reversed costs shift diversion", 1e-12);
        }

        private static void TestCascadeAndResidual()
        {
            GraphLatticeTopology topology = GraphLatticeTopology.Chain(3);
            double[] costs = { 1.0, 1.0 };
            double[] state1 = { 1.5, 1.0, 0.0 };
            OverflowStats stats1 = new OverflowRedistributor(topology, 1, 0, 1).Redistribute(state1, costs);
            AssertEqual(stats1.OverflowVolume, 0.5, "cascade overflow volume", 1e-12);
            AssertEqual(stats1.ResidualLoad, 0.5, "hop cap leaves residual", 1e-12);
            AssertArrayEqual(state1, new[] { 1.0, 1.0, 0.0 }, "hop cap blocks node 2");

            double[] state2 = { 1.5, 1.0, 0.0 };
            OverflowStats stats2 = new OverflowRedistributor(topology, 1, 0, 2).Redistribute(state2, costs);
            AssertEqual(stats2.OverflowVolume, 0.5, "two-hop overflow volume", 1e-12);
            AssertEqual(stats2.ResidualLoad, 0.0, "two-hop cascade absorbs all", 1e-12);
            AssertArrayEqual(state2, new[] { 1.0, 1.0, 0.5 }, "two-hop cascade reaches node 2");
        }

        private static void TestResidualConservation()
        {
            // Isolated saturated node.
            GraphLatticeTopology isolated = new GraphLatticeTopology(1, Array.Empty<GraphLatticeEdge>());
            double[] state = { 1.6 };
            double before = state.Sum();
            OverflowStats stats = new OverflowRedistributor(isolated, 1, 0, 4).Redistribute(state, Array.Empty<double>());
            AssertEqual(stats.ResidualLoad, 0.6, "isolated residual", 1e-12);
            AssertEqual(stats.RedistributedVolume, 0.0, "isolated redistributed", 1e-12);
            AssertEqual(state[0], 1.0, "isolated clamped", 1e-12);
            AssertEqual(state.Sum() - before + stats.ResidualLoad, 0.0, "isolated conservation error equals minus residual", 1e-12);

            // Full graph: every neighbor is saturated in the same direction.
            GraphLatticeTopology triangle = new GraphLatticeTopology(3, new[]
            {
                new GraphLatticeEdge(0, 1), new GraphLatticeEdge(1, 2), new GraphLatticeEdge(0, 2),
            });
            double[] fullState = { 2.0, 1.0, 1.0 };
            double fullBefore = fullState.Sum();
            OverflowStats fullStats = new OverflowRedistributor(triangle, 1, 0, 3).Redistribute(fullState, new[] { 1.0, 1.0, 1.0 });
            AssertEqual(fullStats.OverflowVolume, 1.0, "full graph overflow volume", 1e-12);
            AssertEqual(fullStats.ResidualLoad, 1.0, "full graph residual", 1e-12);
            AssertArrayEqual(fullState, new[] { 1.0, 1.0, 1.0 }, "full graph stays clamped");
            AssertEqual(fullState.Sum() - fullBefore + fullStats.ResidualLoad, 0.0, "full graph conservation matches residual", 1e-12);
        }

        private static void TestCostClamping()
        {
            GraphLatticeTopology topology = GraphLatticeTopology.Chain(2);
            GraphLatticeSystem low = NewSystem(topology, 1, new ZeroWaveLaw(), new StaticCostLaw(0.01),
                new GraphLatticeOptions { CMin = 0.5, CMax = 2.0 });
            AssertEqual(low.GetEdgeCost(0), 0.5, "C_min clamps small static cost", 1e-12);
            GraphLatticeSystem high = NewSystem(topology, 1, new ZeroWaveLaw(), new StaticCostLaw(100.0),
                new GraphLatticeOptions { CMin = 0.5, CMax = 2.0 });
            AssertEqual(high.GetEdgeCost(0), 2.0, "C_max clamps large static cost", 1e-12);

            GraphLatticeSystem compressed = NewSystem(topology, 1, new ZeroWaveLaw(), new LoadCompressedCostLaw(1.0, 100.0, 2.0, 0.0),
                new GraphLatticeOptions { CMin = 0.1, CMax = 10.0 });
            compressed.SetNodeState(0, new VecN(1.0));
            compressed.Step(0.1);
            AssertEqual(compressed.GetEdgeCost(0), 10.0, "load-compressed cost clamps at C_max", 1e-12);

            // The dispersion weight is base / cost^2, so extreme clamps are rejected instead of
            // silently overflowing to zero or NaN weights.
            AssertThrows<ArgumentOutOfRangeException>(
                () => NewSystem(topology, 1, new ZeroWaveLaw(), new StaticCostLaw(1.0),
                    new GraphLatticeOptions { CMin = 0.1, CMax = 1e200 }),
                "extreme CMax is rejected");
            AssertThrows<ArgumentOutOfRangeException>(
                () => NewSystem(topology, 1, new ZeroWaveLaw(), new StaticCostLaw(1.0),
                    new GraphLatticeOptions { CMin = 1e-200, CMax = 1.0 }),
                "extreme CMin is rejected");
        }

        private static void TestRelaxedCost()
        {
            GraphLatticeTopology topology = GraphLatticeTopology.Chain(2);
            GraphLatticeSystem system = NewSystem(topology, 1, new ZeroWaveLaw(),
                new StatefulRelaxedCostLaw(1.0, 4.0, 2.0, 1.0),
                new GraphLatticeOptions { CMin = 0.1, CMax = 10.0 });
            AssertEqual(system.GetEdgeCost(0), 1.0, "initial relaxed cost is base target");
            system.SetNodeState(0, new VecN(1.0));
            system.Step(0.5);
            double expected = 1.0 + (1.0 - Math.Exp(-0.5)) * (3.0 - 1.0);
            AssertEqual(system.GetEdgeCost(0), expected, "stateful relaxed exponential blend", 1e-12);
        }

        private sealed class CountingCostLaw : IRoutingCostLaw
        {
            public int Calls { get; private set; }
            public string Name => "counting";
            public IReadOnlyDictionary<string, double> Parameters { get; } = new Dictionary<string, double>();
            public void UpdateCosts(RoutingCostContext context, double dt)
            {
                Calls++;
                for (int e = 0; e < context.EdgeCount; e++) context.OutputCosts[e] = 1.0;
            }
        }

        private static void TestCostFrozenPerTick()
        {
            CountingCostLaw law = new CountingCostLaw();
            GraphLatticeSystem system = NewSystem(GraphLatticeTopology.Chain(4), 1, new ZeroWaveLaw(), law);
            Assert(law.Calls == 1, "constructor initializes costs once.");
            system.Step(0.1);
            Assert(law.Calls == 2, "one cost update per tick.");
            system.Step(0.1);
            system.Step(0.1);
            Assert(law.Calls == 4, "three ticks add three cost updates.");
        }

        private static void TestCostTiming()
        {
            GraphLatticeTopology topology = GraphLatticeTopology.Chain(2);
            IRoutingCostLaw costA = new LoadCompressedCostLaw(1.0, 4.0, 2.0, 0.0);
            GraphLatticeSystem pre = NewSystem(topology, 1, new LinearWaveLaw(1.0), costA,
                new GraphLatticeOptions { CostTiming = GraphLatticeCostTiming.PreWave, CMin = 0.1, CMax = 10.0 });
            pre.SetNodeState(0, new VecN(1.0));
            pre.Step(0.1);
            AssertEqual(pre.GetEdgeCost(0), 3.0, "pre-wave cost uses current loads", 1e-12);

            IRoutingCostLaw costB = new LoadCompressedCostLaw(1.0, 4.0, 2.0, 0.0);
            GraphLatticeSystem post = NewSystem(topology, 1, new LinearWaveLaw(1.0), costB,
                new GraphLatticeOptions { CostTiming = GraphLatticeCostTiming.PostWave, CMin = 0.1, CMax = 10.0 });
            post.SetNodeState(0, new VecN(1.0));
            post.Step(0.1);
            double expectedPost = 1.0 + 4.0 * 0.5 * (0.9 * 0.9 + 0.1 * 0.1);
            AssertEqual(post.GetEdgeCost(0), expectedPost, "post-wave cost uses proposed loads", 1e-12);
        }

        private static void TestSplashPropagation()
        {
            GraphLatticeTopology topology = GraphLatticeTopology.Chain(2);
            GraphLatticeSystem splash = NewSystem(topology, 2, new LinearWaveLaw(1.0), new StaticCostLaw(1.0),
                new GraphLatticeOptions { CanonicalLoadChannel = 1, SplashPropagation = true, CMin = 0.1, CMax = 10.0 });
            GraphLatticeSystem inert = NewSystem(topology, 2, new LinearWaveLaw(1.0), new StaticCostLaw(1.0),
                new GraphLatticeOptions { CanonicalLoadChannel = 1, SplashPropagation = false, CMin = 0.1, CMax = 10.0 });
            foreach (GraphLatticeSystem system in new[] { splash, inert })
            {
                system.SetNodeState(0, new VecN(0.0, 0.8));
                system.SetNodeState(1, new VecN(0.0, -0.2));
            }
            splash.Step(0.1);
            inert.Step(0.1);
            Assert(Math.Abs(splash.GetNodeState(0)[1] - 0.8) > 1e-6, "splash mode moves canonical load as wave flux.");
            AssertEqual(inert.GetNodeState(0)[1], 0.8, "inert ballast freezes canonical load", 1e-15);
            AssertEqual(inert.GetNodeState(1)[1], -0.2, "inert ballast freezes receiver canonical load", 1e-15);
            AssertEqual(splash.GetNodeState(0)[1] + splash.GetNodeState(1)[1], 0.6, "splash conserves canonical total", 1e-12);

            // A local-update law must also respect inert ballast when the canonical channel is a position component.
            GraphLatticeSystem localInert = NewSystem(topology, 2, new SecondOrderWaveLaw(1.0), new StaticCostLaw(1.0),
                new GraphLatticeOptions { CanonicalLoadChannel = 0, SplashPropagation = false, CMin = 0.1, CMax = 10.0 });
            localInert.SetNodeState(0, new VecN(0.3, 0.1));
            localInert.SetNodeState(1, new VecN(-0.1, 0.2));
            localInert.Step(0.1);
            AssertEqual(localInert.GetNodeState(0)[0], 0.3, "inert ballast freezes a local-update canonical channel", 1e-15);
            Assert(Math.Abs(localInert.GetNodeState(0)[1] - 0.1) > 1e-6, "local-update velocity still moves under inert ballast.");
        }

        private static GraphLatticeSystem BuildReplaySystem()
        {
            GraphLatticeTopology topology = GraphLatticeTopology.RandomGeometric(18, 0.45, 20261215, 2, true);
            GraphLatticeSystem system = NewSystem(topology, 4,
                new ComplexNlsWaveLaw(0.7, 0.5), new LoadCompressedCostLaw(1.0, 2.0, 2.0, 0.25),
                new GraphLatticeOptions { CanonicalLoadChannel = 3, CMin = 0.2, CMax = 8.0, MaxCascadeHops = 4 });
            SeededRandom rng = new SeededRandom(99);
            for (int node = 0; node < topology.NodeCount; node++)
            {
                VecN state = new VecN(4);
                for (int c = 0; c < 4; c++) state[c] = (2.0 * rng.NextDouble() - 1.0) * 0.08;
                system.SetNodeState(node, state);
            }
            return system;
        }

        private static void TestSystemReplayDeterminism()
        {
            GraphLatticeSystem a = BuildReplaySystem();
            GraphLatticeSystem b = BuildReplaySystem();
            for (int step = 0; step < 25; step++)
            {
                a.Step(0.03);
                b.Step(0.03);
                Assert(a.GetEdgeCost(0) == b.GetEdgeCost(0), $"edge cost identical at step {step}");
                for (int node = 0; node < a.Topology.NodeCount; node++)
                {
                    VecN sa = a.GetNodeState(node), sb = b.GetNodeState(node);
                    for (int c = 0; c < a.Dimension; c++)
                        Assert(sa[c] == sb[c], $"node {node} component {c} differs at step {step}: {sa[c]} vs {sb[c]}");
                }
                GraphLatticeDiagnostics da = a.Diagnostics(), db = b.Diagnostics();
                Assert(da.TotalLoad == db.TotalLoad && da.PeakSaturation == db.PeakSaturation &&
                       da.OverflowResidual == db.OverflowResidual, $"diagnostics identical at step {step}");
            }
        }

        private static void TestGraphConfigValidation()
        {
            SimConfig valid = SimConfig.Parse(GraphConfig);
            Assert(valid.Module == "graphlattice" && valid.GraphLattice != null, "Valid graph config parses.");
            Assert(valid.GraphLattice!.Topology.NodeCount == 8 && valid.GraphLattice.Topology.EdgeCount == 8, "Ring topology parsed.");
            Assert(valid.GraphLattice.ConfigHash.Length == 64, "Config hash is SHA-256 hex.");
            AssertEqual(valid.GraphLattice.WaveParameters["rate"], 0.5, "Resolved wave rate");
            AssertEqual(valid.GraphLattice.RoutingCostParameters["loadGain"], 2.0, "Resolved routing cost parameter");
            Assert(valid.GraphLattice.RoutingCostParameters.ContainsKey("baseCost"), "Resolved parameters include defaults.");

            string Replace(string from, string to)
            {
                Assert(GraphConfig.Contains(from, StringComparison.Ordinal), "Fixture missing: " + from);
                return GraphConfig.Replace(from, to, StringComparison.Ordinal);
            }

            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"module\": \"graphlattice\"", "\"module\": \"fluid\"")), "Unknown module.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"kind\": \"ring\"", "\"kind\": \"hypercube\"")), "Unknown topology kind.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"wave\": \"linear\"", "\"wave\": \"nope\"")), "Unknown wave law.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"routingCost\": \"load-compressed\"", "\"routingCost\": \"nope\"")), "Unknown routing law.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"rate\": 0.5", "\"rate\": 0.0")), "Out-of-bounds wave parameter.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"rate\": 0.5", "\"rate\": 0.5, \"bogus\": 1")), "Unknown wave parameter.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"loadGain\": 2.0", "\"loadGain\": -1.0")), "Out-of-bounds routing parameter.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace(", \"routingCost\": \"load-compressed\"", "")), "Missing routingCost law.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"routingCost\": \"load-compressed\"", "\"routingCost\": \"load-compressed\", \"other\": \"static\"")), "Unknown law role.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"wave\": \"linear\"", "\"wave\": \"complex-nls\"")), "Complex NLS needs even dimension.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"wave\": \"linear\"", "\"wave\": \"second-order\"")), "Second-order wave needs even dimension.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"cMin\": 0.2", "\"cMin\": 0.0")), "CMin must be positive.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"cMax\": 5.0", "\"cMax\": 0.1")), "CMax must be at least CMin.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"maxCascadeHops\": 4", "\"maxCascadeHops\": 0")), "Cascade hop cap must be positive.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"costTiming\": \"postWave\"", "\"costTiming\": \"later\"")), "Bad cost timing.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"topology\": { \"kind\": \"ring\", \"nodes\": 8 }", "\"topology\": { \"kind\": \"chain\", \"nodes\": 1 }")), "Chain needs two nodes.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"topology\": { \"kind\": \"ring\", \"nodes\": 8 }", "\"topology\": { \"kind\": \"random-geometric\", \"nodes\": 8 }")), "Random geometric needs radius.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"topology\": { \"kind\": \"ring\", \"nodes\": 8 }", "\"topology\": { \"kind\": \"square\", \"rows\": 1, \"columns\": 3 }")), "Square needs at least 2 rows.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Replace("\"laws\":", "\"particles\": [], \"laws\":")), "Graph lattice rejects particles.");

            string withState = GraphConfig.Replace("\"lattice\": {", "\"lattice\": { \"initialState\": [[0,0,0],[0,0,0],[0,0,0],[0,0,0],[0,0,0],[0,0,0],[0,0,0],[0,0,0]],", StringComparison.Ordinal);
            SimConfig parsedState = SimConfig.Parse(withState);
            Assert(parsedState.GraphLattice!.InitialState != null && parsedState.GraphLattice.InitialState!.Count == 8, "Explicit initial state parsed.");
            string badState = GraphConfig.Replace("\"lattice\": {", "\"lattice\": { \"initialState\": [[2,0,0],[0,0,0],[0,0,0],[0,0,0],[0,0,0],[0,0,0],[0,0,0],[0,0,0]],", StringComparison.Ordinal);
            AssertThrows<SimConfigException>(() => SimConfig.Parse(badState), "Out-of-bounds initial load rejected.");
            string shortState = GraphConfig.Replace("\"lattice\": {", "\"lattice\": { \"initialState\": [[0,0,0]],", StringComparison.Ordinal);
            AssertThrows<SimConfigException>(() => SimConfig.Parse(shortState), "Wrong initial state count rejected.");
        }

        private static void TestGraphHeadlessRun()
        {
            string dir = TempDir();
            try
            {
                string configPath = WriteConfig(dir, GraphConfig);
                SimRunResult result = SimRunner.Run(configPath, dir);
                Assert(result.Module == "graphlattice", "Result module.");
                Assert(result.RowCount == 3, $"Expected 3 diagnostics rows, got {result.RowCount}.");
                Assert(result.WaveLaw == "linear" && result.RoutingCostLaw == "load-compressed", "Resolved law names returned.");
                Assert(result.ConfigHash.Length == 64, "Result carries config hash.");
                Assert(File.Exists(result.MetadataPath), "Metadata sidecar written.");
                SimConfig parsed = SimConfig.Parse(GraphConfig);
                Assert(result.ConfigHash == parsed.GraphLattice!.ConfigHash, "Result hash matches parsed config hash.");

                SimResultTable table = SimResultFile.ReadCsv(result.FilePath);
                Assert(table.Columns.Count == 13, "Diagnostics table has 13 columns.");
                Assert(table.Columns.SequenceEqual(new[]
                {
                    "step", "time", "totalLoad", "totalAbsoluteLoad", "conservationError", "peakSaturation",
                    "activeCount", "overflowVolume", "overflowRedistributed", "overflowResidual",
                    "normSquared", "waveEnergy", "pendingResidual",
                }), "Diagnostics column names.");
                Assert(table.Rows.Count == 3, "CSV row count matches result.");
                Assert(table.Rows[0][0] == 0.0 && table.Rows[1][0] == 5.0 && table.Rows[2][0] == 10.0, "Diagnostics recorded at 0, 5, 10.");
                AssertEqual(result.FinalTotalLoad, table.Rows[2][2], "Final total load matches last diagnostics row", 1e-15);

                using JsonDocument meta = JsonDocument.Parse(File.ReadAllText(result.MetadataPath));
                Assert(meta.RootElement.GetProperty("module").GetString() == "graphlattice", "Metadata module.");
                Assert(meta.RootElement.GetProperty("configHash").GetString() == result.ConfigHash, "Metadata hash matches.");
                Assert(meta.RootElement.GetProperty("seed").GetUInt64() == 123UL, "Metadata seed.");
                AssertEqual(meta.RootElement.GetProperty("lawParameters").GetProperty("wave").GetProperty("rate").GetDouble(), 0.5, "Metadata wave parameter");
                Assert(meta.RootElement.GetProperty("laws").GetProperty("routingCost").GetString() == "load-compressed", "Metadata routing law.");
                Assert(meta.RootElement.GetProperty("topology").GetProperty("nodes").GetInt32() == 8, "Metadata topology nodes.");

                string dirB = TempDir();
                try
                {
                    string configPathB = WriteConfig(dirB, GraphConfig);
                    SimRunResult resultB = SimRunner.Run(configPathB, dirB);
                    Assert(resultB.ConfigHash == result.ConfigHash, "Same config hash in fresh directory.");
                    Assert(File.ReadAllBytes(result.FilePath).AsSpan().SequenceEqual(File.ReadAllBytes(resultB.FilePath)),
                        "Graph lattice CSV output is byte-identical for the same config.");
                    Assert(File.ReadAllBytes(result.MetadataPath).AsSpan().SequenceEqual(File.ReadAllBytes(resultB.MetadataPath)),
                        "Graph lattice metadata is byte-identical for the same config.");
                }
                finally
                {
                    Cleanup(dirB);
                }
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestGraphBinaryRun()
        {
            string dir = TempDir();
            try
            {
                string csvConfig = WriteConfig(dir, GraphConfig, "csv.json");
                string binConfig = WriteConfig(dir, GraphConfig
                    .Replace("\"runName\": \"glrun\"", "\"runName\": \"glbin\"", StringComparison.Ordinal)
                    .Replace("\"format\": \"csv\"", "\"format\": \"bin\"", StringComparison.Ordinal), "bin.json");
                SimRunResult csv = SimRunner.Run(csvConfig, dir);
                SimRunResult bin = SimRunner.Run(binConfig, dir);
                Assert(bin.FilePath.EndsWith("glbin.bin", StringComparison.Ordinal), "Binary extension.");
                SimResultTable a = SimResultFile.ReadCsv(csv.FilePath);
                SimResultTable b = SimResultFile.ReadBinary(bin.FilePath);
                Assert(a.Columns.SequenceEqual(b.Columns) && a.Rows.Count == b.Rows.Count, "Binary schema matches CSV.");
                for (int r = 0; r < a.Rows.Count; r++)
                    AssertArrayEqual(b.Rows[r], a.Rows[r], $"binary row {r}", 0.0);
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestGraphBridgeRun()
        {
            string dir = TempDir();
            try
            {
                string config = GraphConfig
                    .Replace("\"outputDir\": \"glout\",", "\"outputDir\": \"glout\", \"graphDir\": \"graph\",", StringComparison.Ordinal)
                    .Replace("\"steps\": 10", "\"steps\": 5", StringComparison.Ordinal)
                    .Replace("\"diagnosticsEvery\": 5", "\"diagnosticsEvery\": 5", StringComparison.Ordinal)
                    .Replace("\"costTiming\": \"postWave\"", "\"costTiming\": \"postWave\"", StringComparison.Ordinal);
                SimRunResult result = SimGraphBridge.RunWithGraph(SimConfig.Parse(config), dir);
                Assert(result.Module == "graphlattice" && result.RowCount == 2, "Graph bridge graphlattice result.");
                Assert(File.Exists(result.FilePath), "Graph bridge writes result file.");
                Assert(Directory.Exists(Path.Combine(dir, "graph")), "Graph bridge writes graph store directory.");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        // ---------- test laws ----------

        private sealed class TransferWaveLaw : IWaveLaw
        {
            private readonly double amount;
            public TransferWaveLaw(double amount) { this.amount = amount; }
            public string Name => "test-transfer";
            public IReadOnlyDictionary<string, double> Parameters { get; } = new Dictionary<string, double>();
            public void ComputeFlux(WaveLawContext context, double[] edgeFlux)
            {
                // Edge 0 is (0,1); move 'amount' of the canonical component from node 0 to node 1.
                edgeFlux[0 * context.Dimension + (context.Dimension - 1)] = amount;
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
