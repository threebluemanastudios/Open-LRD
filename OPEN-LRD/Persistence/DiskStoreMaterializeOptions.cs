using System;
using System.Collections.Generic;
using System.Threading;

namespace OPEN_LRD.Persistence
{
    /// <summary>Controls materializing a read-only disk-paged store into writable registries.</summary>
    internal sealed class DiskStoreMaterializeOptions
    {
        internal static DiskStoreMaterializeOptions Default { get; } = new DiskStoreMaterializeOptions();

        /// <summary>Gets or initializes the cancellation token checked during the load.</summary>
        internal CancellationToken CancellationToken { get; init; }

        /// <summary>Gets or initializes an optional absolute process working-set limit in bytes.</summary>
        internal long? MemoryLimitBytes { get; init; }

        /// <summary>Gets or initializes an optional progress sink. It is reported while the graph lock is held and must not re-enter the core.</summary>
        internal IProgress<DiskStoreMaterializeProgress>? Progress { get; init; }

        /// <summary>Gets or initializes whether persisted presentations are recalculated even when they validate.</summary>
        internal bool ForcePresentationRecalculation { get; init; }
    }

    /// <summary>Progress reported while materializing a disk-paged store.</summary>
    /// <param name="Phase">Current phase label.</param>
    /// <param name="CompletedRecords">Number of records processed in the current phase.</param>
    /// <param name="TotalRecords">Total records in the current phase, or zero when unknown.</param>
    /// <param name="WorkingSetBytes">Process working set when the sample was taken.</param>
    internal readonly record struct DiskStoreMaterializeProgress(
        string Phase,
        int CompletedRecords,
        int TotalRecords,
        long WorkingSetBytes);

    /// <summary>Monotonic 0-100% progress reported while a disk-store operation runs.</summary>
    /// <param name="Percent">Completed percentage, clamped to the range 0-100.</param>
    /// <param name="Stage">Current stage or partition label.</param>
    internal readonly record struct DiskStoreProgress(int Percent, string Stage);

    /// <summary>
    /// Wraps a progress sink so reports clamp to 0-100, never move backwards, and skip duplicate milestones.
    /// </summary>
    internal sealed class StoreProgressReporter : IProgress<DiskStoreProgress>
    {
        private readonly IProgress<DiskStoreProgress> inner;
        private readonly object gate = new object();
        private int lastPercent = -1;
        private string? lastStage;

        private StoreProgressReporter(IProgress<DiskStoreProgress> inner) => this.inner = inner;

        /// <summary>Wraps a caller sink, or returns null when no sink was supplied.</summary>
        internal static IProgress<DiskStoreProgress>? Wrap(IProgress<DiskStoreProgress>? progress) =>
            progress is null || progress is StoreProgressReporter ? progress : new StoreProgressReporter(progress);

        /// <summary>Creates a monotonic wrapper that maps local 0-100% reports into an absolute percentage range.</summary>
        internal static IProgress<DiskStoreProgress>? Map(IProgress<DiskStoreProgress>? progress, int startPercent, int endPercent)
        {
            if (progress is null) return null;
            return new MappedProgress(Wrap(progress)!, startPercent, endPercent);
        }

        /// <inheritdoc/>
        public void Report(DiskStoreProgress value)
        {
            int percent = Math.Clamp(value.Percent, 0, 100);
            string stage = value.Stage ?? string.Empty;
            lock (gate)
            {
                if (percent < lastPercent) return;
                if (percent == lastPercent && string.Equals(stage, lastStage, StringComparison.Ordinal)) return;
                lastPercent = percent;
                lastStage = stage;
            }
            inner.Report(new DiskStoreProgress(percent, stage));
        }

        /// <summary>Reports a percentage and stage.</summary>
        internal void Report(int percent, string stage) => Report(new DiskStoreProgress(percent, stage));
    }

    /// <summary>Maps local 0-100% progress into an absolute range before forwarding it.</summary>
    internal sealed class MappedProgress : IProgress<DiskStoreProgress>
    {
        private readonly IProgress<DiskStoreProgress> target;
        private readonly int startPercent;
        private readonly int endPercent;

        internal MappedProgress(IProgress<DiskStoreProgress> target, int startPercent, int endPercent)
        {
            this.target = target ?? throw new ArgumentNullException(nameof(target));
            this.startPercent = Math.Clamp(startPercent, 0, 100);
            this.endPercent = Math.Clamp(endPercent, this.startPercent, 100);
        }

        /// <inheritdoc/>
        public void Report(DiskStoreProgress value)
        {
            int local = Math.Clamp(value.Percent, 0, 100);
            int percent = startPercent + (endPercent - startPercent) * local / 100;
            target.Report(new DiskStoreProgress(percent, value.Stage));
        }
    }

    /// <summary>Estimated memory cost of materializing the attached store.</summary>
    /// <param name="FormatVersion">Store format version.</param>
    /// <param name="TotalRecords">Total records across all partitions.</param>
    /// <param name="TotalDataBytes">Total serialized data bytes across all partitions.</param>
    /// <param name="EstimatedPeakBytes">Estimated additional process memory needed at the peak.</param>
    /// <param name="HasPersistedPresentations">Whether a complete, validated presentation partition is available.</param>
    internal sealed record DiskStoreMaterializeEstimate(
        int FormatVersion,
        long TotalRecords,
        long TotalDataBytes,
        long EstimatedPeakBytes,
        bool HasPersistedPresentations);
}
