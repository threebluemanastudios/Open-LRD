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
