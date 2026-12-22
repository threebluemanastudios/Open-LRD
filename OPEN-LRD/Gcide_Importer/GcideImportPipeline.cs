using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using OPEN_LRD.Foundations;
using OPEN_LRD.Model_Importer;

namespace OPEN_LRD.Gcide_Importer
{
    /// <summary>Measurement stages reported by the import pipeline.</summary>
    internal enum GcideImportStage
    {
        /// <summary>A batch checkpoint completed.</summary>
        Batch,
        /// <summary>All entries are imported and the deferred presentation pass is about to run.</summary>
        BeforePresentation,
        /// <summary>The deferred presentation pass completed.</summary>
        AfterPresentation,
    }

    /// <summary>Manifest for a bounded GCIDE import or memory-gate sample; not a full-corpus final manifest.</summary>
    public sealed class GcideImportManifest
    {
        /// <summary>Manifest schema version.</summary>
        public int SchemaVersion { get; init; } = 1;

        /// <summary>Normalized SHA-256 of the GCIDE source represented by the entries.</summary>
        public string GcideSourceSha256 { get; init; } = string.Empty;

        /// <summary>Normalized SHA-256 of the A12 vocabulary source used for overlap analysis.</summary>
        public string A12SourceSha256 { get; init; } = string.Empty;

        /// <summary>
        /// SHA-256 over the parsed entry sample (headwords and definitions in order). Resume refuses a
        /// checkpoint whose sample differs, so a changed sampling seed or parser cannot silently continue.
        /// </summary>
        public string EntrySampleSha256 { get; init; } = string.Empty;

        /// <summary>Whether the run applied the GCIDE-to-A12 cross-link pass. A verified checkpoint must then contain its links.</summary>
        public bool CrossLinkApplied { get; init; }

        /// <summary>Deterministic shared GCIDE sense identifier.</summary>
        public Guid SharedSenseId { get; init; }

        /// <summary>Deterministic GCIDE provenance source identifier.</summary>
        public Guid SourceId { get; init; }

        /// <summary>Group identifiers created for completed batches, in batch order.</summary>
        public IReadOnlyList<Guid> GroupIds { get; init; } = Array.Empty<Guid>();

        /// <summary>Number of group containers associated with the GCIDE source.</summary>
        public int GroupCount { get; init; }

        /// <summary>Number of entries fully committed to the latest store checkpoint.</summary>
        public int NextEntryIndex { get; init; }

        /// <summary>Last fully checkpointed batch index, or -1 before the first batch.</summary>
        public int LastCompletedBatchIndex { get; init; } = -1;

        /// <summary>Configured number of entries per checkpoint batch.</summary>
        public int BatchSize { get; init; }

        /// <summary>Whether every supplied parsed entry has been checkpointed.</summary>
        public bool IsComplete { get; init; }

        /// <summary>Number of parsed entry records provided to this run.</summary>
        public int ParsedEntryCount { get; init; }

        /// <summary>Number of parsed headwords, including entries rejected by POS trust gating.</summary>
        public int ParsedHeadwordCount { get; init; }

        /// <summary>Number of recognized-POS headwords trusted or reused.</summary>
        public int TrustedHeadwordCount { get; init; }

        /// <summary>Number of headwords rejected because their POS was absent or unrecognized.</summary>
        public int UnknownPosHeadwordCount { get; init; }

        /// <summary>Number of constituent trusted word records ensured.</summary>
        public int TrustedWordCount { get; init; }

        /// <summary>Number of trusted multi-word sentence records ensured.</summary>
        public int TrustedSentenceCount { get; init; }

        /// <summary>Number of definitions stored across accepted headword usages.</summary>
        public int StoredDefinitionCount { get; init; }

        /// <summary>Number of definition strings parsed before POS trust gating.</summary>
        public int ParsedDefinitionCount { get; init; }

        /// <summary>Number of GCIDE webfont entities replaced by their plain-name fallback because no glyph mapping was available.</summary>
        public int LegacyEntityFallbackCount { get; init; }

        /// <summary>Sorted legacy webfont entity names that required plain-name fallback.</summary>
        public IReadOnlyList<string> LegacyEntityFallbackNames { get; init; } = Array.Empty<string>();

        /// <summary>Non-mutating exact/variant/subword overlap report for all parsed headwords.</summary>
        public GcideA12OverlapReport? A12Overlap { get; init; }

        /// <summary>Counts by raw and mapped POS, including unrecognized values.</summary>
        public IReadOnlyList<GcidePosManifestCount> PosMappings { get; init; } = Array.Empty<GcidePosManifestCount>();
    }

    /// <summary>One raw-to-mapped POS frequency entry stored in the synthetic manifest.</summary>
    public sealed class GcidePosManifestCount
    {
        /// <summary>Unmodified parsed raw POS code, if present.</summary>
        public string? RawPos { get; init; }

        /// <summary>Name of the mapped <see cref="PartOfSpeech"/> value.</summary>
        public string MappedPos { get; init; } = nameof(PartOfSpeech.Unknown);

        /// <summary>Whether the raw POS was recognized by the explicit mapper table.</summary>
        public bool IsRecognized { get; init; }

        /// <summary>Number of parsed headwords with this raw-to-mapped value.</summary>
        public int HeadwordCount { get; init; }
    }

    /// <summary>Cumulative counts for a processed prefix or for the whole supplied corpus.</summary>
    internal sealed class GcideImportStats
    {
        private readonly Dictionary<(string? Raw, string Mapped, bool Recognized), int> posCounts = new();
        private readonly HashSet<string> legacyNames = new(StringComparer.Ordinal);

        public int ParsedHeadwords { get; private set; }
        public int TrustedHeadwords { get; private set; }
        public int UnknownPosHeadwords { get; private set; }
        public int TrustedWords { get; private set; }
        public int TrustedSentences { get; private set; }
        public int StoredDefinitions { get; private set; }
        public int ParsedDefinitions { get; private set; }
        public int LegacyEntityFallbacks { get; private set; }

        public void Add(GcideParsedEntry entry)
        {
            ParsedDefinitions += entry.Definitions.Count;
            foreach (string name in entry.LegacyEntityFallbacks)
            {
                LegacyEntityFallbacks++;
                legacyNames.Add(name);
            }

            int distinctDefinitions = entry.Definitions.Distinct(StringComparer.Ordinal).Count();
            foreach (GcideParsedHeadword headword in entry.Headwords)
            {
                ParsedHeadwords++;
                StoredDefinitions += distinctDefinitions;
                (string? Raw, string Mapped, bool Recognized) key = (
                    headword.PartOfSpeech.RawValue,
                    headword.PartOfSpeech.PartOfSpeech.ToString(),
                    headword.PartOfSpeech.IsRecognized);
                posCounts.TryGetValue(key, out int count);
                posCounts[key] = count + 1;

                if (!IsTrustable(headword.PartOfSpeech))
                {
                    UnknownPosHeadwords++;
                    continue;
                }

                TrustedHeadwords++;
                string[] tokens = headword.Text.IndexOf(' ') >= 0
                    ? headword.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    : new[] { headword.Text };
                TrustedWords += tokens.Distinct(StringComparer.Ordinal).Count();
                if (headword.Text.IndexOf(' ') >= 0) TrustedSentences++;
            }
        }

        public IReadOnlyList<GcidePosManifestCount> ToPosCounts() => posCounts
            .Select(entry => new GcidePosManifestCount
            {
                RawPos = entry.Key.Raw,
                MappedPos = entry.Key.Mapped,
                IsRecognized = entry.Key.Recognized,
                HeadwordCount = entry.Value
            })
            .OrderBy(item => item.RawPos ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(item => item.MappedPos, StringComparer.Ordinal)
            .ToList();

        public IReadOnlyList<string> LegacyNames() => legacyNames
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        private static bool IsTrustable(GcidePartOfSpeechMapping mapping) =>
            mapping.IsRecognized && mapping.PartOfSpeech != PartOfSpeech.Unknown && Enum.IsDefined(mapping.PartOfSpeech);
    }

    /// <summary>Progress reported after a store checkpoint and its manifest cursor are durable.</summary>
    internal sealed class GcideImportProgress
    {
        internal GcideImportProgress(int batchIndex, int nextEntryIndex, int totalEntryCount)
        {
            BatchIndex = batchIndex;
            NextEntryIndex = nextEntryIndex;
            TotalEntryCount = totalEntryCount;
        }

        /// <summary>Zero-based completed batch index.</summary>
        public int BatchIndex { get; }

        /// <summary>First entry index not yet committed.</summary>
        public int NextEntryIndex { get; }

        /// <summary>Total number of supplied parsed entries.</summary>
        public int TotalEntryCount { get; }
    }

    /// <summary>
    /// Imports a bounded list of parsed GCIDE entries. It checkpoints/resumes the supplied batch and is used by the
    /// actual-corpus memory-gate facade and full-corpus import.
    /// </summary>
    internal static class GcideImportPipeline
    {
        private const int MaximumUsageDefinitionBytes = 1_048_576;
        private const string GcideSourceName = "GCIDE 0.54";

        /// <summary>Trusts recognized-POS words in bounded batches and atomically checkpoints the store and manifest.</summary>
        /// <param name="core">Mutable core that receives the trusted synthetic import.</param>
        /// <param name="entries">Small list of parsed entries; all their headwords participate in overlap analysis.</param>
        /// <param name="crossLinker">A linker built for the A12 vocabulary to measure exact/variant/subword overlap.</param>
        /// <param name="gcideSourceSha256">SHA-256 provenance of the GCIDE input represented by these fixtures.</param>
        /// <param name="manifestPath">Destination path for the JSON manifest.</param>
        /// <param name="batchSize">Maximum number of parsed entries in each resumable checkpoint batch.</param>
        /// <param name="resume">Loads the last validated checkpoint when its store and manifest both exist.</param>
        /// <param name="cancellationToken">Cancellation token checked between entries and after durable checkpoints.</param>
        /// <param name="progress">Optional synchronous progress sink invoked after each durable batch checkpoint.</param>
        /// <param name="autoCrossLink">When true, runs the GCIDE to <c>.a12</c> cross-linker after the final checkpoint.</param>
        /// <param name="stageObserver">Optional stage/working-set probe for the Step 6.2 measurement.</param>
        /// <param name="storeDirectory">Optional explicit checkpoint store path; defaults to <c>checkpoint-store</c> beside the manifest.</param>
        /// <returns>Counts and overlap data written to the manifest.</returns>
        internal static GcideImportManifest Run(
            LRD_Core core,
            IReadOnlyList<GcideParsedEntry> entries,
            GcideA12CrossLinker crossLinker,
            string gcideSourceSha256,
            string manifestPath,
            int batchSize = 1000,
            bool resume = false,
            CancellationToken cancellationToken = default,
            IProgress<GcideImportProgress>? progress = null,
            bool autoCrossLink = false,
            Action<GcideImportStage, long>? stageObserver = null,
            string? storeDirectory = null)
        {
            ArgumentNullException.ThrowIfNull(core);
            ArgumentNullException.ThrowIfNull(entries);
            ArgumentNullException.ThrowIfNull(crossLinker);
            ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);
            if (batchSize <= 0) throw new ArgumentOutOfRangeException(nameof(batchSize));
            string normalizedGcideSha = A12DeterministicIds.NormalizeSha256(gcideSourceSha256);
            ValidateEntries(entries);
            cancellationToken.ThrowIfCancellationRequested();
            string entrySampleSha256 = ComputeEntrySampleSha256(entries);

            string[] allHeadwords = entries.SelectMany(entry => entry.Headwords)
                .Select(headword => headword.Text)
                .ToArray();
            GcideA12OverlapReport overlap = crossLinker.AnalyzeOverlap(allHeadwords);
            Guid sharedSenseId = GetSharedSenseId(normalizedGcideSha);
            Guid sourceId = StableId(normalizedGcideSha, "source", "gcide-0.54");
            var totals = new GcideImportStats();
            foreach (GcideParsedEntry entry in entries) totals.Add(entry);
            var processed = new GcideImportStats();
            string fullManifestPath = Path.GetFullPath(manifestPath);
            string checkpointDirectory = Path.GetDirectoryName(fullManifestPath) ??
                                         throw new ArgumentException("A manifest parent directory is required.", nameof(manifestPath));
            string storePath = storeDirectory is null
                ? Path.Combine(checkpointDirectory, "checkpoint-store")
                : Path.GetFullPath(storeDirectory);
            bool manifestExists = File.Exists(fullManifestPath);
            bool storeExists = Directory.Exists(storePath);
            int nextEntryIndex = 0;
            int lastCompletedBatchIndex = -1;
            int completedGroupCount = 0;
            bool loadedCheckpoint = false;

            if (resume)
            {
                if (manifestExists != storeExists)
                {
                    throw new InvalidDataException("A resumable GCIDE checkpoint requires both its store and manifest.");
                }
                if (manifestExists)
                {
                    (nextEntryIndex, lastCompletedBatchIndex, completedGroupCount) = ReadCheckpointCursor(
                        fullManifestPath,
                        normalizedGcideSha,
                        overlap.A12FileSha256,
                        sourceId,
                        entries.Count,
                        batchSize,
                        entrySampleSha256);
                    for (int index = 0; index < nextEntryIndex; index++) processed.Add(entries[index]);
                    core.StreamTrustedDictionariesFromDisk(storePath, replaceExisting: true, preloadAllIntoMemory: true);
                    loadedCheckpoint = true;
                }
                else if (!core.initialized)
                {
                    core.InitializeCore();
                }
            }
            else
            {
                if (manifestExists || storeExists)
                {
                    throw new IOException("The synthetic GCIDE checkpoint already exists; pass resume=true or choose a new path.");
                }
                if (!core.initialized) core.InitializeCore();
            }

            if (loadedCheckpoint)
            {
                ValidateLoadedCheckpoint(core, sharedSenseId, sourceId, normalizedGcideSha, completedGroupCount);
            }
            else
            {
                EnsureSharedSense(core, sharedSenseId);
                EnsureSource(core, sourceId);
            }

            IDisposable presentationScope = core.SuspendPresentationRecalculation();
            try
            {
                while (nextEntryIndex < entries.Count)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int batchIndex = nextEntryIndex / batchSize;
                    int batchEnd = Math.Min(entries.Count, nextEntryIndex + batchSize);
                    var batchSentenceIds = new List<Guid>();
                    ImportEntryRange(
                        core,
                        entries,
                        nextEntryIndex,
                        batchEnd,
                        normalizedGcideSha,
                        sharedSenseId,
                        batchSentenceIds,
                        cancellationToken);
                    EnsureBatchGroup(core, normalizedGcideSha, sourceId, batchIndex, batchSentenceIds);

                    for (int index = nextEntryIndex; index < batchEnd; index++) processed.Add(entries[index]);
                    nextEntryIndex = batchEnd;
                    lastCompletedBatchIndex = batchIndex;
                    completedGroupCount++;
                    core.StreamTrustedDictionariesToDisk(storePath);
                    GcideImportManifest checkpoint = CreateManifest(
                        totals,
                        processed,
                        entries.Count,
                        overlap,
                        normalizedGcideSha,
                        sharedSenseId,
                        sourceId,
                        batchSize,
                        nextEntryIndex,
                        lastCompletedBatchIndex,
                        completedGroupCount,
                        entrySampleSha256,
                        crossLinkApplied: false);
                    WriteManifestAtomically(fullManifestPath, checkpoint);
                    progress?.Report(new GcideImportProgress(batchIndex, nextEntryIndex, entries.Count));
                    stageObserver?.Invoke(GcideImportStage.Batch, Environment.WorkingSet);
                }
                stageObserver?.Invoke(GcideImportStage.BeforePresentation, Environment.WorkingSet);
            }
            finally
            {
                // Runs the single deferred presentation pass over everything imported so far.
                presentationScope.Dispose();
            }
            stageObserver?.Invoke(GcideImportStage.AfterPresentation, Environment.WorkingSet);
            if (autoCrossLink)
            {
                crossLinker.CrossLink(core, cancellationToken: cancellationToken);
            }
            // The per-batch checkpoints were written while presentations were suspended and before the
            // cross-link pass, so the final store is written again here; otherwise both are lost.
            core.StreamTrustedDictionariesToDisk(storePath);
            GcideImportManifest finalManifest = CreateManifest(
                totals,
                processed,
                entries.Count,
                overlap,
                normalizedGcideSha,
                sharedSenseId,
                sourceId,
                batchSize,
                nextEntryIndex,
                lastCompletedBatchIndex,
                completedGroupCount,
                entrySampleSha256,
                crossLinkApplied: autoCrossLink);
            WriteManifestAtomically(fullManifestPath, finalManifest);
            return finalManifest;
        }

        private static void ValidateEntries(IReadOnlyList<GcideParsedEntry> entries)
        {
            foreach (GcideParsedEntry entry in entries)
            {
                ArgumentNullException.ThrowIfNull(entry);
                int definitionsBytes = 0;
                foreach (string definition in entry.Definitions)
                {
                    ArgumentNullException.ThrowIfNull(definition);
                    int definitionBytes = Encoding.UTF8.GetByteCount(definition);
                    if (definitionBytes > UsageBox.MaximumDefinitionBytes)
                    {
                        throw new InvalidDataException(
                            $"A GCIDE definition is {definitionBytes} UTF-8 bytes; the limit is {UsageBox.MaximumDefinitionBytes}.");
                    }
                    definitionsBytes = checked(definitionsBytes + definitionBytes);
                }
                if (definitionsBytes > MaximumUsageDefinitionBytes)
                {
                    throw new InvalidDataException(
                        $"A GCIDE entry's definitions total {definitionsBytes} UTF-8 bytes; the usage limit is {MaximumUsageDefinitionBytes}.");
                }

                foreach (GcideParsedHeadword headword in entry.Headwords)
                {
                    ArgumentNullException.ThrowIfNull(headword);
                    if (string.IsNullOrWhiteSpace(headword.Text))
                    {
                        throw new InvalidDataException("A parsed GCIDE headword cannot be empty or whitespace-only.");
                    }
                }
            }
        }

        private static void EnsureSharedSense(LRD_Core core, Guid senseId)
        {
            if (core.GetTrustedSenseBox(senseId) is null && !core.AddTrustedSense(new SenseBox(senseId)))
            {
                throw new InvalidOperationException("The shared synthetic GCIDE sense could not be trusted.");
            }
        }

        private static void EnsureSource(LRD_Core core, Guid sourceId)
        {
            if (core.GetTrustedSourceBox(sourceId) is null &&
                !core.AddTrustedSource(new SourceBox(sourceId, GcideSourceName, Array.Empty<Guid>())))
            {
                throw new InvalidOperationException("The GCIDE provenance source could not be trusted.");
            }
        }

        private static void ImportEntryRange(
            LRD_Core core,
            IReadOnlyList<GcideParsedEntry> entries,
            int startEntryIndex,
            int endEntryIndex,
            string sourceSha,
            Guid senseId,
            List<Guid> batchSentenceIds,
            CancellationToken cancellationToken)
        {
            for (int entryIndex = startEntryIndex; entryIndex < endEntryIndex; entryIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                GcideParsedEntry entry = entries[entryIndex];
                for (int headwordIndex = 0; headwordIndex < entry.Headwords.Count; headwordIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    GcideParsedHeadword headword = entry.Headwords[headwordIndex];
                    GcidePartOfSpeechMapping pos = headword.PartOfSpeech;
                    string usageKey = entryIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
                                      headwordIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
                                      headword.Text;
                    Guid usageId = StableId(sourceSha, "usage", usageKey);
                    _ = EnsureUsage(core, usageId, entry.Definitions);
                    if (!IsTrustable(pos))
                    {
                        _ = EnsureSymbols(core, sourceSha, senseId, headword.Text);
                        continue;
                    }

                    if (headword.Text.IndexOf(' ') >= 0)
                    {
                        string[] tokenTexts = headword.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        var wordIds = new List<Guid>(tokenTexts.Length);
                        foreach (string tokenText in tokenTexts)
                        {
                            Guid wordId = EnsureWord(core, sourceSha, senseId, usageId, tokenText, pos.PartOfSpeech);
                            SetClusterKey(core, NodeTargetKind.Word, wordId, GetWordClusterKey(pos.PartOfSpeech));
                            wordIds.Add(wordId);
                        }
                        Guid sentenceId = EnsureSentence(core, sourceSha, senseId, usageId, wordIds);
                        SetClusterKey(core, NodeTargetKind.Sentence, sentenceId, GetSentenceClusterKey(headword.Text));
                        batchSentenceIds.Add(sentenceId);
                    }
                    else
                    {
                        Guid wordId = EnsureWord(core, sourceSha, senseId, usageId, headword.Text, pos.PartOfSpeech);
                        SetClusterKey(core, NodeTargetKind.Word, wordId, GetWordClusterKey(pos.PartOfSpeech));
                    }
                }
            }
        }

        private static void EnsureBatchGroup(
            LRD_Core core,
            string sourceSha,
            Guid sourceId,
            int batchIndex,
            IReadOnlyList<Guid> sentenceIds)
        {
            Guid groupId = StableId(sourceSha, "group", batchIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));
            GroupBox? existingGroup = core.GetTrustedGroupBox(groupId);
            if (existingGroup is null)
            {
                var group = new GroupBox(
                    groupId,
                    GcideSourceName + " batch " + batchIndex.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    sentenceIds);
                if (!core.AddTrustedGroup(group))
                {
                    throw new InvalidOperationException($"GCIDE batch group {groupId} could not be trusted.");
                }
            }
            else if (!existingGroup.GetSentences()!.SequenceEqual(sentenceIds))
            {
                throw new InvalidDataException($"Conflicting sentence membership for deterministic GCIDE group {groupId}.");
            }

            SourceBox? source = core.GetTrustedSourceBox(sourceId);
            if (source is null)
            {
                throw new InvalidOperationException("The GCIDE source must be trusted before its groups.");
            }
            if (!(source.GetGroupingIDs()?.Contains(groupId) ?? false) && !core.AddGroupToTrustedSource(sourceId, groupId))
            {
                throw new InvalidOperationException($"GCIDE batch group {groupId} could not be attached to its source.");
            }
        }

        private static bool IsTrustable(GcidePartOfSpeechMapping mapping) =>
            mapping.IsRecognized && mapping.PartOfSpeech != PartOfSpeech.Unknown && Enum.IsDefined(mapping.PartOfSpeech);

        private static GcideImportManifest CreateManifest(
            GcideImportStats totals,
            GcideImportStats processed,
            int totalEntryCount,
            GcideA12OverlapReport overlap,
            string gcideSha,
            Guid senseId,
            Guid sourceId,
            int batchSize,
            int nextEntryIndex,
            int lastCompletedBatchIndex,
            int groupCount,
            string entrySampleSha256,
            bool crossLinkApplied)
        {
            Guid[] groupIds = Enumerable.Range(0, groupCount)
                .Select(batchIndex => StableId(gcideSha, "group", batchIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                .ToArray();

            return new GcideImportManifest
            {
                GcideSourceSha256 = gcideSha,
                A12SourceSha256 = overlap.A12FileSha256,
                EntrySampleSha256 = entrySampleSha256,
                CrossLinkApplied = crossLinkApplied,
                SharedSenseId = senseId,
                SourceId = sourceId,
                GroupIds = Array.AsReadOnly(groupIds),
                GroupCount = groupCount,
                ParsedEntryCount = totalEntryCount,
                ParsedHeadwordCount = totals.ParsedHeadwords,
                TrustedHeadwordCount = processed.TrustedHeadwords,
                UnknownPosHeadwordCount = processed.UnknownPosHeadwords,
                TrustedWordCount = processed.TrustedWords,
                TrustedSentenceCount = processed.TrustedSentences,
                StoredDefinitionCount = processed.StoredDefinitions,
                ParsedDefinitionCount = totals.ParsedDefinitions,
                LegacyEntityFallbackCount = totals.LegacyEntityFallbacks,
                LegacyEntityFallbackNames = totals.LegacyNames(),
                A12Overlap = overlap,
                PosMappings = totals.ToPosCounts(),
                BatchSize = batchSize,
                NextEntryIndex = nextEntryIndex,
                LastCompletedBatchIndex = lastCompletedBatchIndex,
                IsComplete = nextEntryIndex == totalEntryCount
            };
        }

        private static (int NextEntryIndex, int LastCompletedBatchIndex, int GroupCount) ReadCheckpointCursor(
            string manifestPath,
            string expectedGcideSha,
            string expectedA12Sha,
            Guid expectedSourceId,
            int expectedEntryCount,
            int expectedBatchSize,
            string expectedEntrySampleSha256)
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = document.RootElement;
            bool sampleMatches = root.TryGetProperty("EntrySampleSha256", out JsonElement sampleElement) &&
                sampleElement.ValueKind == JsonValueKind.String &&
                string.Equals(sampleElement.GetString(), expectedEntrySampleSha256, StringComparison.Ordinal);
            if (root.GetProperty("SchemaVersion").GetInt32() != 1 ||
                !string.Equals(root.GetProperty("GcideSourceSha256").GetString(), expectedGcideSha, StringComparison.Ordinal) ||
                !string.Equals(root.GetProperty("A12SourceSha256").GetString(), expectedA12Sha, StringComparison.Ordinal) ||
                root.GetProperty("SourceId").GetGuid() != expectedSourceId ||
                root.GetProperty("ParsedEntryCount").GetInt32() != expectedEntryCount ||
                root.GetProperty("BatchSize").GetInt32() != expectedBatchSize ||
                !sampleMatches)
            {
                throw new InvalidDataException("The GCIDE checkpoint manifest does not match the current source, entry sample, or batch size.");
            }

            int nextEntryIndex = root.GetProperty("NextEntryIndex").GetInt32();
            int lastBatchIndex = root.GetProperty("LastCompletedBatchIndex").GetInt32();
            int groupCount = root.GetProperty("GroupCount").GetInt32();
            int maximumGroupCount = expectedEntryCount / expectedBatchSize +
                                   (expectedEntryCount % expectedBatchSize == 0 ? 0 : 1);
            int expectedLastBatchIndex = nextEntryIndex == 0 ? -1 : (nextEntryIndex - 1) / expectedBatchSize;
            if (nextEntryIndex < 0 || nextEntryIndex > expectedEntryCount ||
                (nextEntryIndex != expectedEntryCount && nextEntryIndex % expectedBatchSize != 0) ||
                groupCount < 0 || groupCount > maximumGroupCount || lastBatchIndex != expectedLastBatchIndex ||
                groupCount != lastBatchIndex + 1)
            {
                throw new InvalidDataException("The GCIDE checkpoint cursor is inconsistent or out of range.");
            }

            Guid[] declaredGroupIds = root.GetProperty("GroupIds").EnumerateArray()
                .Select(element => element.GetGuid())
                .ToArray();
            if (declaredGroupIds.Length != groupCount)
            {
                throw new InvalidDataException("The GCIDE checkpoint group list does not match its group count.");
            }
            Guid[] expectedGroupIds = Enumerable.Range(0, groupCount)
                .Select(batchIndex => StableId(expectedGcideSha, "group", batchIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                .ToArray();
            bool isComplete = root.GetProperty("IsComplete").GetBoolean();
            if (!declaredGroupIds.SequenceEqual(expectedGroupIds) ||
                isComplete != (nextEntryIndex == expectedEntryCount))
            {
                throw new InvalidDataException("The GCIDE checkpoint cursor is inconsistent or out of range.");
            }
            return (nextEntryIndex, lastBatchIndex, groupCount);
        }

        private static void ValidateLoadedCheckpoint(
            LRD_Core core,
            Guid senseId,
            Guid sourceId,
            string sourceSha,
            int groupCount)
        {
            if (core.GetTrustedSenseBox(senseId) is null)
            {
                throw new InvalidDataException("The GCIDE checkpoint does not contain its deterministic shared sense.");
            }
            SourceBox? source = core.GetTrustedSourceBox(sourceId);
            if (source is null)
            {
                throw new InvalidDataException("The GCIDE checkpoint does not contain its provenance source.");
            }
            HashSet<Guid> sourceGroupIds = (source.GetGroupingIDs() ?? new List<Guid>()).ToHashSet();
            for (int batchIndex = 0; batchIndex < groupCount; batchIndex++)
            {
                Guid groupId = StableId(sourceSha, "group", batchIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (core.GetTrustedGroupBox(groupId) is null || !sourceGroupIds.Contains(groupId))
                {
                    throw new InvalidDataException($"The GCIDE checkpoint is missing source/group provenance for batch {batchIndex}.");
                }
            }
        }

        private static UsageBox EnsureUsage(
            LRD_Core core,
            Guid usageId,
            IReadOnlyList<string> definitions)
        {
            UsageBox? existing = core.GetTrustedUsageBox(usageId);
            if (existing is not null)
            {
                // UsageBox stores definitions de-duplicated, so compare against the distinct input list;
                // otherwise a repeated <def> makes every replay or resume of this entry fail.
                if (!existing.GetDefinitions().SequenceEqual(definitions.Distinct(StringComparer.Ordinal), StringComparer.Ordinal))
                {
                    throw new InvalidDataException($"Conflicting definitions for deterministic GCIDE usage {usageId}.");
                }
                return existing;
            }

            var usage = new UsageBox(usageId);
            foreach (string definition in definitions) usage.AddDefinition(definition);
            if (!core.AddTrustedUsage(usage))
            {
                throw new InvalidOperationException($"GCIDE usage {usageId} could not be trusted.");
            }
            return usage;
        }

        private static Guid EnsureWord(
            LRD_Core core,
            string sourceSha,
            Guid senseId,
            Guid usageId,
            string text,
            PartOfSpeech partOfSpeech)
        {
            List<Guid> symbols = EnsureSymbols(core, sourceSha, senseId, text);
            WordBox existingOrCandidate = core.GetNewWordBox(symbols, senseId, usageId, partOfSpeech);
            if (core.GetTrustedWordBox(existingOrCandidate.GetWordID()) is WordBox existing)
            {
                return existing.GetWordID();
            }

            Guid wordId = StableId(sourceSha, "word", usageId.ToString("N") + ":" + partOfSpeech + ":" + text);
            var word = new WordBox(wordId, senseId, usageId, symbols, partOfSpeech);
            if (!core.AddTrustedWord(word))
            {
                throw new InvalidOperationException($"GCIDE word '{text}' could not be trusted.");
            }
            return wordId;
        }

        private static List<Guid> EnsureSymbols(LRD_Core core, string sourceSha, Guid senseId, string text)
        {
            var symbols = new List<Guid>(text.Length);
            foreach (char character in text)
            {
                SymbolBox candidate = core.GetNewSymbolBox(character, senseId);
                if (core.GetTrustedSymbolBox(candidate.GetSymbolID()) is null)
                {
                    Guid symbolId = StableId(sourceSha, "symbol", ((int)character).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    var symbol = new SymbolBox(symbolId, character);
                    symbol.SetSenseID(senseId);
                    if (!core.AddTrustedSymbol(symbol))
                    {
                        candidate = core.GetNewSymbolBox(character, senseId);
                        if (core.GetTrustedSymbolBox(candidate.GetSymbolID()) is null)
                        {
                            throw new InvalidOperationException($"GCIDE symbol U+{(int)character:X4} could not be trusted.");
                        }
                    }
                    else
                    {
                        candidate = symbol;
                    }
                }
                symbols.Add(candidate.GetSymbolID());
            }
            return symbols;
        }

        private static Guid EnsureSentence(
            LRD_Core core,
            string sourceSha,
            Guid senseId,
            Guid usageId,
            List<Guid> wordIds)
        {
            SentenceBox existingOrCandidate = core.GetNewSentenceBox(wordIds, senseId);
            if (core.GetTrustedSentenceBox(existingOrCandidate.GetSentenceID()) is SentenceBox existing)
            {
                return existing.GetSentenceID();
            }

            Guid sentenceId = StableId(sourceSha, "sentence", usageId.ToString("N") + ":" +
                string.Join("/", wordIds.Select(id => id.ToString("N"))));
            var sentence = new SentenceBox(sentenceId, senseId, wordIds);
            if (!core.AddTrustedSentence(sentence))
            {
                throw new InvalidOperationException($"GCIDE sentence {sentenceId} could not be trusted.");
            }
            return sentenceId;
        }

        private static Guid StableId(string sourceSha, string purpose, string key)
        {
            byte[] payload = Encoding.UTF8.GetBytes("OPEN-LRD/GCIDE/" + sourceSha + "/" + purpose + "/" + key);
            byte[] hash = SHA256.HashData(payload);
            Guid id = new Guid(hash.AsSpan(0, 16));
            return id == Guid.Empty ? new Guid(hash.AsSpan(16, 16)) : id;
        }


        /// <summary>Gets the persisted B21 cluster key for a trusted GCIDE word.</summary>
        /// <param name="partOfSpeech">Mapped lexical part of speech.</param>
        /// <returns>A lowercase <c>gcide:pos:</c> key.</returns>
        internal static string GetWordClusterKey(PartOfSpeech partOfSpeech)
        {
            return "gcide:pos:" + partOfSpeech.ToString().ToLowerInvariant();
        }

        /// <summary>Gets the persisted B21 cluster key for a trusted multi-word GCIDE headword.</summary>
        /// <param name="text">Normalized headword text.</param>
        /// <returns>A lowercase <c>gcide:initial:</c> key, or <c>gcide:initial:other</c>.</returns>
        internal static string GetSentenceClusterKey(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            foreach (char character in text)
            {
                if (character is >= 'A' and <= 'Z') return "gcide:initial:" + (char)(character + ('a' - 'A'));
                if (character is >= 'a' and <= 'z') return "gcide:initial:" + character;
            }
            return "gcide:initial:other";
        }

        /// <summary>Assigns Step 8 persisted cluster keys to every trusted GCIDE word and sentence in a sense.</summary>
        /// <param name="core">Mutable core containing the imported GCIDE sense.</param>
        /// <param name="senseId">Shared GCIDE sense identifier.</param>
        /// <param name="cancellationToken">Cancellation token checked between foundations.</param>
        /// <returns>Number of node presentations updated.</returns>
        internal static int ApplyClusterKeys(LRD_Core core, Guid senseId, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(core);
            if (senseId == Guid.Empty) throw new ArgumentException("The GCIDE sense id cannot be Guid.Empty.", nameof(senseId));
            int updated = 0;
            foreach (Guid wordId in core.GetTrustedWordsBySenseID(senseId))
            {
                cancellationToken.ThrowIfCancellationRequested();
                WordBox? word = core.GetTrustedWordBox(wordId);
                if (word is null || word.GetPartOfSpeech() is not PartOfSpeech partOfSpeech) continue;
                updated += SetClusterKey(core, NodeTargetKind.Word, wordId, GetWordClusterKey(partOfSpeech));
            }
            foreach (Guid sentenceId in core.GetTrustedSentencesBySenseID(senseId))
            {
                cancellationToken.ThrowIfCancellationRequested();
                updated += SetClusterKey(core, NodeTargetKind.Sentence, sentenceId, GetSentenceClusterKey(core.GetTextFromSentenceID(sentenceId)));
            }
            return updated;
        }

        private static int SetClusterKey(LRD_Core core, NodeTargetKind kind, Guid targetId, string clusterKey)
        {
            Node? node = core.GetTrustedNodeByTarget(kind, targetId);
            if (node is null || !core.SetNodeClusterKey(node.GetNodeID(), clusterKey))
            {
                throw new InvalidDataException($"Trusted GCIDE {kind} {targetId} has no node presentation for cluster key '{clusterKey}'.");
            }
            return 1;
        }

        internal static Guid GetSharedSenseId(string gcideSourceSha256)
        {
            string normalizedSha = A12DeterministicIds.NormalizeSha256(gcideSourceSha256);
            return StableId(normalizedSha, "sense", "shared-gcide");
        }

        private static string ComputeEntrySampleSha256(IReadOnlyList<GcideParsedEntry> entries)
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> separator = stackalloc byte[1];
            foreach (GcideParsedEntry entry in entries)
            {
                foreach (GcideParsedHeadword headword in entry.Headwords) AppendText(hash, headword.Text, separator);
                foreach (string definition in entry.Definitions) AppendText(hash, definition, separator);
            }
            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();

            static void AppendText(IncrementalHash hash, string text, ReadOnlySpan<byte> separator)
            {
                hash.AppendData(Encoding.UTF8.GetBytes(text));
                hash.AppendData(separator);
            }
        }

        private static void WriteManifestAtomically(string path, GcideImportManifest manifest)
        {
            string fullPath = Path.GetFullPath(path);
            string? directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory))
            {
                throw new ArgumentException("The manifest path must have a parent directory.", nameof(path));
            }
            Directory.CreateDirectory(directory);
            string temporaryPath = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                string json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(temporaryPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(temporaryPath, fullPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }
    }
}
