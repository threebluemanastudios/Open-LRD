using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>Options for the canonical soliton-stability/eigenstate experiment.</summary>
    public sealed class SolitonExperimentOptions
    {
        /// <summary>Topology geometry: "ring", "chain", or "square". Defaults to "ring".</summary>
        public string Geometry { get; set; } = "ring";

        /// <summary>Number of nodes for ring/chain, or square side length. Defaults to 32.</summary>
        public int Size { get; set; } = 32;

        /// <summary>Node vector dimension. Defaults to 4.</summary>
        public int Dimension { get; set; } = 4;

        /// <summary>Time step. Defaults to 0.02.</summary>
        public double Dt { get; set; } = 0.02;

        /// <summary>Number of simulation steps. Defaults to 120.</summary>
        public int Steps { get; set; } = 120;

        /// <summary>Diagnostics recording interval. Defaults to 1.</summary>
        public int DiagnosticsEvery { get; set; } = 1;

        /// <summary>Reproducibility seed. Defaults to 20261215.</summary>
        public ulong Seed { get; set; } = 20261215;

        /// <summary>Gaussian packet width in lattice spacing units. Defaults to 2.0.</summary>
        public double PacketWidth { get; set; } = 2.0;

        /// <summary>Packet component amplitude. Defaults to 0.15.</summary>
        public double PacketAmplitude { get; set; } = 0.15;

        /// <summary>Optional wave law override; defaults to nonlinear-local-potential with nonlinearity 2.</summary>
        public IWaveLaw? WaveLaw { get; set; }

        /// <summary>Optional routing-cost law override; defaults to static cost 1.</summary>
        public IRoutingCostLaw? RoutingCostLaw { get; set; }

        /// <summary>Optional lattice options override.</summary>
        public GraphLatticeOptions? LatticeOptions { get; set; }
    }

    /// <summary>Options for the geodesic-bending experiment with a saturated cluster and passing packet.</summary>
    public sealed class GeodesicBendingOptions
    {
        /// <summary>Square-lattice rows. Defaults to 28.</summary>
        public int Rows { get; set; } = 28;

        /// <summary>Square-lattice columns. Defaults to 40.</summary>
        public int Columns { get; set; } = 40;

        /// <summary>Node vector dimension. Defaults to 4.</summary>
        public int Dimension { get; set; } = 4;

        /// <summary>Time step. Defaults to 0.05.</summary>
        public double Dt { get; set; } = 0.05;

        /// <summary>Number of simulation steps. Defaults to 80.</summary>
        public int Steps { get; set; } = 80;

        /// <summary>Diagnostics recording interval. Defaults to 1.</summary>
        public int DiagnosticsEvery { get; set; } = 1;

        /// <summary>Reproducibility seed. Defaults to 20261215.</summary>
        public ulong Seed { get; set; } = 20261215;

        /// <summary>Packet impact offset in rows from the cluster center line. Defaults to 4.0.</summary>
        public double ImpactDistance { get; set; } = 4.0;

        /// <summary>Saturated cluster radius in lattice spacing units. Defaults to 3.0.</summary>
        public double ClusterRadius { get; set; } = 3.0;

        /// <summary>Canonical-channel load of nodes inside the cluster radius. Defaults to 0.9.</summary>
        public double ClusterLoad { get; set; } = 0.9;

        /// <summary>Gaussian packet width in lattice spacing units. Defaults to 2.0.</summary>
        public double PacketWidth { get; set; } = 2.0;

        /// <summary>Packet amplitude. Defaults to 0.2.</summary>
        public double PacketAmplitude { get; set; } = 0.2;

        /// <summary>Optional wave law override; defaults to nonlinear-local-potential with nonlinearity 2.</summary>
        public IWaveLaw? WaveLaw { get; set; }

        /// <summary>Optional routing-cost law override; defaults to load-compressed cost with gain 8.</summary>
        public IRoutingCostLaw? RoutingCostLaw { get; set; }

        /// <summary>Optional lattice options override.</summary>
        public GraphLatticeOptions? LatticeOptions { get; set; }
    }

    /// <summary>Options for the two-arm interferometer and optional non-local shortcut experiment.</summary>
    public sealed class InterferometerOptions
    {
        /// <summary>Number of nodes on each arm. Defaults to 8.</summary>
        public int ArmLength { get; set; } = 8;

        /// <summary>Number of nodes in each detector subgraph. Defaults to 2.</summary>
        public int DetectorSize { get; set; } = 2;

        /// <summary>Node vector dimension, at least 2 for real/imaginary phase rotation. Defaults to 4.</summary>
        public int Dimension { get; set; } = 4;

        /// <summary>Time step. Defaults to 0.05.</summary>
        public double Dt { get; set; } = 0.05;

        /// <summary>Number of simulation steps. Defaults to 120.</summary>
        public int Steps { get; set; } = 120;

        /// <summary>Diagnostics recording interval. Defaults to 1.</summary>
        public int DiagnosticsEvery { get; set; } = 1;

        /// <summary>Reproducibility seed. Defaults to 20261215.</summary>
        public ulong Seed { get; set; } = 20261215;

        /// <summary>Initial source amplitude injected into each active arm. Defaults to 0.2.</summary>
        public double Amplitude { get; set; } = 0.2;

        /// <summary>Optional non-local shortcut edge between arm midpoints. Defaults to false.</summary>
        public bool IncludeShortcut { get; set; }

        /// <summary>Base weight of the shortcut edge (models lower cost through stronger coupling). Defaults to 4.0.</summary>
        public double ShortcutWeight { get; set; } = 4.0;

        /// <summary>Arm to block: "none", "a", or "b". Defaults to "none".</summary>
        public string BlockedArm { get; set; } = "none";

        /// <summary>Relative phase rotation applied to arm B's first pair components, in radians. Defaults to 0.</summary>
        public double PhaseShiftRadians { get; set; }

        /// <summary>Optional wave law override; defaults to complex-nls with zero nonlinearity.</summary>
        public IWaveLaw? WaveLaw { get; set; }

        /// <summary>Optional routing-cost law override; defaults to static cost 1.</summary>
        public IRoutingCostLaw? RoutingCostLaw { get; set; }

        /// <summary>Optional lattice options override.</summary>
        public GraphLatticeOptions? LatticeOptions { get; set; }
    }

    /// <summary>Options for the D = 4 two-packet collision benchmark.</summary>
    public sealed class TwoPacketCollisionOptions
    {
        /// <summary>Number of nodes in the random-geometric cloud. Defaults to 1500.</summary>
        public int NodeCount { get; set; } = 1500;

        /// <summary>Random-geometric connection radius in the unit square. Defaults to 0.05.</summary>
        public double Radius { get; set; } = 0.05;

        /// <summary>Time step. Defaults to 0.05.</summary>
        public double Dt { get; set; } = 0.05;

        /// <summary>Number of simulation steps. Defaults to 120.</summary>
        public int Steps { get; set; } = 120;

        /// <summary>Diagnostics recording interval. Defaults to 1.</summary>
        public int DiagnosticsEvery { get; set; } = 1;

        /// <summary>Reproducibility seed for topology and cloud placement. Defaults to 20261215.</summary>
        public ulong Seed { get; set; } = 20261215;

        /// <summary>Gaussian packet width in layout units. Defaults to 0.1.</summary>
        public double PacketWidth { get; set; } = 0.1;

        /// <summary>Base packet component amplitude. Defaults to 0.25.</summary>
        public double PacketAmplitude { get; set; } = 0.25;

        /// <summary>True negates the right packet's polarity; false uses matching polarity. Defaults to false.</summary>
        public bool OppositePolarity { get; set; }

        /// <summary>Optional wave law override; defaults to nonlinear-local-potential with nonlinearity 3.</summary>
        public IWaveLaw? WaveLaw { get; set; }

        /// <summary>Optional routing-cost law override; defaults to load-compressed cost with gain 4.</summary>
        public IRoutingCostLaw? RoutingCostLaw { get; set; }

        /// <summary>Optional lattice options override.</summary>
        public GraphLatticeOptions? LatticeOptions { get; set; }
    }

    /// <summary>Outcome of one canonical graph-lattice experiment.</summary>
    public sealed class GraphLatticeExperimentResult
    {
        internal GraphLatticeExperimentResult(string preset, string configHash, ulong seed, GraphLatticeSystem system,
            GraphLatticeRunMetrics metrics, IReadOnlyList<GraphLatticeDiagnostics> diagnostics)
        {
            Preset = preset;
            ConfigHash = configHash;
            Seed = seed;
            System = system;
            Metrics = metrics;
            Diagnostics = diagnostics;
        }

        /// <summary>Preset name.</summary>
        public string Preset { get; }

        /// <summary>SHA-256 hash of the resolved preset settings and laws, lowercase hex.</summary>
        public string ConfigHash { get; }

        /// <summary>Seed recorded for the run.</summary>
        public ulong Seed { get; }

        /// <summary>Simulation system at its final state.</summary>
        public GraphLatticeSystem System { get; }

        /// <summary>Computed summary metrics.</summary>
        public GraphLatticeRunMetrics Metrics { get; }

        /// <summary>Recorded per-step diagnostics.</summary>
        public IReadOnlyList<GraphLatticeDiagnostics> Diagnostics { get; }
    }

    /// <summary>
    /// Reproducible canonical graph-lattice experiments: soliton stability/eigenstates, geodesic bending,
    /// two-arm interferometer with optional non-local shortcut, and the D = 4 two-packet collision benchmark.
    /// These are headless numerical presets; they record outcomes rather than assuming a particular emergent result.
    /// </summary>
    public static class GraphLatticeExperiments
    {
        /// <summary>Runs one named preset with optional seed/step overrides.</summary>
        /// <param name="presetName">"soliton-stability", "geodesic-bending", "interferometer", or "two-packet-collision".</param>
        /// <param name="seed">Optional seed override.</param>
        /// <param name="steps">Optional step-count override.</param>
        /// <returns>The experiment result.</returns>
        public static GraphLatticeExperimentResult RunPreset(string presetName, ulong? seed = null, int? steps = null)
        {
            if (presetName is null) throw new ArgumentNullException(nameof(presetName));
            switch (presetName)
            {
                case "soliton-stability":
                {
                    SolitonExperimentOptions options = new SolitonExperimentOptions();
                    if (seed.HasValue) options.Seed = seed.Value;
                    if (steps.HasValue) options.Steps = steps.Value;
                    return RunSolitonStability(options);
                }
                case "geodesic-bending":
                {
                    GeodesicBendingOptions options = new GeodesicBendingOptions();
                    if (seed.HasValue) options.Seed = seed.Value;
                    if (steps.HasValue) options.Steps = steps.Value;
                    return RunGeodesicBending(options);
                }
                case "interferometer":
                {
                    InterferometerOptions options = new InterferometerOptions();
                    if (seed.HasValue) options.Seed = seed.Value;
                    if (steps.HasValue) options.Steps = steps.Value;
                    return RunInterferometer(options);
                }
                case "two-packet-collision":
                {
                    TwoPacketCollisionOptions options = new TwoPacketCollisionOptions();
                    if (seed.HasValue) options.Seed = seed.Value;
                    if (steps.HasValue) options.Steps = steps.Value;
                    return RunTwoPacketCollision(options);
                }
                default:
                    throw new ArgumentException($"Unknown graph-lattice experiment preset '{presetName}'.", nameof(presetName));
            }
        }

        /// <summary>Runs the soliton-stability/eigenstate experiment.</summary>
        /// <param name="options">Options; null uses defaults.</param>
        public static GraphLatticeExperimentResult RunSolitonStability(SolitonExperimentOptions? options = null)
        {
            options ??= new SolitonExperimentOptions();
            string geometry = (options.Geometry ?? string.Empty).ToLowerInvariant();
            if (geometry != "ring" && geometry != "chain" && geometry != "square")
                throw new ArgumentException("Geometry must be 'ring', 'chain', or 'square'.", nameof(options));
            if (options.Size < 3) throw new ArgumentOutOfRangeException(nameof(options), "Size must be at least 3.");
            if (options.Dimension < 1 || options.Dimension > 16)
                throw new ArgumentOutOfRangeException(nameof(options), "Dimension must be between 1 and 16.");
            RequirePositiveFinite(options.Dt, "Dt");
            if (options.Steps < 1) throw new ArgumentOutOfRangeException(nameof(options), "Steps must be positive.");
            if (options.DiagnosticsEvery < 1 || options.DiagnosticsEvery > options.Steps)
                throw new ArgumentOutOfRangeException(nameof(options), "DiagnosticsEvery must be in [1, Steps].");
            RequirePositiveFinite(options.PacketWidth, "PacketWidth");
            RequireNonNegativeFinite(options.PacketAmplitude, "PacketAmplitude");

            GraphLatticeTopology topology;
            Func<int, double> distanceFromPacketCenter;
            if (geometry == "ring")
            {
                int size = options.Size;
                topology = GraphLatticeTopology.Ring(size);
                distanceFromPacketCenter = node => Math.Min(node, size - node);
            }
            else if (geometry == "chain")
            {
                int size = options.Size;
                topology = GraphLatticeTopology.Chain(size);
                double center = 0.5 * (size - 1);
                distanceFromPacketCenter = node => Math.Abs(node - center);
            }
            else
            {
                int side = options.Size;
                topology = GraphLatticeTopology.SquareLattice(side, side);
                double center = 0.5 * (side - 1);
                distanceFromPacketCenter = node =>
                {
                    double row = node / side - center;
                    double column = node % side - center;
                    return Math.Sqrt(row * row + column * column);
                };
            }

            IWaveLaw wave = options.WaveLaw ?? new NonlinearLocalPotentialWaveLaw(1.0, 2.0);
            IRoutingCostLaw cost = options.RoutingCostLaw ?? new StaticCostLaw(1.0);
            GraphLatticeOptions latticeOptions = options.LatticeOptions ?? new GraphLatticeOptions { CMin = 0.1, CMax = 10.0 };
            GraphLatticeSystem system = new GraphLatticeSystem(topology, options.Dimension, wave, cost, latticeOptions);
            VecN[] states = new VecN[topology.NodeCount];
            for (int node = 0; node < topology.NodeCount; node++)
            {
                double distance = distanceFromPacketCenter(node);
                double gaussian = Math.Exp(-0.5 * distance * distance / (options.PacketWidth * options.PacketWidth));
                VecN state = new VecN(options.Dimension);
                state[0] = options.PacketAmplitude * gaussian;
                if (options.Dimension >= 2) state[1] = 0.5 * options.PacketAmplitude * gaussian;
                ClampSignedLoad(state);
                states[node] = state;
                system.SetNodeState(node, state);
            }

            double[] initialAbsLoads = AbsoluteLoads(system);
            List<GraphLatticeDiagnostics> diagnostics = system.Simulate(options.Dt, options.Steps, options.DiagnosticsEvery);
            GraphLatticeRunMetrics metrics = GraphLatticeAnalysis.FromDiagnostics(diagnostics, options.Dt * options.DiagnosticsEvery);
            double[] finalAbsLoads = AbsoluteLoads(system);
            metrics.StabilityScore = GraphLatticeAnalysis.ComputeStabilityOverlap(initialAbsLoads, finalAbsLoads);
            double[] finalField = new double[topology.NodeCount];
            for (int node = 0; node < topology.NodeCount; node++) finalField[node] = system.GetNodeState(node)[0];
            metrics.EigenmodeFit = GraphLatticeAnalysis.ComputeEigenmodeFit(finalField);
            double initialPeak = diagnostics[0].PeakSaturation;
            double finalPeak = diagnostics[diagnostics.Count - 1].PeakSaturation;
            double peakRatio = initialPeak > 0.0 ? finalPeak / initialPeak : 0.0;
            metrics.Outcome = initialPeak <= 0.0 ? "vacuum"
                : metrics.StabilityScore >= 0.5 && peakRatio >= 0.5 ? "stable"
                : peakRatio < 0.1 && metrics.StabilityScore < 0.25 ? "dispersed" : "mixed";

            string hash = BuildHash("soliton-stability",
                "geometry=" + geometry,
                "size=" + Int(options.Size),
                "dimension=" + Int(options.Dimension),
                "dt=" + Real(options.Dt),
                "steps=" + Int(options.Steps),
                "diagnosticsEvery=" + Int(options.DiagnosticsEvery),
                "seed=" + options.Seed.ToString(CultureInfo.InvariantCulture),
                "packetWidth=" + Real(options.PacketWidth),
                "packetAmplitude=" + Real(options.PacketAmplitude),
                "wave=" + LawDescription(wave),
                "cost=" + CostDescription(cost),
                "lattice=" + LatticeDescription(latticeOptions, options.Dimension));
            return new GraphLatticeExperimentResult("soliton-stability", hash, options.Seed, system, metrics, diagnostics);
        }

        /// <summary>Runs the geodesic-bending experiment.</summary>
        /// <param name="options">Options; null uses defaults.</param>
        public static GraphLatticeExperimentResult RunGeodesicBending(GeodesicBendingOptions? options = null)
        {
            options ??= new GeodesicBendingOptions();
            if (options.Rows < 5) throw new ArgumentOutOfRangeException(nameof(options), "Rows must be at least 5.");
            if (options.Columns < 8) throw new ArgumentOutOfRangeException(nameof(options), "Columns must be at least 8.");
            if (options.Dimension < 1 || options.Dimension > 16)
                throw new ArgumentOutOfRangeException(nameof(options), "Dimension must be between 1 and 16.");
            RequirePositiveFinite(options.Dt, "Dt");
            if (options.Steps < 1) throw new ArgumentOutOfRangeException(nameof(options), "Steps must be positive.");
            if (options.DiagnosticsEvery < 1 || options.DiagnosticsEvery > options.Steps)
                throw new ArgumentOutOfRangeException(nameof(options), "DiagnosticsEvery must be in [1, Steps].");
            if (!double.IsFinite(options.ImpactDistance))
                throw new ArgumentOutOfRangeException(nameof(options), "ImpactDistance must be finite.");
            RequirePositiveFinite(options.ClusterRadius, "ClusterRadius");
            if (!double.IsFinite(options.ClusterLoad) || options.ClusterLoad < 0.0 || options.ClusterLoad > 1.0)
                throw new ArgumentOutOfRangeException(nameof(options), "ClusterLoad must be in [0, 1].");
            RequirePositiveFinite(options.PacketWidth, "PacketWidth");
            RequireNonNegativeFinite(options.PacketAmplitude, "PacketAmplitude");

            int canonical = options.LatticeOptions?.CanonicalLoadChannel ?? (options.Dimension - 1);
            if (canonical < 0 || canonical >= options.Dimension)
                throw new ArgumentOutOfRangeException(nameof(options), "Canonical load channel is outside dimension.");
            int packetComponent = canonical == 0 ? 1 : 0;
            if (packetComponent >= options.Dimension)
                throw new ArgumentOutOfRangeException(nameof(options), "Geodesic bending requires at least two components when component 0 is canonical.");

            GraphLatticeTopology topology = GraphLatticeTopology.SquareLattice(options.Rows, options.Columns);
            IWaveLaw wave = options.WaveLaw ?? new NonlinearLocalPotentialWaveLaw(1.0, 2.0);
            IRoutingCostLaw cost = options.RoutingCostLaw ?? new LoadCompressedCostLaw(1.0, 8.0, 2.0, 0.0);
            GraphLatticeOptions latticeOptions = options.LatticeOptions ?? new GraphLatticeOptions { CMin = 0.1, CMax = 10.0 };
            GraphLatticeSystem system = new GraphLatticeSystem(topology, options.Dimension, wave, cost, latticeOptions);

            double clusterX = options.Columns * 0.55;
            double clusterY = options.Rows * 0.5;
            double packetX = options.Columns * 0.15;
            double packetY = clusterY + options.ImpactDistance;
            VecN[] states = new VecN[topology.NodeCount];
            for (int row = 0; row < options.Rows; row++)
            {
                for (int column = 0; column < options.Columns; column++)
                {
                    int node = row * options.Columns + column;
                    VecN state = new VecN(options.Dimension);
                    double cdx = column - clusterX;
                    double cdy = row - clusterY;
                    if (cdx * cdx + cdy * cdy <= options.ClusterRadius * options.ClusterRadius)
                        state[canonical] = options.ClusterLoad;
                    double pdx = column - packetX;
                    double pdy = row - packetY;
                    double gaussian = Math.Exp(-0.5 * (pdx * pdx + pdy * pdy) / (options.PacketWidth * options.PacketWidth));
                    state[packetComponent] += options.PacketAmplitude * gaussian;
                    if (wave is SecondOrderWaveLaw secondOrder && packetComponent % 2 == 0 && packetComponent + 1 < options.Dimension)
                    {
                        // Seed the velocity partner with the right-moving wave-equation velocity -c du/dx.
                        double speed = Math.Sqrt(secondOrder.Rate);
                        state[packetComponent + 1] += speed * (pdx / (options.PacketWidth * options.PacketWidth)) *
                                                      options.PacketAmplitude * gaussian;
                    }
                    ClampSignedLoad(state);
                    states[node] = state;
                    system.SetNodeState(node, state);
                }
            }

            double[] initialPacketAbs = ComponentAbsoluteValues(system, packetComponent);
            double[] initialAbsLoads = AbsoluteLoads(system);
            (double initialX, double initialY, _) = ComponentCentroid(system, options.Rows, options.Columns, packetComponent);
            List<GraphLatticeDiagnostics> diagnostics = system.Simulate(options.Dt, options.Steps, options.DiagnosticsEvery);
            (double finalX, double finalY, _) = ComponentCentroid(system, options.Rows, options.Columns, packetComponent);
            double[] finalPacketAbs = ComponentAbsoluteValues(system, packetComponent);
            double[] finalAbsLoads = AbsoluteLoads(system);
            GraphLatticeRunMetrics metrics = GraphLatticeAnalysis.FromDiagnostics(diagnostics, options.Dt * options.DiagnosticsEvery);
            double displacementX = finalX - initialX;
            double displacementY = finalY - initialY;
            metrics.DeflectionAngleDegrees = Math.Sqrt(displacementX * displacementX + displacementY * displacementY) <= 1e-12
                ? 0.0
                : Math.Atan2(displacementY, displacementX) * 180.0 / Math.PI;
            metrics.StabilityScore = GraphLatticeAnalysis.ComputeStabilityOverlap(initialPacketAbs, finalPacketAbs);
            metrics.EigenmodeFit = GraphLatticeAnalysis.ComputeEigenmodeFit(finalPacketAbs);
            metrics.Outcome = "impact=" + Real(options.ImpactDistance) + "; deflection=" +
                              Real(metrics.DeflectionAngleDegrees) + "deg; stability=" + Real(metrics.StabilityScore);

            string hash = BuildHash("geodesic-bending",
                "rows=" + Int(options.Rows),
                "columns=" + Int(options.Columns),
                "dimension=" + Int(options.Dimension),
                "dt=" + Real(options.Dt),
                "steps=" + Int(options.Steps),
                "diagnosticsEvery=" + Int(options.DiagnosticsEvery),
                "seed=" + options.Seed.ToString(CultureInfo.InvariantCulture),
                "impactDistance=" + Real(options.ImpactDistance),
                "clusterRadius=" + Real(options.ClusterRadius),
                "clusterLoad=" + Real(options.ClusterLoad),
                "packetWidth=" + Real(options.PacketWidth),
                "packetAmplitude=" + Real(options.PacketAmplitude),
                "wave=" + LawDescription(wave),
                "cost=" + CostDescription(cost),
                "lattice=" + LatticeDescription(latticeOptions, options.Dimension));
            return new GraphLatticeExperimentResult("geodesic-bending", hash, options.Seed, system, metrics, diagnostics);
        }

        /// <summary>Runs the two-arm interferometer experiment.</summary>
        /// <param name="options">Options; null uses defaults.</param>
        public static GraphLatticeExperimentResult RunInterferometer(InterferometerOptions? options = null)
        {
            options ??= new InterferometerOptions();
            if (options.ArmLength < 1) throw new ArgumentOutOfRangeException(nameof(options), "ArmLength must be positive.");
            if (options.DetectorSize < 1) throw new ArgumentOutOfRangeException(nameof(options), "DetectorSize must be positive.");
            if (options.Dimension < 2 || options.Dimension > 16)
                throw new ArgumentOutOfRangeException(nameof(options), "Dimension must be between 2 and 16.");
            RequirePositiveFinite(options.Dt, "Dt");
            if (options.Steps < 1) throw new ArgumentOutOfRangeException(nameof(options), "Steps must be positive.");
            if (options.DiagnosticsEvery < 1 || options.DiagnosticsEvery > options.Steps)
                throw new ArgumentOutOfRangeException(nameof(options), "DiagnosticsEvery must be in [1, Steps].");
            RequireNonNegativeFinite(options.Amplitude, "Amplitude");
            RequirePositiveFinite(options.ShortcutWeight, "ShortcutWeight");
            if (!double.IsFinite(options.PhaseShiftRadians))
                throw new ArgumentOutOfRangeException(nameof(options), "PhaseShiftRadians must be finite.");
            string blocked = (options.BlockedArm ?? "none").ToLowerInvariant();
            if (blocked != "none" && blocked != "a" && blocked != "b")
                throw new ArgumentException("BlockedArm must be 'none', 'a', or 'b'.", nameof(options));
            bool blockA = blocked == "a";
            bool blockB = blocked == "b";

            int source = 0;
            int armAStart = 1;
            int armBStart = armAStart + options.ArmLength;
            int detAStart = armBStart + options.ArmLength;
            int detBStart = detAStart + options.DetectorSize;
            int nodeCount = detBStart + options.DetectorSize;
            List<GraphLatticeEdge> edges = new List<GraphLatticeEdge>();
            void AddEdge(int a, int b, double weight = 1.0) => edges.Add(new GraphLatticeEdge(a, b, weight));
            if (!blockA)
            {
                AddEdge(source, armAStart);
                for (int i = 0; i < options.ArmLength - 1; i++) AddEdge(armAStart + i, armAStart + i + 1);
                AddEdge(armAStart + options.ArmLength - 1, detAStart);
            }
            if (!blockB)
            {
                AddEdge(source, armBStart);
                for (int i = 0; i < options.ArmLength - 1; i++) AddEdge(armBStart + i, armBStart + i + 1);
                AddEdge(armBStart + options.ArmLength - 1, detBStart);
            }
            for (int i = 0; i < options.DetectorSize - 1; i++)
            {
                AddEdge(detAStart + i, detAStart + i + 1);
                AddEdge(detBStart + i, detBStart + i + 1);
            }
            if (options.IncludeShortcut && options.ArmLength >= 2)
            {
                int midA = armAStart + options.ArmLength / 2;
                int midB = armBStart + options.ArmLength / 2;
                AddEdge(midA, midB, options.ShortcutWeight);
            }
            GraphLatticeTopology topology = new GraphLatticeTopology(nodeCount, edges);
            IWaveLaw wave = options.WaveLaw ?? new ComplexNlsWaveLaw(1.0, 0.0);
            IRoutingCostLaw cost = options.RoutingCostLaw ?? new StaticCostLaw(1.0);
            GraphLatticeOptions latticeOptions = options.LatticeOptions ?? new GraphLatticeOptions { CMin = 0.1, CMax = 10.0 };
            GraphLatticeSystem system = new GraphLatticeSystem(topology, options.Dimension, wave, cost, latticeOptions);

            VecN[] states = new VecN[nodeCount];
            for (int node = 0; node < nodeCount; node++) states[node] = new VecN(options.Dimension);
            if (!blockA)
            {
                states[armAStart][0] = options.Amplitude;
            }
            if (!blockB)
            {
                states[armBStart][0] = options.Amplitude * Math.Cos(options.PhaseShiftRadians);
                states[armBStart][1] = options.Amplitude * Math.Sin(options.PhaseShiftRadians);
            }
            for (int node = 0; node < nodeCount; node++)
            {
                ClampSignedLoad(states[node]);
                system.SetNodeState(node, states[node]);
            }

            double[] initialAbsLoads = AbsoluteLoads(system);
            List<GraphLatticeDiagnostics> diagnostics = new List<GraphLatticeDiagnostics> { system.Diagnostics() };
            double detectorA = 0.0, detectorB = 0.0;
            for (int step = 1; step <= options.Steps; step++)
            {
                system.Step(options.Dt);
                detectorA += DetectorStepFlux(system, detAStart, options.DetectorSize);
                detectorB += DetectorStepFlux(system, detBStart, options.DetectorSize);
                if (step % options.DiagnosticsEvery == 0 || step == options.Steps)
                    diagnostics.Add(system.Diagnostics());
            }

            GraphLatticeRunMetrics metrics = GraphLatticeAnalysis.FromDiagnostics(diagnostics, options.Dt * options.DiagnosticsEvery);
            double totalDetector = detectorA + detectorB;
            metrics.DetectorA = detectorA;
            metrics.DetectorB = detectorB;
            metrics.CoincidenceRate = totalDetector > 0.0 ? 2.0 * Math.Min(detectorA, detectorB) / totalDetector : 0.0;
            metrics.AntiCoincidenceRate = totalDetector > 0.0 ? Math.Abs(detectorA - detectorB) / totalDetector : 0.0;
            metrics.InterferenceVisibility = metrics.AntiCoincidenceRate;
            double[] finalAbsLoads = AbsoluteLoads(system);
            metrics.StabilityScore = GraphLatticeAnalysis.ComputeStabilityOverlap(initialAbsLoads, finalAbsLoads);
            if (options.ArmLength >= 2)
            {
                double[] armSamples = new double[options.ArmLength];
                for (int i = 0; i < options.ArmLength; i++) armSamples[i] = system.GetNodeState(armAStart + i)[0];
                metrics.EigenmodeFit = GraphLatticeAnalysis.ComputeEigenmodeFit(armSamples);
            }
            metrics.Outcome = "blocked=" + blocked + "; shortcut=" + (options.IncludeShortcut ? "true" : "false") +
                              "; phase=" + Real(options.PhaseShiftRadians) + "; detectorA=" + Real(detectorA) +
                              "; detectorB=" + Real(detectorB) + "; visibility=" + Real(metrics.InterferenceVisibility);

            string hash = BuildHash("interferometer",
                "armLength=" + Int(options.ArmLength),
                "detectorSize=" + Int(options.DetectorSize),
                "dimension=" + Int(options.Dimension),
                "dt=" + Real(options.Dt),
                "steps=" + Int(options.Steps),
                "diagnosticsEvery=" + Int(options.DiagnosticsEvery),
                "seed=" + options.Seed.ToString(CultureInfo.InvariantCulture),
                "amplitude=" + Real(options.Amplitude),
                "includeShortcut=" + (options.IncludeShortcut ? "true" : "false"),
                "shortcutWeight=" + Real(options.ShortcutWeight),
                "blockedArm=" + blocked,
                "phaseShiftRadians=" + Real(options.PhaseShiftRadians),
                "wave=" + LawDescription(wave),
                "cost=" + CostDescription(cost),
                "lattice=" + LatticeDescription(latticeOptions, options.Dimension));
            return new GraphLatticeExperimentResult("interferometer", hash, options.Seed, system, metrics, diagnostics);
        }

        /// <summary>Runs the D = 4 two-packet collision benchmark on a seeded random-geometric cloud.</summary>
        /// <param name="options">Options; null uses defaults.</param>
        public static GraphLatticeExperimentResult RunTwoPacketCollision(TwoPacketCollisionOptions? options = null)
        {
            options ??= new TwoPacketCollisionOptions();
            if (options.NodeCount < 2) throw new ArgumentOutOfRangeException(nameof(options), "NodeCount must be at least 2.");
            RequirePositiveFinite(options.Radius, "Radius");
            RequirePositiveFinite(options.Dt, "Dt");
            if (options.Steps < 1) throw new ArgumentOutOfRangeException(nameof(options), "Steps must be positive.");
            if (options.DiagnosticsEvery < 1 || options.DiagnosticsEvery > options.Steps)
                throw new ArgumentOutOfRangeException(nameof(options), "DiagnosticsEvery must be in [1, Steps].");
            RequirePositiveFinite(options.PacketWidth, "PacketWidth");
            RequireNonNegativeFinite(options.PacketAmplitude, "PacketAmplitude");

            const int dimension = 4;
            GraphLatticeTopology topology = GraphLatticeTopology.RandomGeometric(options.NodeCount, options.Radius,
                options.Seed, 2, ensureConnected: true);
            IWaveLaw wave = options.WaveLaw ?? new NonlinearLocalPotentialWaveLaw(1.0, 3.0);
            IRoutingCostLaw cost = options.RoutingCostLaw ?? new LoadCompressedCostLaw(1.0, 4.0, 2.0, 0.0);
            GraphLatticeOptions latticeOptions = options.LatticeOptions ?? new GraphLatticeOptions { CMin = 0.1, CMax = 10.0 };
            GraphLatticeSystem system = new GraphLatticeSystem(topology, dimension, wave, cost, latticeOptions);
            double polarity = options.OppositePolarity ? -1.0 : 1.0;
            double sigmaSquared = 2.0 * options.PacketWidth * options.PacketWidth;
            for (int node = 0; node < topology.NodeCount; node++)
            {
                VecN position = topology.GetLayoutPosition(node);
                double dxLeft = position[0] - 0.25, dy = position[1] - 0.5;
                double dxRight = position[0] - 0.75;
                double left = Math.Exp(-(dxLeft * dxLeft + dy * dy) / sigmaSquared);
                double right = Math.Exp(-(dxRight * dxRight + dy * dy) / sigmaSquared);
                double combined = left + polarity * right;
                VecN state = new VecN(dimension)
                {
                    [0] = options.PacketAmplitude * combined,
                    [1] = 0.5 * options.PacketAmplitude * combined,
                    [2] = 0.25 * options.PacketAmplitude * combined,
                    [3] = 0.25 * options.PacketAmplitude * combined,
                };
                ClampSignedLoad(state);
                system.SetNodeState(node, state);
            }

            double[] initialAbsLoads = AbsoluteLoads(system);
            double initialGap = HalfCentroidGap(system);
            double minGap = initialGap;
            List<GraphLatticeDiagnostics> diagnostics = new List<GraphLatticeDiagnostics> { system.Diagnostics() };
            for (int step = 1; step <= options.Steps; step++)
            {
                system.Step(options.Dt);
                double gap = HalfCentroidGap(system);
                if (gap < minGap) minGap = gap;
                if (step % options.DiagnosticsEvery == 0 || step == options.Steps)
                    diagnostics.Add(system.Diagnostics());
            }

            GraphLatticeRunMetrics metrics = GraphLatticeAnalysis.FromDiagnostics(diagnostics, options.Dt * options.DiagnosticsEvery);
            double[] finalAbsLoads = AbsoluteLoads(system);
            metrics.StabilityScore = GraphLatticeAnalysis.ComputeStabilityOverlap(initialAbsLoads, finalAbsLoads);
            double finalPeak = diagnostics[diagnostics.Count - 1].PeakSaturation;
            int clusterCount = CountActiveClusters(system, Math.Max(0.1, 0.25 * finalPeak));
            bool collided = initialGap > 1e-9 && minGap <= 0.5 * initialGap;
            bool splashed = metrics.CumulativeOverflowVolume > 0.0;
            metrics.Outcome = "collided=" + (collided ? "true" : "false") +
                              "; splash=" + (splashed ? "true" : "false") +
                              "; clusters=" + Int(clusterCount) +
                              "; initialGap=" + Real(initialGap) +
                              "; minGap=" + Real(minGap) +
                              "; peak=" + Real(metrics.PeakSaturation);

            string hash = BuildHash("two-packet-collision",
                "nodeCount=" + Int(options.NodeCount),
                "radius=" + Real(options.Radius),
                "dimension=4",
                "dt=" + Real(options.Dt),
                "steps=" + Int(options.Steps),
                "diagnosticsEvery=" + Int(options.DiagnosticsEvery),
                "seed=" + options.Seed.ToString(CultureInfo.InvariantCulture),
                "packetWidth=" + Real(options.PacketWidth),
                "packetAmplitude=" + Real(options.PacketAmplitude),
                "oppositePolarity=" + (options.OppositePolarity ? "true" : "false"),
                "wave=" + LawDescription(wave),
                "cost=" + CostDescription(cost),
                "lattice=" + LatticeDescription(latticeOptions, dimension));
            return new GraphLatticeExperimentResult("two-packet-collision", hash, options.Seed, system, metrics, diagnostics);
        }

        // ---------- helpers ----------

        private static void ClampSignedLoad(VecN state, double limit = 0.99)
        {
            double sum = 0.0;
            for (int c = 0; c < state.Dimension; c++) sum += state[c];
            double magnitude = Math.Abs(sum);
            if (!double.IsFinite(magnitude) || magnitude <= limit) return;
            double scale = limit / magnitude;
            for (int c = 0; c < state.Dimension; c++) state[c] *= scale;
        }

        private static double[] AbsoluteLoads(GraphLatticeSystem system)
        {
            double[] values = new double[system.Topology.NodeCount];
            for (int node = 0; node < values.Length; node++) values[node] = Math.Abs(system.GetSignedLoad(node));
            return values;
        }

        private static double[] ComponentAbsoluteValues(GraphLatticeSystem system, int component)
        {
            double[] values = new double[system.Topology.NodeCount];
            for (int node = 0; node < values.Length; node++) values[node] = Math.Abs(system.GetNodeState(node)[component]);
            return values;
        }

        private static (double X, double Y, double Weight) ComponentCentroid(GraphLatticeSystem system, int rows, int columns, int component)
        {
            double sumX = 0.0, sumY = 0.0, weight = 0.0;
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    int node = row * columns + column;
                    double value = Math.Abs(system.GetNodeState(node)[component]);
                    if (value == 0.0) continue;
                    sumX += value * column;
                    sumY += value * row;
                    weight += value;
                }
            }
            if (weight <= 0.0) return (0.5 * (columns - 1), 0.5 * (rows - 1), 0.0);
            return (sumX / weight, sumY / weight, weight);
        }

        private static double DetectorStepFlux(GraphLatticeSystem system, int detectorStart, int detectorCount)
        {
            int[] edgeA = system.Topology.EdgeAArray;
            int[] edgeB = system.Topology.EdgeBArray;
            double total = 0.0;
            for (int edge = 0; edge < system.Topology.EdgeCount; edge++)
            {
                int a = edgeA[edge], b = edgeB[edge];
                bool aInside = a >= detectorStart && a < detectorStart + detectorCount;
                bool bInside = b >= detectorStart && b < detectorStart + detectorCount;
                if (aInside == bInside) continue;
                double magnitude = 0.0;
                for (int c = 0; c < system.Dimension; c++) magnitude += Math.Abs(system.GetLastEdgeFlux(edge, c));
                total += magnitude;
            }
            return total;
        }

        private static double HalfCentroidGap(GraphLatticeSystem system)
        {
            double leftWeight = 0.0, rightWeight = 0.0;
            double leftX = 0.0, leftY = 0.0, rightX = 0.0, rightY = 0.0;
            for (int node = 0; node < system.Topology.NodeCount; node++)
            {
                double weight = Math.Abs(system.GetSignedLoad(node));
                if (weight == 0.0) continue;
                VecN position = system.Topology.GetLayoutPosition(node);
                if (position[0] < 0.5)
                {
                    leftWeight += weight;
                    leftX += weight * position[0];
                    leftY += weight * position[1];
                }
                else
                {
                    rightWeight += weight;
                    rightX += weight * position[0];
                    rightY += weight * position[1];
                }
            }
            if (leftWeight <= 1e-15 || rightWeight <= 1e-15) return 0.0;
            double dx = rightX / rightWeight - leftX / leftWeight;
            double dy = rightY / rightWeight - leftY / leftWeight;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static int CountActiveClusters(GraphLatticeSystem system, double threshold)
        {
            int nodeCount = system.Topology.NodeCount;
            bool[] active = new bool[nodeCount];
            for (int node = 0; node < nodeCount; node++)
                active[node] = Math.Abs(system.GetSignedLoad(node)) >= threshold;
            bool[] visited = new bool[nodeCount];
            Queue<int> queue = new Queue<int>();
            int clusters = 0;
            for (int start = 0; start < nodeCount; start++)
            {
                if (!active[start] || visited[start]) continue;
                clusters++;
                visited[start] = true;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    int node = queue.Dequeue();
                    foreach (int neighbor in system.Topology.GetNeighbors(node))
                    {
                        if (!active[neighbor] || visited[neighbor]) continue;
                        visited[neighbor] = true;
                        queue.Enqueue(neighbor);
                    }
                }
            }
            return clusters;
        }

        private static void RequirePositiveFinite(double value, string name)
        {
            if (!double.IsFinite(value) || value <= 0.0)
                throw new ArgumentOutOfRangeException(name, "Value must be finite and positive.");
        }

        private static void RequireNonNegativeFinite(double value, string name)
        {
            if (!double.IsFinite(value) || value < 0.0)
                throw new ArgumentOutOfRangeException(name, "Value must be finite and non-negative.");
        }

        private static string Real(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string LawDescription(IWaveLaw law) =>
            law.Name + "|" + LawParameterResolver.CanonicalForm(law.Parameters);

        private static string CostDescription(IRoutingCostLaw law) =>
            law.Name + "|" + LawParameterResolver.CanonicalForm(law.Parameters);

        private static string LatticeDescription(GraphLatticeOptions options, int dimension) =>
            "canonical=" + (options.CanonicalLoadChannel ?? (dimension - 1)).ToString(CultureInfo.InvariantCulture) +
            ";cMin=" + Real(options.CMin) + ";cMax=" + Real(options.CMax) +
            ";hops=" + options.MaxCascadeHops.ToString(CultureInfo.InvariantCulture) +
            ";timing=" + options.CostTiming + ";splash=" + (options.SplashPropagation ? "true" : "false") +
            ";active=" + Real(options.ActiveThreshold);

        private static string BuildHash(string preset, params string[] lines)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append("preset=").Append(preset).Append('\n');
            foreach (string line in lines) builder.Append(line).Append('\n');
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }
    }
}
