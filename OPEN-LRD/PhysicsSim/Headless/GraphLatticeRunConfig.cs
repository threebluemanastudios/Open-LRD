using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OPEN_LRD.PhysicsSim.Headless
{
    /// <summary>
    /// Validated graph-lattice run settings: resolved law names/parameters, topology, lattice options, optional
    /// explicit initial state, and the reproducibility config hash.
    /// </summary>
    public sealed class GraphLatticeRunConfig
    {
        internal GraphLatticeRunConfig(string topologyKind, GraphLatticeTopology topology, int dimension,
            string waveLawName, IReadOnlyDictionary<string, double> waveParameters,
            string routingCostLawName, IReadOnlyDictionary<string, double> routingCostParameters,
            GraphLatticeOptions options, GraphLatticeEmergenceOptions emergence, double initialAmplitude,
            IReadOnlyList<double[]>? initialState, int snapshotEvery, string configHash)
        {
            TopologyKind = topologyKind;
            Topology = topology;
            Dimension = dimension;
            WaveLawName = waveLawName;
            WaveParameters = waveParameters;
            RoutingCostLawName = routingCostLawName;
            RoutingCostParameters = routingCostParameters;
            Options = options;
            Emergence = emergence;
            InitialAmplitude = initialAmplitude;
            InitialState = initialState;
            SnapshotEvery = snapshotEvery;
            ConfigHash = configHash;
        }

        /// <summary>Topology kind name from the configuration.</summary>
        public string TopologyKind { get; }

        /// <summary>Validated fixed topology.</summary>
        public GraphLatticeTopology Topology { get; }

        /// <summary>Components per node.</summary>
        public int Dimension { get; }

        /// <summary>Resolved wave-law name.</summary>
        public string WaveLawName { get; }

        /// <summary>Resolved wave-law parameter values, including defaults.</summary>
        public IReadOnlyDictionary<string, double> WaveParameters { get; }

        /// <summary>Resolved routing-cost law name.</summary>
        public string RoutingCostLawName { get; }

        /// <summary>Resolved routing-cost law parameter values, including defaults.</summary>
        public IReadOnlyDictionary<string, double> RoutingCostParameters { get; }

        /// <summary>Lattice options with the canonical load channel resolved.</summary>
        public GraphLatticeOptions Options { get; }

        /// <summary>Resolved emergence analysis and conservative classification options.</summary>
        public GraphLatticeEmergenceOptions Emergence { get; }

        /// <summary>Per-component half-width for seeded initial states.</summary>
        public double InitialAmplitude { get; }

        /// <summary>Explicit per-node initial states, or null to generate them from the run seed.</summary>
        public IReadOnlyList<double[]>? InitialState { get; }

        /// <summary>Snapshot interval in ticks, or zero when snapshot output is disabled.</summary>
        public int SnapshotEvery { get; }

        /// <summary>SHA-256 hash of the resolved law/config/topology/seed values, lowercase hex.</summary>
        public string ConfigHash { get; }

        internal static string ComputeConfigHash(string topologyKind, GraphLatticeTopology topology, int dimension, double dt,
            long steps, ulong seed, int diagnosticsEvery, int snapshotEvery, string waveLawName,
            IReadOnlyDictionary<string, double> waveParameters, string routingCostLawName,
            IReadOnlyDictionary<string, double> routingCostParameters, GraphLatticeOptions options,
            GraphLatticeEmergenceOptions emergence, double initialAmplitude, IReadOnlyList<double[]>? initialState)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            sb.Append("module=graphlattice\n");
            sb.Append("dimensions=").Append(dimension.ToString(inv)).Append('\n');
            sb.Append("dt=").Append(dt.ToString("R", inv)).Append('\n');
            sb.Append("steps=").Append(steps.ToString(inv)).Append('\n');
            sb.Append("seed=").Append(seed.ToString(inv)).Append('\n');
            sb.Append("diagnosticsEvery=").Append(diagnosticsEvery.ToString(inv)).Append('\n');
            sb.Append("snapshotEvery=").Append(snapshotEvery.ToString(inv)).Append('\n');
            sb.Append("topology=").Append(topologyKind).Append("|nodes=").Append(topology.NodeCount.ToString(inv))
                .Append("|edges=").Append(topology.EdgeCount.ToString(inv)).Append('\n');
            for (int e = 0; e < topology.EdgeCount; e++)
            {
                sb.Append("edge=").Append(topology.EdgeA[e].ToString(inv)).Append(',')
                    .Append(topology.EdgeB[e].ToString(inv)).Append(',')
                    .Append(topology.BaseWeights[e].ToString("R", inv)).Append('\n');
            }
            sb.Append("waveLaw=").Append(waveLawName).Append('\n');
            sb.Append("waveParameters=").Append(LawParameterResolver.CanonicalForm(waveParameters)).Append('\n');
            sb.Append("routingCostLaw=").Append(routingCostLawName).Append('\n');
            sb.Append("routingCostParameters=").Append(LawParameterResolver.CanonicalForm(routingCostParameters)).Append('\n');
            sb.Append("canonicalLoadChannel=").Append((options.CanonicalLoadChannel ?? (dimension - 1)).ToString(inv)).Append('\n');
            sb.Append("cMin=").Append(options.CMin.ToString("R", inv)).Append('\n');
            sb.Append("cMax=").Append(options.CMax.ToString("R", inv)).Append('\n');
            sb.Append("maxCascadeHops=").Append(options.MaxCascadeHops.ToString(inv)).Append('\n');
            sb.Append("costTiming=").Append(options.CostTiming.ToString()).Append('\n');
            sb.Append("splashPropagation=").Append(options.SplashPropagation ? "true" : "false").Append('\n');
            sb.Append("activeThreshold=").Append(options.ActiveThreshold.ToString("R", inv)).Append('\n');
            sb.Append("noise=").Append(options.Noise?.CanonicalDescription() ?? "none").Append('\n');
            sb.Append("emergence=").Append(emergence.CanonicalDescription()).Append('\n');
            sb.Append("componentBound=").Append(options.ComponentBound?.ToString("R", inv) ?? "none").Append('\n');
            sb.Append("parallelWaveThreshold=").Append(options.ParallelWaveThreshold.ToString(inv)).Append('\n');
            sb.Append("rewiring=").Append(options.Rewiring?.CanonicalDescription() ?? "none").Append('\n');
            if (initialState is not null)
            {
                sb.Append("initialState=explicit\n");
                for (int node = 0; node < initialState.Count; node++)
                {
                    double[] values = initialState[node];
                    sb.Append("node=").Append(node.ToString(inv));
                    for (int c = 0; c < values.Length; c++)
                        sb.Append(',').Append(values[c].ToString("R", inv));
                    sb.Append('\n');
                }
            }
            else
            {
                sb.Append("initialState=seeded\n");
                sb.Append("initialAmplitude=").Append(initialAmplitude.ToString("R", inv)).Append('\n');
            }
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }
    }
}
