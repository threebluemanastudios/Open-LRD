using System;
using System.Globalization;
using System.Text;

namespace OPEN_LRD.PhysicsSim
{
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
            return builder.ToString();
        }
    }
}
