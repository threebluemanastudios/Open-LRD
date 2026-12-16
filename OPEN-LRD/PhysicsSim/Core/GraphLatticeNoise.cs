using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>When node-state noise is injected.</summary>
    public enum GraphLatticeNodeNoiseMode
    {
        /// <summary>No node-state noise.</summary>
        None = 0,

        /// <summary>Inject noise once before the first tick.</summary>
        Initial = 1,

        /// <summary>Inject noise at the configured per-step interval.</summary>
        PerStep = 2,

        /// <summary>Inject initial noise and per-step noise.</summary>
        InitialAndPerStep = 3,
    }

    /// <summary>Probability distribution used for noise samples.</summary>
    public enum GraphLatticeNoiseDistribution
    {
        /// <summary>Zero-mean uniform perturbation where amplitude is the half-width.</summary>
        Uniform = 0,

        /// <summary>Zero-mean Gaussian perturbation where amplitude is one standard deviation.</summary>
        Gaussian = 1,
    }

    /// <summary>Spatial correlation kernel applied to white noise fields.</summary>
    public enum GraphLatticeSpatialCorrelationKind
    {
        /// <summary>Deterministic graph-diffusion smoothing over the lattice topology.</summary>
        GraphDiffusion = 0,
    }

    /// <summary>Node-state noise settings.</summary>
    public sealed class GraphLatticeNodeStateNoiseOptions
    {
        /// <summary>Noise injection mode. Defaults to <see cref="GraphLatticeNodeNoiseMode.None"/>.</summary>
        public GraphLatticeNodeNoiseMode Mode { get; init; }

        /// <summary>Noise amplitude: half-width for uniform or standard deviation for Gaussian. Defaults to 0.</summary>
        public double Amplitude { get; init; }

        /// <summary>Inject per-step noise every this many ticks. Defaults to 1.</summary>
        public int Every { get; init; } = 1;

        /// <summary>Optional component mask; null or empty applies to all components.</summary>
        public IReadOnlyList<int>? Components { get; init; }

        /// <summary>Noise distribution. Defaults to uniform.</summary>
        public GraphLatticeNoiseDistribution Distribution { get; init; } = GraphLatticeNoiseDistribution.Uniform;

        /// <summary>True to clamp signed load back into [-1, 1] after injection. Defaults to true.</summary>
        public bool ClampLoad { get; init; } = true;
    }

    /// <summary>Immediate edge/route-cost noise settings.</summary>
    public sealed class GraphLatticeEdgeCostNoiseOptions
    {
        /// <summary>True to enable edge/route-cost noise. Defaults to false.</summary>
        public bool Enabled { get; init; }

        /// <summary>Noise amplitude (fractional for multiplicative, absolute for additive). Defaults to 0.</summary>
        public double Amplitude { get; init; }

        /// <summary>Apply edge-cost noise every this many ticks. Defaults to 1.</summary>
        public int Every { get; init; } = 1;

        /// <summary>True for multiplicative perturbation; false for additive perturbation. Defaults to true.</summary>
        public bool Multiplicative { get; init; } = true;

        /// <summary>Noise distribution for edge-cost perturbations. Defaults to uniform.</summary>
        public GraphLatticeNoiseDistribution Distribution { get; init; } = GraphLatticeNoiseDistribution.Uniform;
    }

    /// <summary>Spatial correlation settings for generated noise fields.</summary>
    public sealed class GraphLatticeSpatialCorrelationOptions
    {
        /// <summary>True to enable spatially correlated noise. Defaults to false.</summary>
        public bool Enabled { get; init; }

        /// <summary>Correlation kernel. Defaults to <see cref="GraphLatticeSpatialCorrelationKind.GraphDiffusion"/>.</summary>
        public GraphLatticeSpatialCorrelationKind Kind { get; init; } = GraphLatticeSpatialCorrelationKind.GraphDiffusion;

        /// <summary>Correlation length in graph-diffusion smoothing steps. Defaults to 1.</summary>
        public double CorrelationLength { get; init; } = 1.0;
    }

    /// <summary>Complete deterministic noise configuration for a graph-lattice run.</summary>
    public sealed class GraphLatticeNoiseOptions
    {
        /// <summary>Noise seed stream root. SimConfig sets this from the run seed.</summary>
        public ulong Seed { get; init; }

        /// <summary>Number of initial ticks during which scheduled noise injection is muted. Defaults to 0.</summary>
        public int WarmupSteps { get; init; }

        /// <summary>Number of ticks over which noise amplitude ramps from zero to full. Defaults to 0.</summary>
        public int RampSteps { get; init; }

        /// <summary>Node-state noise settings.</summary>
        public GraphLatticeNodeStateNoiseOptions NodeState { get; init; } = new GraphLatticeNodeStateNoiseOptions();

        /// <summary>Edge/route-cost noise settings.</summary>
        public GraphLatticeEdgeCostNoiseOptions EdgeCost { get; init; } = new GraphLatticeEdgeCostNoiseOptions();

        /// <summary>Spatial correlation settings.</summary>
        public GraphLatticeSpatialCorrelationOptions SpatialCorrelation { get; init; } = new GraphLatticeSpatialCorrelationOptions();

        internal void Validate(int dimension)
        {
            if (WarmupSteps < 0) throw new ArgumentOutOfRangeException(nameof(WarmupSteps));
            if (RampSteps < 0) throw new ArgumentOutOfRangeException(nameof(RampSteps));
            if (!Enum.IsDefined(typeof(GraphLatticeNodeNoiseMode), NodeState.Mode))
                throw new ArgumentOutOfRangeException(nameof(NodeState), "Undefined node noise mode.");
            if (!double.IsFinite(NodeState.Amplitude) || NodeState.Amplitude < 0.0)
                throw new ArgumentOutOfRangeException(nameof(NodeState), "Node noise amplitude must be finite and non-negative.");
            if (NodeState.Every < 1)
                throw new ArgumentOutOfRangeException(nameof(NodeState), "Node noise interval must be at least 1.");
            if (!Enum.IsDefined(typeof(GraphLatticeNoiseDistribution), NodeState.Distribution))
                throw new ArgumentOutOfRangeException(nameof(NodeState), "Undefined node noise distribution.");
            if (NodeState.Components is not null)
            {
                foreach (int component in NodeState.Components)
                    if (component < 0 || component >= dimension)
                        throw new ArgumentOutOfRangeException(nameof(NodeState), "Node noise component is outside dimension.");
            }
            if (!double.IsFinite(EdgeCost.Amplitude) || EdgeCost.Amplitude < 0.0)
                throw new ArgumentOutOfRangeException(nameof(EdgeCost), "Edge noise amplitude must be finite and non-negative.");
            if (EdgeCost.Every < 1)
                throw new ArgumentOutOfRangeException(nameof(EdgeCost), "Edge noise interval must be at least 1.");
            if (!Enum.IsDefined(typeof(GraphLatticeNoiseDistribution), EdgeCost.Distribution))
                throw new ArgumentOutOfRangeException(nameof(EdgeCost), "Undefined edge noise distribution.");
            if (!Enum.IsDefined(typeof(GraphLatticeSpatialCorrelationKind), SpatialCorrelation.Kind))
                throw new ArgumentOutOfRangeException(nameof(SpatialCorrelation), "Undefined spatial correlation kind.");
            if (!double.IsFinite(SpatialCorrelation.CorrelationLength) || SpatialCorrelation.CorrelationLength <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(SpatialCorrelation), "Correlation length must be finite and positive.");
        }

        internal string CanonicalDescription()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder builder = new StringBuilder();
            builder.Append("seed=").Append(Seed.ToString(inv));
            builder.Append(";warmup=").Append(WarmupSteps.ToString(inv));
            builder.Append(";ramp=").Append(RampSteps.ToString(inv));
            builder.Append(";nodeMode=").Append(NodeState.Mode);
            builder.Append(";nodeAmp=").Append(NodeState.Amplitude.ToString("R", inv));
            builder.Append(";nodeEvery=").Append(NodeState.Every.ToString(inv));
            builder.Append(";nodeComponents=");
            if (NodeState.Components is null || NodeState.Components.Count == 0) builder.Append("all");
            else builder.Append(string.Join(",", NodeState.Components.OrderBy(value => value).Select(value => value.ToString(inv))));
            builder.Append(";nodeDist=").Append(NodeState.Distribution);
            builder.Append(";clamp=").Append(NodeState.ClampLoad ? "true" : "false");
            builder.Append(";edgeEnabled=").Append(EdgeCost.Enabled ? "true" : "false");
            builder.Append(";edgeAmp=").Append(EdgeCost.Amplitude.ToString("R", inv));
            builder.Append(";edgeEvery=").Append(EdgeCost.Every.ToString(inv));
            builder.Append(";edgeMult=").Append(EdgeCost.Multiplicative ? "true" : "false");
            builder.Append(";edgeDist=").Append(EdgeCost.Distribution);
            builder.Append(";spatialEnabled=").Append(SpatialCorrelation.Enabled ? "true" : "false");
            builder.Append(";spatialKind=").Append(SpatialCorrelation.Kind);
            builder.Append(";spatialLength=").Append(SpatialCorrelation.CorrelationLength.ToString("R", inv));
            return builder.ToString();
        }
    }
}
