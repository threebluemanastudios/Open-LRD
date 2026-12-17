using System;
using System.Globalization;
using System.Text;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>How dynamic shortcut edges choose their endpoints.</summary>
    public enum GraphLatticeShortcutMode
    {
        /// <summary>Uniform seeded random endpoint selection (the original behavior).</summary>
        Uniform = 0,

        /// <summary>Clustering tendency (gravity-like): bind high-energy/force nodes together.</summary>
        Clustering = 1,

        /// <summary>Spreading tendency (radiation-pressure-like): link high-energy nodes to low-energy distant nodes.</summary>
        Spreading = 2,
    }

    /// <summary>
    /// Signed shortcut-selection affinity declared by an acting force law. Strength is a non-negative weight;
    /// the mode selects whether shortcuts cluster high-energy regions or spread them toward equilibrium.
    /// </summary>
    /// <param name="Mode">Endpoint-selection tendency.</param>
    /// <param name="Strength">Non-negative relative strength of the tendency.</param>
    public readonly record struct ShortcutAffinity(GraphLatticeShortcutMode Mode, double Strength)
    {
        /// <summary>Neutral affinity: the law imposes no shortcut tendency.</summary>
        public static ShortcutAffinity Uniform { get; } = new ShortcutAffinity(GraphLatticeShortcutMode.Uniform, 0.0);

        /// <summary>Creates a gravity-like clustering affinity.</summary>
        /// <param name="strength">Positive relative strength. Defaults to 1.</param>
        public static ShortcutAffinity Clustering(double strength = 1.0) =>
            new ShortcutAffinity(GraphLatticeShortcutMode.Clustering, ValidateStrength(strength));

        /// <summary>Creates a radiation-pressure-like spreading affinity.</summary>
        /// <param name="strength">Positive relative strength. Defaults to 1.</param>
        public static ShortcutAffinity Spreading(double strength = 1.0) =>
            new ShortcutAffinity(GraphLatticeShortcutMode.Spreading, ValidateStrength(strength));

        private static double ValidateStrength(double strength)
        {
            if (!double.IsFinite(strength) || strength <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(strength), "Affinity strength must be finite and positive.");
            return strength;
        }
    }

    /// <summary>
    /// Optional dynamic shortcut-edge injection for a graph-lattice run. When enabled, the system appends a
    /// bounded number of deterministic "shortcut" edges between otherwise unlinked node pairs every
    /// <see cref="Every"/> ticks, modeling the debate's low-cost non-local links (ER=EPR analog) on top of the
    /// fixed base topology. Edge indices at or above the base edge count are shortcut edges; topology base
    /// weights of pre-existing edges never change.
    /// </summary>
    public sealed class GraphLatticeRewiringOptions
    {
        /// <summary>Seed for the dedicated shortcut-selection random stream. SimConfig sets this from the run seed.</summary>
        public ulong Seed { get; init; }

        /// <summary>Rewiring pass interval in ticks. Defaults to 10.</summary>
        public int Every { get; init; } = 10;

        /// <summary>Maximum shortcut edges added per pass. Defaults to 1.</summary>
        public int AddPerPass { get; init; } = 1;

        /// <summary>Total cap on shortcut edges for the whole run. Defaults to 64.</summary>
        public int MaxAddedEdges { get; init; } = 64;

        /// <summary>Positive base weight assigned to each shortcut edge. Defaults to 1.</summary>
        public double ShortcutWeight { get; init; } = 1.0;

        /// <summary>
        /// Optional explicit shortcut-selection mode. When null (default), the active wave and routing-cost laws'
        /// <see cref="ShortcutAffinity"/> declarations decide; neutral laws keep uniform random selection.
        /// </summary>
        public GraphLatticeShortcutMode? Mode { get; init; }

        /// <summary>Weight of the local net force magnitude in the node selection feature. Defaults to 1.</summary>
        public double ForceWeight { get; init; } = 1.0;

        /// <summary>Weight of the local energy density in the node selection feature. Defaults to 1.</summary>
        public double EnergyWeight { get; init; } = 1.0;

        /// <summary>Prune shortcuts whose age-averaged absolute flux falls below this value. Zero disables flux pruning.</summary>
        public double PruneThreshold { get; init; }

        /// <summary>Prune shortcuts once they reach this age in ticks. Zero disables age pruning.</summary>
        public int MaxAgeTicks { get; init; }

        internal void Validate(int baseEdgeCount)
        {
            if (Every < 1)
                throw new ArgumentOutOfRangeException(nameof(Every), "Rewiring interval must be at least 1 tick.");
            if (AddPerPass < 1)
                throw new ArgumentOutOfRangeException(nameof(AddPerPass), "AddPerPass must be at least 1.");
            if (MaxAddedEdges < 0 || MaxAddedEdges > 100_000)
                throw new ArgumentOutOfRangeException(nameof(MaxAddedEdges), "MaxAddedEdges must be between 0 and 100000.");
            if (!double.IsFinite(ShortcutWeight) || ShortcutWeight <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(ShortcutWeight), "Shortcut weight must be finite and positive.");
            if (Mode is GraphLatticeShortcutMode mode && !Enum.IsDefined(typeof(GraphLatticeShortcutMode), mode))
                throw new ArgumentOutOfRangeException(nameof(Mode), "Undefined shortcut mode.");
            if (!double.IsFinite(ForceWeight) || ForceWeight < 0.0)
                throw new ArgumentOutOfRangeException(nameof(ForceWeight), "Force weight must be finite and non-negative.");
            if (!double.IsFinite(EnergyWeight) || EnergyWeight < 0.0)
                throw new ArgumentOutOfRangeException(nameof(EnergyWeight), "Energy weight must be finite and non-negative.");
            if (!double.IsFinite(PruneThreshold) || PruneThreshold < 0.0)
                throw new ArgumentOutOfRangeException(nameof(PruneThreshold), "Prune threshold must be finite and non-negative.");
            if (MaxAgeTicks < 0 || MaxAgeTicks > 1_000_000_000)
                throw new ArgumentOutOfRangeException(nameof(MaxAgeTicks), "Max age ticks must be between 0 and 1000000000.");
            if ((long)baseEdgeCount + MaxAddedEdges > 2_000_000)
                throw new ArgumentOutOfRangeException(nameof(MaxAddedEdges), "Base plus shortcut edges exceed the 2,000,000 edge limit.");
        }

        internal string CanonicalDescription()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder builder = new StringBuilder();
            builder.Append("seed=").Append(Seed.ToString(inv));
            builder.Append(";every=").Append(Every.ToString(inv));
            builder.Append(";addPerPass=").Append(AddPerPass.ToString(inv));
            builder.Append(";maxAddedEdges=").Append(MaxAddedEdges.ToString(inv));
            builder.Append(";shortcutWeight=").Append(ShortcutWeight.ToString("R", inv));
            builder.Append(";mode=").Append(Mode?.ToString() ?? "auto");
            builder.Append(";forceWeight=").Append(ForceWeight.ToString("R", inv));
            builder.Append(";energyWeight=").Append(EnergyWeight.ToString("R", inv));
            builder.Append(";pruneThreshold=").Append(PruneThreshold.ToString("R", inv));
            builder.Append(";maxAgeTicks=").Append(MaxAgeTicks.ToString(inv));
            return builder.ToString();
        }
    }
}
