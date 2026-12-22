using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using OPEN_LRD.Foundations;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Persistence;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Gcide_Importer
{
    /// <summary>Options for the Step 6.5 full GCIDE import.</summary>
    public sealed class GcideFullImportOptions
    {
        /// <summary>Gets or initializes the directory containing CIDE.A through CIDE.Z and webfont.txt.</summary>
        public string CorpusDirectory { get; init; } = string.Empty;

        /// <summary>Gets or initializes the A12 weights file whose header-only vocabulary is imported first.</summary>
        public string A12FilePath { get; init; } = string.Empty;

        /// <summary>Gets or initializes the destination checkpoint store directory.</summary>
        public string StoreDirectory { get; init; } = string.Empty;

        /// <summary>Gets or initializes the working directory for the import manifest and measurement report.</summary>
        public string WorkingDirectory { get; init; } = string.Empty;

        /// <summary>Gets or initializes the number of parsed entries per checkpoint batch.</summary>
        public int BatchSize { get; init; } = 1_000;

        /// <summary>Gets or initializes an optional expected A12 SHA-256 for strict artifact verification.</summary>
        public string? ExpectedA12Sha256 { get; init; }

        /// <summary>Gets or initializes whether an existing store and manifest should be resumed.</summary>
        public bool Resume { get; init; }

        /// <summary>Gets or initializes whether the GCIDE to A12 cross-linker runs after the final checkpoint.</summary>
        public bool AutoCrossLink { get; init; } = true;

        /// <summary>Gets or initializes the peak-working-set limit, defaulting to 12 GiB.</summary>
        public long MemoryLimitBytes { get; init; } = 12L * 1024 * 1024 * 1024;
    }

    /// <summary>Measurements and manifest from a full GCIDE import.</summary>
    public sealed class GcideFullImportResult
    {
        /// <summary>Gets the aggregate corpus hash.</summary>
        public string CorpusSha256 { get; internal set; } = string.Empty;

        /// <summary>Gets the A12 payload hash.</summary>
        public string A12Sha256 { get; internal set; } = string.Empty;

        /// <summary>Gets whether the A12 hash matched a caller-supplied expectation.</summary>
        public bool A12ProvenanceVerified { get; internal set; }

        /// <summary>Gets the number of parsed corpus entries.</summary>
        public int ParsedEntryCount { get; internal set; }

        /// <summary>Gets the number of parsed headwords.</summary>
        public int ParsedHeadwordCount { get; internal set; }

        /// <summary>Gets the full import manifest.</summary>
        public GcideImportManifest? Manifest { get; internal set; }

        /// <summary>Gets the manifest path.</summary>
        public string ManifestPath { get; internal set; } = string.Empty;

        /// <summary>Gets the destination store path.</summary>
        public string StoreDirectory { get; internal set; } = string.Empty;

        /// <summary>Gets the peak working set during the run.</summary>
        public long PeakWorkingSetBytes { get; internal set; }

        /// <summary>Gets the peak working set before the GCIDE phase.</summary>
        public long A12PeakWorkingSetBytes { get; internal set; }

        /// <summary>Gets whether the peak stayed under the configured limit.</summary>
        public bool WithinMemoryLimit { get; internal set; }

        /// <summary>Gets the final store size in bytes.</summary>
        public long StoreBytes { get; internal set; }

        /// <summary>Gets total elapsed milliseconds.</summary>
        public long TotalMilliseconds { get; internal set; }

        /// <summary>Gets the number of unique GCIDE words in the reopened store.</summary>
        public int UniqueWordCount { get; internal set; }

        /// <summary>Gets the number of unique GCIDE sentences in the reopened store.</summary>
        public int UniqueSentenceCount { get; internal set; }

        /// <summary>Gets the number of unique GCIDE symbols in the reopened store.</summary>
        public int UniqueSymbolCount { get; internal set; }

        /// <summary>Gets the number of definitions verified across GCIDE usages.</summary>
        public long VerifiedDefinitionCount { get; internal set; }

        /// <summary>Gets the number of persisted GCIDE-to-A12 cross-links found in the reopened store.</summary>
        public int CrossLinkCount { get; internal set; }

        /// <summary>Gets whether the store reopened and passed checksum validation.</summary>
        public bool StoreReopened { get; internal set; }

        /// <summary>Gets whether all Step 6.6 relationship checks passed.</summary>
        public bool VerificationPassed { get; internal set; }
    }

    /// <summary>Measurements from a Step 8 GCIDE cluster-key backfill of an existing store.</summary>
    public sealed class GcideClusterBackfillResult
    {
        /// <summary>Gets the shared GCIDE sense identifier.</summary>
        public Guid SenseId { get; internal set; }

        /// <summary>Gets the number of trusted GCIDE words inspected.</summary>
        public int WordCount { get; internal set; }

        /// <summary>Gets the number of trusted GCIDE sentences inspected.</summary>
        public int SentenceCount { get; internal set; }

        /// <summary>Gets the number of node presentations updated.</summary>
        public int UpdatedNodeCount { get; internal set; }

        /// <summary>Gets the distinct word cluster keys assigned.</summary>
        public int WordClusterCount { get; internal set; }

        /// <summary>Gets the distinct sentence cluster keys assigned.</summary>
        public int SentenceClusterCount { get; internal set; }

        /// <summary>Gets the destination store size after flushing.</summary>
        public long StoreBytes { get; internal set; }

        /// <summary>Gets total elapsed milliseconds.</summary>
        public long TotalMilliseconds { get; internal set; }
    }

    /// <summary>Full Step 6.5 GCIDE import. The caller should set <c>DOTNET_GCConserveMemory=9</c> for the 12 GiB gate on this machine.</summary>
    public static class GcideFullImportFacade
    {
        private const int WorkingSetSampleIntervalMilliseconds = 20;

        /// <summary>Runs the full corpus import into a new or resumed checkpoint store.</summary>
        public static GcideFullImportResult Run(GcideFullImportOptions options, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.CorpusDirectory);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.A12FilePath);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.StoreDirectory);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.WorkingDirectory);
            if (options.BatchSize <= 0) throw new ArgumentOutOfRangeException(nameof(options.BatchSize));
            if (options.MemoryLimitBytes <= 0) throw new ArgumentOutOfRangeException(nameof(options.MemoryLimitBytes));

            string storePath = Path.GetFullPath(options.StoreDirectory);
            string workDirectory = Path.GetFullPath(options.WorkingDirectory);
            Directory.CreateDirectory(workDirectory);
            string manifestPath = Path.Combine(workDirectory, "gcide-full-import-manifest.json");
            bool hasStore = Directory.Exists(storePath);
            bool hasManifest = File.Exists(manifestPath);
            if (options.Resume && hasStore != hasManifest)
                throw new InvalidDataException("Resume requires both the full-import store and manifest.");
            if (!options.Resume && (hasStore || hasManifest))
                throw new IOException("The full-import store or manifest already exists; set Resume or choose fresh paths.");

            var result = new GcideFullImportResult
            {
                StoreDirectory = storePath,
                ManifestPath = manifestPath,
            };
            var totalTimer = Stopwatch.StartNew();
            cancellationToken.ThrowIfCancellationRequested();
            string corpusSha = GcideCorpusReader.ComputeCorpusSha256(options.CorpusDirectory);
            List<GcideParsedEntry> entries = GcideCorpusReader.ReadEntries(options.CorpusDirectory).ToList();
            result.CorpusSha256 = corpusSha;
            result.ParsedEntryCount = entries.Count;
            result.ParsedHeadwordCount = entries.Sum(entry => entry.Headwords.Count);

            (_, VocabData vocab, WeightSource source, _, string a12Sha) =
                WeightFile.ReadHeaderAndVocab(options.A12FilePath, options.ExpectedA12Sha256);
            result.A12Sha256 = a12Sha;
            result.A12ProvenanceVerified = !string.IsNullOrWhiteSpace(options.ExpectedA12Sha256);

            LRD_Core core = LRD_Core.Instance;
            core.InitializeCore();
            Process process = Process.GetCurrentProcess();
            long a12Peak = 0;
            if (!options.Resume)
            {
                using var a12Sampler = new WorkingSetSampler(process, WorkingSetSampleIntervalMilliseconds);
                _ = new A12VocabImporter(vocab, a12Sha, source.File).Import(core);
                a12Peak = a12Sampler.PeakBytes;
            }
            result.A12PeakWorkingSetBytes = a12Peak;

            using var sampler = new WorkingSetSampler(process, WorkingSetSampleIntervalMilliseconds);
            bool overLimit = false;
            var linker = new GcideA12CrossLinker(vocab, a12Sha, GcideImportPipeline.GetSharedSenseId(corpusSha), options.BatchSize);
            GcideImportManifest manifest = GcideImportPipeline.Run(
                core,
                entries,
                linker,
                corpusSha,
                manifestPath,
                options.BatchSize,
                options.Resume,
                cancellationToken,
                autoCrossLink: options.AutoCrossLink,
                stageObserver: (_, bytes) =>
                {
                    if (bytes > options.MemoryLimitBytes) overLimit = true;
                },
                storeDirectory: storePath);
            result.Manifest = manifest;
            result.PeakWorkingSetBytes = Math.Max(sampler.PeakBytes, a12Peak);
            result.WithinMemoryLimit = !overLimit && result.PeakWorkingSetBytes <= options.MemoryLimitBytes;
            result.StoreBytes = DirectorySize(storePath);
            Verify(core, manifest, storePath, result);
            totalTimer.Stop();
            result.TotalMilliseconds = totalTimer.ElapsedMilliseconds;
            WriteReportAtomically(Path.Combine(workDirectory, "step-6.5-full-import.json"), result, options);
            if (!result.WithinMemoryLimit)
                throw new InsufficientMemoryException(
                    $"Full GCIDE import peak {result.PeakWorkingSetBytes} bytes exceeds the {options.MemoryLimitBytes}-byte limit; store is resumable.");
            return result;
        }

        /// <summary>
        /// Backfills Step 8 GCIDE POS/initial cluster keys into an existing full-import store. The store is materialized,
        /// updated, flushed atomically, and left closed for the caller to reopen.
        /// </summary>
        /// <param name="storeDirectory">Existing full-import checkpoint store directory.</param>
        /// <param name="workingDirectory">Directory containing <c>gcide-full-import-manifest.json</c>.</param>
        /// <param name="cancellationToken">Cancellation token checked between trusted foundations.</param>
        /// <returns>Backfill counts and timing.</returns>
        public static GcideClusterBackfillResult BackfillClusterKeys(
            string storeDirectory,
            string workingDirectory,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(storeDirectory);
            ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
            string storePath = Path.GetFullPath(storeDirectory);
            string manifestPath = Path.Combine(Path.GetFullPath(workingDirectory), "gcide-full-import-manifest.json");
            if (!Directory.Exists(storePath)) throw new DirectoryNotFoundException(storePath);
            if (!File.Exists(manifestPath)) throw new FileNotFoundException("Full-import manifest not found.", manifestPath);
            GcideImportManifest manifest = JsonSerializer.Deserialize<GcideImportManifest>(
                File.ReadAllText(manifestPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ??
                throw new InvalidDataException("The full-import manifest is empty.");
            var watch = Stopwatch.StartNew();
            PartitionedBinaryStore? source = null;
            string tempPath = storePath + ".cluster-backfill-" + Guid.NewGuid().ToString("N");
            try
            {
                source = PartitionedBinaryStore.Open(storePath, maxCachedRecordsPerPartition: 512);
                var symbolChars = new Dictionary<Guid, char>();
                foreach (DiskRecord record in source.ReadAll(DiskPartition.Symbols))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    SymbolBox symbol = FoundationBinarySerializer.DeserializeSymbol(record.Payload, source.IsLegacyFormat);
                    symbolChars[record.Key] = symbol.GetSymbolChar();
                }

                var wordTexts = new Dictionary<Guid, string>();
                var wordKeys = new Dictionary<Guid, string>();
                foreach (DiskRecord record in source.ReadAll(DiskPartition.Words))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    WordBox word = FoundationBinarySerializer.DeserializeWord(record.Payload);
                    if (word.GetSenseID() != manifest.SharedSenseId) continue;
                    if (word.GetPartOfSpeech() is PartOfSpeech partOfSpeech)
                        wordKeys[record.Key] = GcideImportPipeline.GetWordClusterKey(partOfSpeech);
                    List<Guid>? symbolIds = word.GetSymbols();
                    if (symbolIds is null) continue;
                    var text = new StringBuilder(symbolIds.Count);
                    foreach (Guid symbolId in symbolIds)
                        if (symbolChars.TryGetValue(symbolId, out char character)) text.Append(character);
                    wordTexts[record.Key] = text.ToString();
                }

                var sentenceKeys = new Dictionary<Guid, string>();
                foreach (DiskRecord record in source.ReadAll(DiskPartition.Sentences))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    SentenceBox sentence = FoundationBinarySerializer.DeserializeSentence(record.Payload);
                    if (sentence.GetSenseID() != manifest.SharedSenseId) continue;
                    List<Guid>? sentenceWords = sentence.GetWords();
                    string firstWord = sentenceWords is { Count: > 0 } && wordTexts.TryGetValue(sentenceWords[0], out string? text)
                        ? text
                        : string.Empty;
                    sentenceKeys[record.Key] = GcideImportPipeline.GetSentenceClusterKey(firstWord);
                }

                var nodeKeys = new Dictionary<Guid, string>(wordKeys.Count + sentenceKeys.Count);
                foreach (DiskRecord record in source.ReadAll(DiskPartition.Nodes))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Node node = FoundationBinarySerializer.DeserializeNode(record.Payload, readOnly: false);
                    string? clusterKey = node.GetTargetKind() switch
                    {
                        NodeTargetKind.Word => wordKeys.GetValueOrDefault(node.GetTargetID()),
                        NodeTargetKind.Sentence => sentenceKeys.GetValueOrDefault(node.GetTargetID()),
                        _ => null,
                    };
                    if (clusterKey is not null) nodeKeys[node.GetNodeID()] = clusterKey;
                }

                var partitions = new Dictionary<DiskPartition, IEnumerable<DiskRecord>>();
                foreach (DiskPartition partition in Enum.GetValues<DiskPartition>())
                {
                    partitions[partition] = partition == DiskPartition.NodePresentations
                        ? RewriteNodePresentations(source, nodeKeys, cancellationToken)
                        : source.ReadAll(partition);
                }
                using (PartitionedBinaryStore target = PartitionedBinaryStore.Create(tempPath, partitions))
                {
                    target.Validate();
                }
                CopyNonStoreFiles(storePath, tempPath);
                source.Dispose();
                source = null;
                ReplaceStoreDirectory(tempPath, storePath);
                watch.Stop();
                return new GcideClusterBackfillResult
                {
                    SenseId = manifest.SharedSenseId,
                    WordCount = wordKeys.Count,
                    SentenceCount = sentenceKeys.Count,
                    UpdatedNodeCount = nodeKeys.Count,
                    WordClusterCount = wordKeys.Values.Distinct(StringComparer.Ordinal).Count(),
                    SentenceClusterCount = sentenceKeys.Values.Distinct(StringComparer.Ordinal).Count(),
                    StoreBytes = DirectorySize(storePath),
                    TotalMilliseconds = watch.ElapsedMilliseconds,
                };
            }
            finally
            {
                source?.Dispose();
                if (Directory.Exists(tempPath)) Directory.Delete(tempPath, recursive: true);
            }
        }

        private static IEnumerable<DiskRecord> RewriteNodePresentations(
            PartitionedBinaryStore store,
            IReadOnlyDictionary<Guid, string> nodeKeys,
            CancellationToken cancellationToken)
        {
            foreach (DiskRecord record in store.ReadAll(DiskPartition.NodePresentations))
            {
                cancellationToken.ThrowIfCancellationRequested();
                (UInt128 presentationId, NodeRepresentation representation) =
                    FoundationBinarySerializer.DeserializeNodeRepresentation(record.Payload);
                if (nodeKeys.TryGetValue(representation.GetNodeID(), out string? clusterKey))
                    representation.SetClusterKey(clusterKey);
                yield return new DiskRecord(record.Key,
                    FoundationBinarySerializer.SerializeNodeRepresentation(presentationId, representation));
            }
        }

        private static void CopyNonStoreFiles(string sourceDirectory, string targetDirectory)
        {
            foreach (string file in Directory.EnumerateFiles(sourceDirectory))
            {
                string extension = Path.GetExtension(file);
                if (extension is ".lrdidx" or ".lrdpart" or ".lrdmeta") continue;
                File.Copy(file, Path.Combine(targetDirectory, Path.GetFileName(file)), overwrite: true);
            }
        }

        private static void ReplaceStoreDirectory(string sourceDirectory, string targetDirectory)
        {
            string backup = targetDirectory + ".previous-" + Guid.NewGuid().ToString("N");
            Directory.Move(targetDirectory, backup);
            try
            {
                Directory.Move(sourceDirectory, targetDirectory);
                Directory.Delete(backup, recursive: true);
            }
            catch
            {
                if (Directory.Exists(targetDirectory)) Directory.Delete(targetDirectory, recursive: true);
                if (Directory.Exists(backup)) Directory.Move(backup, targetDirectory);
                throw;
            }
        }

        /// <summary>Opens an already-written full-import store in disk-paged mode and verifies it without materializing all boxes.</summary>
        public static GcideFullImportResult VerifyStore(GcideFullImportOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.StoreDirectory);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.WorkingDirectory);
            string storePath = Path.GetFullPath(options.StoreDirectory);
            string manifestPath = Path.Combine(Path.GetFullPath(options.WorkingDirectory), "gcide-full-import-manifest.json");
            if (!Directory.Exists(storePath)) throw new DirectoryNotFoundException(storePath);
            if (!File.Exists(manifestPath)) throw new FileNotFoundException("Full-import manifest not found.", manifestPath);
            GcideImportManifest manifest = JsonSerializer.Deserialize<GcideImportManifest>(
                File.ReadAllText(manifestPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ??
                throw new InvalidDataException("The full-import manifest is empty.");
            var result = new GcideFullImportResult
            {
                CorpusSha256 = manifest.GcideSourceSha256,
                A12Sha256 = manifest.A12SourceSha256,
                Manifest = manifest,
                ManifestPath = manifestPath,
                StoreDirectory = storePath,
            };
            LRD_Core core = LRD_Core.Instance;
            core.InitializeCore();
            core.OpenDiskStore(storePath, maxCachedRecordsPerPartition: 1024);
            result.StoreBytes = DirectorySize(storePath);
            var watch = Stopwatch.StartNew();
            Verify(core, manifest, storePath, result);
            watch.Stop();
            result.TotalMilliseconds = watch.ElapsedMilliseconds;
            result.PeakWorkingSetBytes = Process.GetCurrentProcess().WorkingSet64;
            result.WithinMemoryLimit = result.PeakWorkingSetBytes <= options.MemoryLimitBytes;
            result.ParsedEntryCount = manifest.ParsedEntryCount;
            result.ParsedHeadwordCount = manifest.ParsedHeadwordCount;
            return result;
        }

        private static void Verify(LRD_Core core, GcideImportManifest manifest, string storePath, GcideFullImportResult result)
        {
            ArgumentNullException.ThrowIfNull(core);
            ArgumentNullException.ThrowIfNull(manifest);
            using (PartitionedBinaryStore reopened = PartitionedBinaryStore.Open(storePath))
            {
                reopened.Validate();
            }
            result.StoreReopened = true;
            if (core.GetTrustedSenseBox(manifest.SharedSenseId) is null)
                throw new InvalidDataException("The shared GCIDE sense is missing after import.");

            List<Guid> words = core.GetTrustedWordsBySenseID(manifest.SharedSenseId);
            List<Guid> sentences = core.GetTrustedSentencesBySenseID(manifest.SharedSenseId);
            List<Guid> symbols = core.GetTrustedSymbolsBySenseID(manifest.SharedSenseId);
            result.UniqueWordCount = words.Count;
            result.UniqueSentenceCount = sentences.Count;
            result.UniqueSymbolCount = symbols.Count;
            if (words.Count != manifest.TrustedWordCount)
                throw new InvalidDataException($"GCIDE word count {words.Count} does not match manifest {manifest.TrustedWordCount}.");
            if (sentences.Count != manifest.TrustedSentenceCount)
                throw new InvalidDataException($"GCIDE sentence count {sentences.Count} does not match manifest {manifest.TrustedSentenceCount}.");

            foreach (Guid wordId in words)
            {
                WordBox word = core.GetTrustedWordBox(wordId) ??
                    throw new InvalidDataException($"Trusted GCIDE word {wordId} is missing.");
                Guid? usageId = word.GetUsageID();
                if (usageId is null || core.GetTrustedUsageBox(usageId.Value) is null)
                    throw new InvalidDataException($"GCIDE word {wordId} has no trusted usage.");
                List<Guid>? wordSymbols = word.GetSymbols();
                if (wordSymbols is null || wordSymbols.Count == 0)
                    throw new InvalidDataException($"GCIDE word {wordId} has no symbols.");
                foreach (Guid symbolId in wordSymbols)
                    if (core.GetTrustedSymbolBox(symbolId) is null)
                        throw new InvalidDataException($"GCIDE word {wordId} references untrusted symbol {symbolId}.");
                if (word.GetPartOfSpeech() is null or PartOfSpeech.Unknown)
                    throw new InvalidDataException($"GCIDE word {wordId} has no mapped part of speech.");
                Node? wordNode = core.GetTrustedNodeByTarget(NodeTargetKind.Word, wordId);
                NodeRepresentation? wordRepresentation = wordNode is null ? null : core.GetNodeRepresentationByNodeId(wordNode.GetNodeID());
                string expectedWordCluster = GcideImportPipeline.GetWordClusterKey(word.GetPartOfSpeech()!.Value);
                if (wordRepresentation?.GetClusterKey() != expectedWordCluster)
                    throw new InvalidDataException($"GCIDE word {wordId} has cluster key '{wordRepresentation?.GetClusterKey()}' instead of '{expectedWordCluster}'.");
            }

            foreach (Guid sentenceId in sentences)
            {
                SentenceBox sentence = core.GetTrustedSentenceBox(sentenceId) ??
                    throw new InvalidDataException($"Trusted GCIDE sentence {sentenceId} is missing.");
                List<Guid>? sentenceWords = sentence.GetWords();
                if (sentenceWords is null || sentenceWords.Count == 0)
                    throw new InvalidDataException($"GCIDE sentence {sentenceId} has no words.");
                foreach (Guid wordId in sentenceWords)
                    if (core.GetTrustedWordBox(wordId) is null)
                        throw new InvalidDataException($"GCIDE sentence {sentenceId} references untrusted word {wordId}.");
                Node? sentenceNode = core.GetTrustedNodeByTarget(NodeTargetKind.Sentence, sentenceId);
                NodeRepresentation? sentenceRepresentation = sentenceNode is null ? null : core.GetNodeRepresentationByNodeId(sentenceNode.GetNodeID());
                string expectedSentenceCluster = GcideImportPipeline.GetSentenceClusterKey(core.GetTextFromSentenceID(sentenceId));
                if (sentenceRepresentation?.GetClusterKey() != expectedSentenceCluster)
                    throw new InvalidDataException($"GCIDE sentence {sentenceId} has cluster key '{sentenceRepresentation?.GetClusterKey()}' instead of '{expectedSentenceCluster}'.");
            }

            long definitions = 0;
            foreach (Guid usageId in core.GetTrustedUsageIds())
            {
                UsageBox usage = core.GetTrustedUsageBox(usageId) ??
                    throw new InvalidDataException($"Trusted usage {usageId} is missing.");
                foreach (string definition in usage.GetDefinitions())
                {
                    int bytes = System.Text.Encoding.UTF8.GetByteCount(definition);
                    if (bytes > UsageBox.MaximumDefinitionBytes)
                        throw new InvalidDataException($"GCIDE definition {usageId} is {bytes} bytes; the limit is {UsageBox.MaximumDefinitionBytes}.");
                    if (definition.Contains("<--", StringComparison.Ordinal) ||
                        definition.Contains("<def", StringComparison.OrdinalIgnoreCase) ||
                        definition.Contains("</def", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"GCIDE definition {usageId} contains raw markup.");
                    definitions++;
                }
            }
            result.VerifiedDefinitionCount = definitions;
            if (definitions != manifest.StoredDefinitionCount)
                throw new InvalidDataException($"GCIDE definition count {definitions} does not match manifest {manifest.StoredDefinitionCount}.");

            // The cross-link pass runs after the last batch checkpoint, so a store without its links is a
            // silently lost final pass. Only checked when the manifest says the pass was requested.
            if (manifest.CrossLinkApplied)
            {
                int crossLinks = 0;
                foreach (NodeLink link in core.GetAllTrustedLinks(
                             relationFilter: NodeRelationType.Synonym, originFilter: NodeLinkOrigin.Import))
                {
                    if (link.Label is null) continue;
                    if (link.Label.StartsWith("lexicon_match:", StringComparison.Ordinal) ||
                        link.Label.StartsWith("tokenizes_to:", StringComparison.Ordinal))
                    {
                        crossLinks++;
                    }
                }
                result.CrossLinkCount = crossLinks;
                if (crossLinks == 0)
                {
                    throw new InvalidDataException(
                        "The store has no GCIDE-to-A12 cross-links although the manifest records the cross-link pass; " +
                        "the final cross-link write was not persisted.");
                }
            }

            var random = new Random(42);
            for (int i = 0; i < 100 && words.Count > 0; i++)
            {
                Guid wordId = words[random.Next(words.Count)];
                string text = core.GetTextFromWordID(wordId);
                if (string.IsNullOrWhiteSpace(text))
                    throw new InvalidDataException($"Sampled GCIDE word {wordId} has no text.");
            }
            result.VerificationPassed = true;
        }

        private static void WriteReportAtomically(string path, GcideFullImportResult result, GcideFullImportOptions options)
        {
            string temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                var report = new
                {
                    result.CorpusSha256,
                    result.A12Sha256,
                    result.A12ProvenanceVerified,
                    result.ParsedEntryCount,
                    result.ParsedHeadwordCount,
                    result.PeakWorkingSetBytes,
                    result.A12PeakWorkingSetBytes,
                    result.WithinMemoryLimit,
                    result.StoreBytes,
                    result.UniqueWordCount,
                    result.UniqueSentenceCount,
                    result.UniqueSymbolCount,
                    result.VerifiedDefinitionCount,
                    result.StoreReopened,
                    result.VerificationPassed,
                    result.TotalMilliseconds,
                    MemoryLimitBytes = options.MemoryLimitBytes,
                    options.BatchSize,
                    options.Resume,
                    options.AutoCrossLink,
                    result.StoreDirectory,
                    result.ManifestPath,
                };
                File.WriteAllText(temp, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private static long DirectorySize(string directory)
        {
            if (!Directory.Exists(directory)) return 0;
            long total = 0;
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                total = checked(total + new FileInfo(file).Length);
            return total;
        }

        private sealed class WorkingSetSampler : IDisposable
        {
            private readonly Process process;
            private readonly Timer timer;
            private long peakBytes;
            private int disposed;

            public WorkingSetSampler(Process process, int intervalMilliseconds)
            {
                this.process = process;
                process.Refresh();
                peakBytes = process.WorkingSet64;
                timer = new Timer(Sample, null, intervalMilliseconds, intervalMilliseconds);
            }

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
                }
            }
        }
    }
}
