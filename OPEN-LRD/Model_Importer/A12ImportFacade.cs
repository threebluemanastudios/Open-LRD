using System;
using System.IO;
using System.Threading;
using OPEN_LRD.Foundations;
using OPEN_LRD.Gcide_Importer;

namespace OPEN_LRD.Model_Importer
{
    /// <summary>Result of importing an <c>.a12</c> vocabulary and optionally cross-linking GCIDE.</summary>
    public sealed class A12VocabularyImportOutcome
    {
        /// <summary>Creates an outcome.</summary>
        /// <param name="vocabulary">Vocabulary and BPE-merge import counts.</param>
        /// <param name="crossLink">GCIDE cross-link counts, or null when no GCIDE words were present or the pass was skipped.</param>
        public A12VocabularyImportOutcome(A12VocabImportResult vocabulary, GcideA12CrossLinkResult? crossLink)
        {
            Vocabulary = vocabulary;
            CrossLink = crossLink;
        }

        /// <summary>Vocabulary and BPE-merge import counts.</summary>
        public A12VocabImportResult Vocabulary { get; }

        /// <summary>GCIDE cross-link counts, or null when the pass was skipped.</summary>
        public GcideA12CrossLinkResult? CrossLink { get; }
    }

    /// <summary>
    /// Public entry point for the Step 7.2/7.3 CLI and host triggers. Opens (or initializes) the store in
    /// <c>LRD_Core.Instance</c>, imports the <c>.a12</c> vocabulary and BPE merges, optionally cross-links any GCIDE
    /// words already present, and writes the checkpoint back to the store directory.
    /// </summary>
    public static class A12ImportFacade
    {
        /// <summary>
        /// Imports the vocabulary and merges into the store, then optionally chains the GCIDE lexical cross-linker.
        /// </summary>
        /// <param name="storeDirectory">Checkpoint directory to open/initialize and save. Created when missing.</param>
        /// <param name="a12Path">Path to the weight file whose header vocabulary is imported.</param>
        /// <param name="progress">Optional vocabulary-import progress sink.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <param name="expectedSha256">Optional expected payload SHA-256 of the weight file.</param>
        /// <param name="crossLinkGcide">When true and GCIDE words are present, run the lexical cross-linker.</param>
        /// <param name="gcideSourceSha256">Optional GCIDE corpus hash used to derive the shared GCIDE sense.</param>
        /// <returns>Vocabulary counts and optional cross-link counts.</returns>
        public static A12VocabularyImportOutcome ImportVocabulary(
            string storeDirectory,
            string a12Path,
            IProgress<A12VocabImportProgress>? progress = null,
            CancellationToken cancellationToken = default,
            string? expectedSha256 = null,
            bool crossLinkGcide = true,
            string? gcideSourceSha256 = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(storeDirectory);
            ArgumentException.ThrowIfNullOrWhiteSpace(a12Path);
            Directory.CreateDirectory(storeDirectory);

            LRD_Core core = LRD_Core.Instance;
            OpenOrInitialize(core, storeDirectory);
            A12VocabImporter importer = A12VocabImporter.FromFile(a12Path, expectedSha256);
            A12VocabImportResult imported = importer.Import(core, progress, cancellationToken);

            GcideA12CrossLinkResult? crossLink = null;
            if (crossLinkGcide)
            {
                Guid? sense = gcideSourceSha256 is null
                    ? GcideA12CrossLinker.TryFindGcideSenseId(core)
                    : GcideImportPipeline.GetSharedSenseId(gcideSourceSha256);
                if (sense is Guid gcideSenseId)
                {
                    GcideA12CrossLinker linker = GcideA12CrossLinker.FromFile(
                        a12Path, gcideSenseId, expectedSha256, imported.TokenWordIds);
                    crossLink = linker.CrossLink(core, cancellationToken: cancellationToken);
                }
            }

            core.StreamTrustedDictionariesToDisk(storeDirectory);
            return new A12VocabularyImportOutcome(imported, crossLink);
        }

        /// <summary>Opens an existing checkpoint or initializes a fresh in-memory core.</summary>
        /// <param name="core">Singleton core.</param>
        /// <param name="storeDirectory">Checkpoint directory.</param>
        internal static void OpenOrInitialize(LRD_Core core, string storeDirectory)
        {
            ArgumentNullException.ThrowIfNull(core);
            ArgumentException.ThrowIfNullOrWhiteSpace(storeDirectory);
            core.ResetCore();
            if (File.Exists(Path.Combine(storeDirectory, "manifest.lrdmeta")))
            {
                core.OpenDiskStore(storeDirectory);
                core.MaterializeDiskStore();
            }
            else
            {
                core.InitializeCore();
            }
        }
    }
}
