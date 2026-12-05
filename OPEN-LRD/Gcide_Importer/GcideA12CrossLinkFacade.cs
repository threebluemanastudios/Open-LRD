using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Gcide_Importer
{
    /// <summary>Public entry point for the Step 7.3 GCIDE ↔ <c>.a12</c> cross-link trigger.</summary>
    public static class GcideA12CrossLinkFacade
    {
        /// <summary>
        /// Cross-links the trusted GCIDE words already in <c>LRD_Core.Instance</c> to an <c>.a12</c> vocabulary.
        /// When no GCIDE sense is supplied, the first GCIDE source in the store is used.
        /// </summary>
        /// <param name="a12Path">Path to the weight file whose vocabulary is linked.</param>
        /// <param name="gcideSenseId">Optional GCIDE sense id. When null, the store is scanned for a GCIDE source.</param>
        /// <param name="expectedSha256">Optional expected payload SHA-256 of the weight file.</param>
        /// <param name="tokenWordIds">Optional token-id to trusted-word-id map from a vocabulary import.</param>
        /// <param name="progress">Optional progress sink.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Cross-link counts, or a zero-result when no GCIDE words are present.</returns>
        public static GcideA12CrossLinkResult CrossLink(
            string a12Path,
            Guid? gcideSenseId = null,
            string? expectedSha256 = null,
            IReadOnlyDictionary<int, Guid>? tokenWordIds = null,
            IProgress<GcideA12CrossLinkProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(a12Path);
            LRD_Core core = LRD_Core.Instance;
            Guid? sense = gcideSenseId ?? GcideA12CrossLinker.TryFindGcideSenseId(core);
            if (sense is not Guid resolved)
            {
                (_, _, _, _, string fileSha256) = WeightFile.ReadHeaderAndVocab(a12Path, expectedSha256);
                return new GcideA12CrossLinkResult(fileSha256, Guid.Empty, 0, 0, 0, 0, 0, 0, 0);
            }
            GcideA12CrossLinker linker = GcideA12CrossLinker.FromFile(
                a12Path, resolved, expectedSha256, tokenWordIds);
            return linker.CrossLink(core, progress, cancellationToken);
        }

        /// <summary>
        /// Opens or initializes the given checkpoint, cross-links GCIDE words to the <c>.a12</c> vocabulary, and saves
        /// the result. This is the CLI/UI trigger used by the Step 7.3 command.
        /// </summary>
        /// <param name="storeDirectory">Checkpoint directory to open and save.</param>
        /// <param name="a12Path">Path to the weight file whose vocabulary is linked.</param>
        /// <param name="gcideSenseId">Optional GCIDE sense id; when null, the store is scanned for a GCIDE source.</param>
        /// <param name="expectedSha256">Optional expected payload SHA-256 of the weight file.</param>
        /// <param name="tokenWordIds">Optional token-id to trusted-word-id map from a vocabulary import.</param>
        /// <param name="progress">Optional progress sink.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Cross-link counts.</returns>
        public static GcideA12CrossLinkResult CrossLinkStore(
            string storeDirectory,
            string a12Path,
            Guid? gcideSenseId = null,
            string? expectedSha256 = null,
            IReadOnlyDictionary<int, Guid>? tokenWordIds = null,
            IProgress<GcideA12CrossLinkProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(storeDirectory);
            ArgumentException.ThrowIfNullOrWhiteSpace(a12Path);
            Directory.CreateDirectory(storeDirectory);
            LRD_Core core = LRD_Core.Instance;
            A12ImportFacade.OpenOrInitialize(core, storeDirectory);
            GcideA12CrossLinkResult result = CrossLink(a12Path, gcideSenseId, expectedSha256, tokenWordIds, progress, cancellationToken);
            core.StreamTrustedDictionariesToDisk(storeDirectory);
            return result;
        }
    }
}
