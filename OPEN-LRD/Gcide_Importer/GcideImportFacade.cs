using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Gcide_Importer
{
    /// <summary>Options for an actual-corpus, bounded GCIDE memory-gate sample.</summary>
    public sealed class GcideImportOptions
    {
        /// <summary>Gets or initializes the directory containing CIDE.A through CIDE.Z.</summary>
        public string CorpusDirectory { get; init; } = string.Empty;

        /// <summary>Gets or initializes the A12 weights file whose header-only vocabulary is imported.</summary>
        public string A12FilePath { get; init; } = string.Empty;

        /// <summary>Gets or initializes the scratch directory for the sample store and manifests.</summary>
        public string WorkingDirectory { get; init; } = string.Empty;

        /// <summary>Gets or initializes the number of headwords selected by fixed-seed reservoir sampling.</summary>
        public int SampleHeadwordCount { get; init; } = 10_000;

        /// <summary>Gets or initializes the deterministic reservoir-sampling seed.</summary>
        public int SampleSeed { get; init; } = 42;

        /// <summary>Gets or initializes the number of parsed headwords per store checkpoint.</summary>
        public int BatchSize { get; init; } = 1_000;

        /// <summary>Gets or initializes whether a matching sidecar/store checkpoint should be resumed.</summary>
        public bool Resume { get; init; }

        /// <summary>Gets or initializes an optional expected A12 SHA-256 for strict artifact verification.</summary>
        public string? ExpectedA12Sha256 { get; init; }

        /// <summary>Gets or initializes the approved Step 6.2 peak-memory limit, defaulting to 12 GiB.</summary>
        public long MemoryLimitBytes { get; init; } = 12L * 1024 * 1024 * 1024;
    }

    /// <summary>Measurements and provenance from a bounded actual-corpus GCIDE import sample.</summary>
    public sealed class GcideImportRunResult
    {
        /// <summary>Gets the aggregate source hash of the ordered CIDE letter files.</summary>
        public string CorpusSha256 { get; internal set; } = string.Empty;

        /// <summary>Gets the A12 file hash used for its vocabulary and BPE data.</summary>
        public string A12Sha256 { get; internal set; } = string.Empty;

        /// <summary>Gets the total number of headwords enumerated from the corpus.</summary>
        public long CorpusHeadwordCount { get; internal set; }

        /// <summary>Gets the number of headwords selected for this sample.</summary>
        public int SampleHeadwordCount { get; internal set; }

        /// <summary>Gets the deterministic reservoir-sampling seed.</summary>
        public int SampleSeed { get; internal set; }

        /// <summary>Gets the hash of the ordered sampled headword/POS/definition list.</summary>
        public string SampleHeadwordListSha256 { get; internal set; } = string.Empty;

        /// <summary>Gets the number of unrecognized GCIDE legacy entities in the sampled entries.</summary>
        public int LegacyEntityFallbackCount { get; internal set; }

        /// <summary>Gets the sorted names of unrecognized GCIDE legacy entities found in the sample.</summary>
        public IReadOnlyList<string> LegacyEntityFallbackNames { get; internal set; } = Array.Empty<string>();

        /// <summary>Gets whether the A12 hash was checked against a caller-supplied expected hash.</summary>
        public bool A12ProvenanceVerified { get; internal set; }

        /// <summary>Gets the peak working set after importing A12 vocabulary but before GCIDE entries.</summary>
        public long A12PeakWorkingSetBytes { get; internal set; }

        /// <summary>Gets the combined process peak working set after importing the GCIDE sample.</summary>
        public long CombinedPeakWorkingSetBytes { get; internal set; }

        /// <summary>Gets the measured additional peak above the A12-only phase.</summary>
        public long GcideIncrementalPeakBytes { get; internal set; }

        /// <summary>Gets the peak working set after the last batch checkpoint, before the deferred presentation pass.</summary>
        public long BatchPeakWorkingSetBytes { get; internal set; }

        /// <summary>Gets the working set immediately before the deferred presentation pass.</summary>
        public long BeforePresentationWorkingSetBytes { get; internal set; }

        /// <summary>Gets the working set immediately after the deferred presentation pass.</summary>
        public long AfterPresentationWorkingSetBytes { get; internal set; }

        /// <summary>Gets the batch/data incremental peak above the phase start.</summary>
        public long DataIncrementalPeakBytes { get; internal set; }

        /// <summary>Gets the presentation-pass incremental growth above the phase start.</summary>
        public long PresentationIncrementalBytes { get; internal set; }

        /// <summary>Gets the polling interval used by the process working-set peak sampler.</summary>
        public int WorkingSetSampleIntervalMilliseconds { get; internal set; }

        /// <summary>Gets the linearly projected peak for all corpus headwords plus the resident A12 vocabulary.</summary>
        public long? ProjectedFullCorpusPeakBytes { get; internal set; }

        /// <summary>Gets whether the projection is within the configured cap; null means the run was resumed.</summary>
        public bool? ProjectionWithinMemoryLimit { get; internal set; }

        /// <summary>Gets the combined checkpoint-store size in bytes.</summary>
        public long CombinedStoreBytes { get; internal set; }

        /// <summary>Gets the path to the importer sidecar manifest.</summary>
        public string ManifestPath { get; internal set; } = string.Empty;

        /// <summary>Gets the completed bounded-import manifest.</summary>
        public GcideImportManifest? ImportManifest { get; internal set; }
    }

    /// <summary>
    /// Public facade for the actual GCIDE corpus memory-gate sample. Full-corpus import is intentionally not exposed
    /// here until the Step 6.2 12 GiB projection is reviewed and accepted.
    /// </summary>
    public static class GcideImportFacade
    {
        private const int WorkingSetSampleIntervalMilliseconds = 20;

        /// <summary>Runs a deterministic bounded headword sample against the actual GCIDE CIDE letter files in <c>LRD_Core.Instance</c>.</summary>
        /// <param name="options">Corpus, A12, scratch, sampling, checkpoint, and memory-limit options.</param>
        /// <param name="cancellationToken">Cancellation token checked during corpus scanning and batch import.</param>
        /// <returns>Corpus/sample hashes, import manifest, disk size, and peak-memory projection.</returns>
        public static GcideImportRunResult RunMemoryGateSample(
            GcideImportOptions options,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(options);
            LRD_Core core = LRD_Core.Instance;
            ArgumentException.ThrowIfNullOrWhiteSpace(options.CorpusDirectory);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.A12FilePath);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.WorkingDirectory);
            if (options.SampleHeadwordCount <= 0) throw new ArgumentOutOfRangeException(nameof(options.SampleHeadwordCount));
            if (options.BatchSize <= 0) throw new ArgumentOutOfRangeException(nameof(options.BatchSize));
            if (options.MemoryLimitBytes <= 0) throw new ArgumentOutOfRangeException(nameof(options.MemoryLimitBytes));

            cancellationToken.ThrowIfCancellationRequested();
            string workDirectory = Path.GetFullPath(options.WorkingDirectory);
            Directory.CreateDirectory(workDirectory);
            string pipelineManifestPath = Path.Combine(workDirectory, "gcide-import-manifest.json");
            string checkpointStorePath = Path.Combine(workDirectory, "checkpoint-store");
            bool hasManifest = File.Exists(pipelineManifestPath);
            bool hasStore = Directory.Exists(checkpointStorePath);
            if (options.Resume && hasManifest != hasStore)
            {
                throw new InvalidDataException("A resumable GCIDE sample requires both its checkpoint store and manifest.");
            }
            if (!options.Resume && (hasManifest || hasStore))
            {
                throw new IOException("The sample working directory already contains a checkpoint; set Resume or choose another directory.");
            }
            var result = new GcideImportRunResult { ManifestPath = pipelineManifestPath };
            var totalTimer = Stopwatch.StartNew();
            var corpusTimer = Stopwatch.StartNew();
            result.CorpusSha256 = GcideCorpusReader.ComputeCorpusSha256(options.CorpusDirectory);
            (List<GcideParsedEntry> sample, long corpusHeadwordCount) = SelectHeadwordSample(
                options.CorpusDirectory, options.SampleHeadwordCount, options.SampleSeed, cancellationToken);
            result.CorpusHeadwordCount = corpusHeadwordCount;
            result.SampleHeadwordCount = sample.Count;
            result.SampleSeed = options.SampleSeed;
            result.SampleHeadwordListSha256 = HashSample(sample);
            result.LegacyEntityFallbackCount = sample.Sum(entry => entry.LegacyEntityFallbacks.Count);
            result.LegacyEntityFallbackNames = Array.AsReadOnly(sample.SelectMany(entry => entry.LegacyEntityFallbacks)
                .Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToArray());
            corpusTimer.Stop();

            cancellationToken.ThrowIfCancellationRequested();
            var a12Timer = Stopwatch.StartNew();
            (_, VocabData vocab, WeightSource source, _, string a12Sha256) =
                WeightFile.ReadHeaderAndVocab(options.A12FilePath, options.ExpectedA12Sha256);
            a12Timer.Stop();
            result.A12Sha256 = a12Sha256;
            result.A12ProvenanceVerified = !string.IsNullOrWhiteSpace(options.ExpectedA12Sha256);

            bool checkpointExists = hasManifest && hasStore;
            Process process = Process.GetCurrentProcess();
            long a12PeakWorkingSet = 0;
            long a12StoreBytes = 0;
            long a12ImportMilliseconds = 0;
            if (!checkpointExists)
            {
                if (!core.initialized) core.InitializeCore();
                using var a12WorkingSetSampler = new WorkingSetPeakSampler(process, WorkingSetSampleIntervalMilliseconds);
                var importTimer = Stopwatch.StartNew();
                _ = new A12VocabImporter(vocab, a12Sha256, source.File).Import(core);
                importTimer.Stop();
                a12ImportMilliseconds = importTimer.ElapsedMilliseconds;
                string a12BaselinePath = Path.Combine(workDirectory, "a12-baseline-store");
                core.StreamTrustedDictionariesToDisk(a12BaselinePath);
                a12StoreBytes = DirectorySize(a12BaselinePath);
                a12PeakWorkingSet = a12WorkingSetSampler.PeakBytes;
                result.A12PeakWorkingSetBytes = a12PeakWorkingSet;
            }
            else
            {
                // A resumed process cannot reproduce the original process peak; report the new-process peak separately.
                result.A12PeakWorkingSetBytes = 0;
            }

            using var gcideWorkingSetSampler = new WorkingSetPeakSampler(process, WorkingSetSampleIntervalMilliseconds);
            long phaseStartWorkingSet = gcideWorkingSetSampler.StartingWorkingSetBytes;
            long batchPeak = phaseStartWorkingSet;
            long beforePresentation = 0;
            long afterPresentation = 0;
            var gcideTimer = Stopwatch.StartNew();
            var linker = new GcideA12CrossLinker(
                vocab,
                a12Sha256,
                GcideImportPipeline.GetSharedSenseId(result.CorpusSha256),
                batchSize: options.BatchSize);
            GcideImportManifest importManifest = GcideImportPipeline.Run(
                core,
                sample,
                linker,
                result.CorpusSha256,
                pipelineManifestPath,
                options.BatchSize,
                options.Resume,
                cancellationToken,
                stageObserver: (stage, bytes) =>
                {
                    switch (stage)
                    {
                        case GcideImportStage.Batch:
                            if (bytes > batchPeak) batchPeak = bytes;
                            break;
                        case GcideImportStage.BeforePresentation:
                            beforePresentation = bytes;
                            break;
                        case GcideImportStage.AfterPresentation:
                            afterPresentation = bytes;
                            break;
                    }
                });
            gcideTimer.Stop();
            result.CombinedPeakWorkingSetBytes = gcideWorkingSetSampler.PeakBytes;
            result.WorkingSetSampleIntervalMilliseconds = WorkingSetSampleIntervalMilliseconds;
            result.BatchPeakWorkingSetBytes = batchPeak;
            result.BeforePresentationWorkingSetBytes = beforePresentation;
            result.AfterPresentationWorkingSetBytes = afterPresentation;
            result.DataIncrementalPeakBytes = Math.Max(0, batchPeak - phaseStartWorkingSet);
            result.PresentationIncrementalBytes = beforePresentation > 0
                ? Math.Max(0, afterPresentation - beforePresentation)
                : 0;
            result.GcideIncrementalPeakBytes = checkpointExists || a12PeakWorkingSet == 0
                ? 0
                : Math.Max(0, result.CombinedPeakWorkingSetBytes - phaseStartWorkingSet);
            result.CombinedStoreBytes = DirectorySize(checkpointStorePath);
            result.ImportManifest = importManifest;

            if (!checkpointExists && sample.Count > 0)
            {
                decimal projected = a12PeakWorkingSet +
                                    (decimal)result.GcideIncrementalPeakBytes * result.CorpusHeadwordCount / sample.Count;
                result.ProjectedFullCorpusPeakBytes = projected >= long.MaxValue ? long.MaxValue : (long)Math.Ceiling(projected);
                result.ProjectionWithinMemoryLimit = result.ProjectedFullCorpusPeakBytes <= options.MemoryLimitBytes;
            }

            totalTimer.Stop();
            var measurement = new GcideStep62MeasurementReport
            {
                CorpusSha256 = result.CorpusSha256,
                A12Sha256 = result.A12Sha256,
                ExpectedA12Sha256 = options.ExpectedA12Sha256,
                A12ProvenanceVerified = result.A12ProvenanceVerified,
                CorpusHeadwordCount = result.CorpusHeadwordCount,
                SampleHeadwordCount = result.SampleHeadwordCount,
                SampleSeed = result.SampleSeed,
                SampleHeadwordListSha256 = result.SampleHeadwordListSha256,
                LegacyEntityFallbackCount = result.LegacyEntityFallbackCount,
                LegacyEntityFallbackNames = result.LegacyEntityFallbackNames,
                BatchSize = options.BatchSize,
                WasResumed = checkpointExists,
                CorpusScanMilliseconds = corpusTimer.ElapsedMilliseconds,
                A12HeaderReadMilliseconds = a12Timer.ElapsedMilliseconds,
                A12ImportMilliseconds = a12ImportMilliseconds,
                GcideImportMilliseconds = gcideTimer.ElapsedMilliseconds,
                TotalMilliseconds = totalTimer.ElapsedMilliseconds,
                A12PeakWorkingSetBytes = result.A12PeakWorkingSetBytes,
                CombinedPeakWorkingSetBytes = result.CombinedPeakWorkingSetBytes,
                BatchPeakWorkingSetBytes = result.BatchPeakWorkingSetBytes,
                BeforePresentationWorkingSetBytes = result.BeforePresentationWorkingSetBytes,
                AfterPresentationWorkingSetBytes = result.AfterPresentationWorkingSetBytes,
                DataIncrementalPeakBytes = result.DataIncrementalPeakBytes,
                PresentationIncrementalBytes = result.PresentationIncrementalBytes,
                WorkingSetSampleIntervalMilliseconds = result.WorkingSetSampleIntervalMilliseconds,
                ProjectedFullCorpusPeakBytes = result.ProjectedFullCorpusPeakBytes,
                MemoryLimitBytes = options.MemoryLimitBytes,
                ProjectionWithinMemoryLimit = result.ProjectionWithinMemoryLimit,
                A12BaselineStoreBytes = a12StoreBytes,
                CombinedStoreBytes = result.CombinedStoreBytes,
                ImportManifestPath = pipelineManifestPath
            };
            WriteMeasurementReportAtomically(Path.Combine(workDirectory, "step-6.2-measurement.json"), measurement);
            return result;
        }

        private static (List<GcideParsedEntry> Sample, long CorpusHeadwordCount) SelectHeadwordSample(
            string corpusDirectory,
            int sampleLimit,
            int seed,
            CancellationToken cancellationToken)
        {
            var random = new Random(seed);
            var reservoir = new List<GcideParsedEntry>(sampleLimit);
            long seen = 0;
            foreach (GcideParsedEntry entry in GcideCorpusReader.ReadEntries(corpusDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (GcideParsedHeadword headword in entry.Headwords)
                {
                    seen++;
                    var singleHeadword = new GcideParsedHeadword(
                        headword.Text,
                        headword.PartOfSpeech,
                        headword.UsedHwFallback);
                    var sampleEntry = new GcideParsedEntry(new[] { singleHeadword }, entry.Definitions, entry.LegacyEntityFallbacks);
                    if (reservoir.Count < sampleLimit)
                    {
                        reservoir.Add(sampleEntry);
                    }
                    else
                    {
                        long replacement = random.NextInt64(seen);
                        if (replacement < sampleLimit) reservoir[(int)replacement] = sampleEntry;
                    }
                }
            }
            return (reservoir, seen);
        }

        private static string HashSample(IReadOnlyList<GcideParsedEntry> sample)
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (GcideParsedEntry entry in sample)
            {
                GcideParsedHeadword headword = entry.Headwords[0];
                AppendHashField(hash, headword.Text);
                AppendHashField(hash, headword.PartOfSpeech.RawValue);
                foreach (string definition in entry.Definitions) AppendHashField(hash, definition);
                AppendHashField(hash, null);
            }
            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }

        private static void AppendHashField(IncrementalHash hash, string? value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            Span<byte> length = stackalloc byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }

        private static long DirectorySize(string directory)
        {
            if (!Directory.Exists(directory)) return 0;
            long total = 0;
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                total = checked(total + new FileInfo(file).Length);
            }
            return total;
        }

        private static void WriteMeasurementReportAtomically(string path, GcideStep62MeasurementReport report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            string tempPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                string json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(tempPath, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
        }

        private sealed class WorkingSetPeakSampler : IDisposable
        {
            private readonly Process process;
            private readonly Timer timer;
            private long peakBytes;
            private int disposed;

            public WorkingSetPeakSampler(Process process, int intervalMilliseconds)
            {
                this.process = process;
                process.Refresh();
                StartingWorkingSetBytes = process.WorkingSet64;
                peakBytes = StartingWorkingSetBytes;
                timer = new Timer(Sample, null, intervalMilliseconds, intervalMilliseconds);
            }

            public long StartingWorkingSetBytes { get; }

            public long PeakBytes
            {
                get
                {
                    Sample(null);
                    return Interlocked.Read(ref peakBytes);
                }
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref disposed, 1) != 0) return;
                timer.Dispose();
                Sample(null);
            }

            private void Sample(object? state)
            {
                if (Volatile.Read(ref disposed) != 0 && state is not null) return;
                try
                {
                    process.Refresh();
                    long current = process.WorkingSet64;
                    long observed;
                    do
                    {
                        observed = Interlocked.Read(ref peakBytes);
                        if (current <= observed) return;
                    }
                    while (Interlocked.CompareExchange(ref peakBytes, current, observed) != observed);
                }
                catch (InvalidOperationException)
                {
                    // The process may be exiting during shutdown; the last successful sample remains usable.
                }
            }
        }
    }

    /// <summary>Serialized Step 6.2 provenance and measurement details for a bounded GCIDE sample.</summary>
    internal sealed class GcideStep62MeasurementReport
    {
        public string CorpusSha256 { get; init; } = string.Empty;
        public string A12Sha256 { get; init; } = string.Empty;
        public string? ExpectedA12Sha256 { get; init; }
        public bool A12ProvenanceVerified { get; init; }
        public long CorpusHeadwordCount { get; init; }
        public int SampleHeadwordCount { get; init; }
        public int SampleSeed { get; init; }
        public string SampleHeadwordListSha256 { get; init; } = string.Empty;
        public int LegacyEntityFallbackCount { get; init; }
        public IReadOnlyList<string> LegacyEntityFallbackNames { get; init; } = Array.Empty<string>();
        public int BatchSize { get; init; }
        public bool WasResumed { get; init; }
        public long CorpusScanMilliseconds { get; init; }
        public long A12HeaderReadMilliseconds { get; init; }
        public long A12ImportMilliseconds { get; init; }
        public long GcideImportMilliseconds { get; init; }
        public long TotalMilliseconds { get; init; }
        public long A12PeakWorkingSetBytes { get; init; }
        public long CombinedPeakWorkingSetBytes { get; init; }
        public long BatchPeakWorkingSetBytes { get; init; }
        public long BeforePresentationWorkingSetBytes { get; init; }
        public long AfterPresentationWorkingSetBytes { get; init; }
        public long DataIncrementalPeakBytes { get; init; }
        public long PresentationIncrementalBytes { get; init; }
        public int WorkingSetSampleIntervalMilliseconds { get; init; }
        public long? ProjectedFullCorpusPeakBytes { get; init; }
        public long MemoryLimitBytes { get; init; }
        public bool? ProjectionWithinMemoryLimit { get; init; }
        public long A12BaselineStoreBytes { get; init; }
        public long CombinedStoreBytes { get; init; }
        public string ImportManifestPath { get; init; } = string.Empty;
    }
}
