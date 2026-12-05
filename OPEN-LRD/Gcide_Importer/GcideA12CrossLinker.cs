using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using OPEN_LRD.Foundations;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Gcide_Importer
{
    /// <summary>Identifies the phase of a deterministic GCIDE to <c>.a12</c> cross-linking pass.</summary>
    public enum GcideA12CrossLinkPhase
    {
        /// <summary>Decoded token surfaces are being indexed into exact and lowercase lookups.</summary>
        Indexing,
        /// <summary>Exact and case/leading-space variant lexical matches are being wired.</summary>
        LexicalLinks,
        /// <summary>Unmatched single-word headwords are being encoded and wired to their constituent tokens.</summary>
        SubwordLinks
    }

    /// <summary>Reports progress for a GCIDE to <c>.a12</c> cross-linking pass.</summary>
    public sealed class GcideA12CrossLinkProgress
    {
        /// <summary>Creates a progress report.</summary>
        /// <param name="phase">Current cross-linking phase.</param>
        /// <param name="completed">Items finished in the current phase.</param>
        /// <param name="total">Total items in the current phase, or 0 when unknown.</param>
        public GcideA12CrossLinkProgress(GcideA12CrossLinkPhase phase, int completed, int total)
        {
            Phase = phase;
            Completed = completed;
            Total = total;
        }

        /// <summary>Current cross-linking phase.</summary>
        public GcideA12CrossLinkPhase Phase { get; }

        /// <summary>Items finished in the current phase.</summary>
        public int Completed { get; }

        /// <summary>Total items in the current phase, or 0 when unknown.</summary>
        public int Total { get; }
    }

    /// <summary>Result of cross-linking GCIDE trusted words to an <c>.a12</c> vocabulary.</summary>
    public sealed class GcideA12CrossLinkResult
    {
        /// <summary>Creates a cross-linking result.</summary>
        /// <param name="fileSha256">Normalized lowercase SHA-256 of the source weight file.</param>
        /// <param name="gcideSenseId">Shared trusted GCIDE sense id.</param>
        /// <param name="gcideWordCount">Number of trusted GCIDE words inspected.</param>
        /// <param name="indexedTokenCount">Number of vocabulary tokens encoded into the surface lookups.</param>
        /// <param name="exactMatches">Number of exact <c>lexicon_match:exact</c> assertions newly added.</param>
        /// <param name="variantMatches">Number of variant <c>lexicon_match:variant</c> assertions newly added.</param>
        /// <param name="subwordHeadwordCount">Number of unmatched single-word headwords that were encoded.</param>
        /// <param name="subwordLinks">Number of constituent-token <c>tokenizes_to:</c> links newly added.</param>
        /// <param name="skippedLinks">Number of links already present or whose endpoints could not be resolved.</param>
        public GcideA12CrossLinkResult(
            string fileSha256,
            Guid gcideSenseId,
            int gcideWordCount,
            int indexedTokenCount,
            int exactMatches,
            int variantMatches,
            int subwordHeadwordCount,
            int subwordLinks,
            int skippedLinks)
        {
            FileSha256 = fileSha256;
            GcideSenseId = gcideSenseId;
            GcideWordCount = gcideWordCount;
            IndexedTokenCount = indexedTokenCount;
            ExactMatches = exactMatches;
            VariantMatches = variantMatches;
            SubwordHeadwordCount = subwordHeadwordCount;
            SubwordLinks = subwordLinks;
            SkippedLinks = skippedLinks;
        }

        /// <summary>Normalized lowercase SHA-256 of the source weight file.</summary>
        public string FileSha256 { get; }

        /// <summary>Shared trusted GCIDE sense id.</summary>
        public Guid GcideSenseId { get; }

        /// <summary>Number of trusted GCIDE words inspected.</summary>
        public int GcideWordCount { get; }

        /// <summary>Number of vocabulary tokens encoded into the surface lookups.</summary>
        public int IndexedTokenCount { get; }

        /// <summary>Number of exact <c>lexicon_match:exact</c> assertions newly added.</summary>
        public int ExactMatches { get; }

        /// <summary>Number of variant <c>lexicon_match:variant</c> assertions newly added.</summary>
        public int VariantMatches { get; }

        /// <summary>Number of unmatched single-word headwords that were encoded.</summary>
        public int SubwordHeadwordCount { get; }

        /// <summary>Number of constituent-token <c>tokenizes_to:</c> links newly added.</summary>
        public int SubwordLinks { get; }

        /// <summary>Number of links already present or whose endpoints could not be resolved.</summary>
        public int SkippedLinks { get; }

        /// <summary>True when every lexical and subword link was already present before this run.</summary>
        public bool WasAlreadyImported => ExactMatches == 0 && VariantMatches == 0 && SubwordLinks == 0;
    }

    /// <summary>Non-mutating summary of GCIDE headword overlap with a decoded <c>.a12</c> vocabulary.</summary>
    public sealed class GcideA12OverlapReport
    {
        /// <summary>Creates a vocabulary-overlap report.</summary>
        public GcideA12OverlapReport(
            string a12FileSha256,
            int headwordCount,
            int emptyHeadwordCount,
            int indexedTokenCount,
            int exactTokenMatches,
            int variantTokenMatches,
            int unmatchedSingleWordHeadwords,
            int multiSubwordHeadwords,
            int multiWordHeadwords)
        {
            A12FileSha256 = a12FileSha256;
            HeadwordCount = headwordCount;
            EmptyHeadwordCount = emptyHeadwordCount;
            IndexedTokenCount = indexedTokenCount;
            ExactTokenMatches = exactTokenMatches;
            VariantTokenMatches = variantTokenMatches;
            UnmatchedSingleWordHeadwords = unmatchedSingleWordHeadwords;
            MultiSubwordHeadwords = multiSubwordHeadwords;
            MultiWordHeadwords = multiWordHeadwords;
        }

        /// <summary>Normalized SHA-256 of the A12 vocabulary source used to build the overlap index.</summary>
        public string A12FileSha256 { get; }

        /// <summary>Number of input headword records, including empty records.</summary>
        public int HeadwordCount { get; }

        /// <summary>Number of empty or whitespace-only headword records.</summary>
        public int EmptyHeadwordCount { get; }

        /// <summary>Number of usable decoded vocabulary token surfaces indexed.</summary>
        public int IndexedTokenCount { get; }

        /// <summary>Number of headwords with an exact decoded single-token surface match.</summary>
        public int ExactTokenMatches { get; }

        /// <summary>Number of headwords with a case-only or leading-space token variant match.</summary>
        public int VariantTokenMatches { get; }

        /// <summary>Number of unmatched, non-empty single-word headwords submitted for byte-level encoding.</summary>
        public int UnmatchedSingleWordHeadwords { get; }

        /// <summary>Number of unmatched single-word headwords that encode to more than one token.</summary>
        public int MultiSubwordHeadwords { get; }

        /// <summary>Number of non-empty headwords containing a literal space; these are not single-token matches.</summary>
        public int MultiWordHeadwords { get; }
    }

    /// <summary>
    /// Deterministically cross-links trusted GCIDE words to <c>.a12</c> model vocabulary tokens. Exact decoded
    /// surface matches become <see cref="NodeRelationType.Synonym"/> assertions with weight <c>1.0</c>; case-only or
    /// leading-space variants become <c>0.95</c> synonyms; unmatched single-word headwords are encoded with
    /// <see cref="ByteLevelTokenizer"/> and each constituent token gets a <see cref="NodeRelationType.PartOf"/> link
    /// labelled <c>tokenizes_to:&lt;index&gt;</c> with weight <c>1 / subwordCount</c>.
    /// </summary>
    /// <remarks>
    /// Tokens are indexed once into exact and lowercase dictionaries, so each headword is an O(1) lookup rather than a
    /// full scan. Assertion identifiers come from <see cref="NodeLinkProvenance.CreateForLink"/> with
    /// <see cref="NodeLinkOrigin.Import"/> and a fixed <see cref="DateTimeOffset.UnixEpoch"/> assertion time, so a
    /// second pass is idempotent and a saved store keeps the same links.
    /// </remarks>
    internal sealed class GcideA12CrossLinker
    {
        /// <summary>Default number of items processed between progress reports and cancellation checks.</summary>
        public const int DefaultBatchSize = 25_000;

        private const string ExactLabel = "lexicon_match:exact";
        private const string VariantLabel = "lexicon_match:variant";
        private const string TokenizesPrefix = "tokenizes_to:";
        private const string Author = "GcideA12CrossLinker";

        private readonly VocabData vocab;
        private readonly ByteLevelTokenizer tokenizer;
        private readonly string fileSha256;
        private readonly Guid gcideSenseId;
        private readonly int batchSize;
        private readonly IReadOnlyDictionary<int, Guid>? tokenWordIds;

        /// <summary>Creates a cross-linker for an <c>.a12</c> vocabulary that has already been read from a file.</summary>
        /// <param name="vocab">Vocabulary and ordered BPE merges used to index and encode token surfaces.</param>
        /// <param name="fileSha256">SHA-256 of the source weight file, in either case.</param>
        /// <param name="gcideSenseId">Shared trusted sense id used by every GCIDE word.</param>
        /// <param name="batchSize">Items processed between progress reports and cancellation checks.</param>
        /// <param name="tokenWordIds">
        /// Optional token id to trusted word id map, for example <see cref="A12VocabImportResult.TokenWordIds"/>.
        /// When omitted, token words are resolved from the deterministic <c>.a12</c> identifier scheme.
        /// </param>
        public GcideA12CrossLinker(
            VocabData vocab,
            string fileSha256,
            Guid gcideSenseId,
            int batchSize = DefaultBatchSize,
            IReadOnlyDictionary<int, Guid>? tokenWordIds = null)
        {
            this.vocab = vocab ?? throw new ArgumentNullException(nameof(vocab));
            this.fileSha256 = A12DeterministicIds.NormalizeSha256(fileSha256);
            if (gcideSenseId == Guid.Empty)
            {
                throw new ArgumentException("The GCIDE sense id cannot be Guid.Empty.", nameof(gcideSenseId));
            }
            if (batchSize <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(batchSize), "The batch size must be positive.");
            }

            this.gcideSenseId = gcideSenseId;
            this.batchSize = batchSize;
            this.tokenWordIds = tokenWordIds;
            tokenizer = new ByteLevelTokenizer(vocab);
        }

        /// <summary>Creates a cross-linker by reading only the header and vocabulary of an <c>.a12</c> weight file.</summary>
        /// <param name="path">Path to the weight file.</param>
        /// <param name="gcideSenseId">Shared trusted sense id used by every GCIDE word.</param>
        /// <param name="expectedSha256">Optional expected SHA-256 of the file content before the trailer.</param>
        /// <param name="tokenWordIds">
        /// Optional token id to trusted word id map. When omitted, token words are resolved deterministically.
        /// </param>
        /// <returns>A cross-linker ready to run against a core.</returns>
        public static GcideA12CrossLinker FromFile(
            string path,
            Guid gcideSenseId,
            string? expectedSha256 = null,
            IReadOnlyDictionary<int, Guid>? tokenWordIds = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            (_, VocabData vocab, _, _, string fileSha256) = WeightFile.ReadHeaderAndVocab(path, expectedSha256);
            return new GcideA12CrossLinker(vocab, fileSha256, gcideSenseId, DefaultBatchSize, tokenWordIds);
        }

        /// <summary>
        /// Finds the shared sense of the first GCIDE source already present in the core, or null when there is none.
        /// Used by the automatic chaining path so a separate corpus hash is not required.
        /// </summary>
        /// <param name="core">Core to scan.</param>
        /// <returns>The shared GCIDE sense id, or null.</returns>
        internal static Guid? TryFindGcideSenseId(LRD_Core core)
        {
            ArgumentNullException.ThrowIfNull(core);
            foreach (Guid sourceId in core.GetTrustedTargetIds(NodeTargetKind.Source))
            {
                SourceBox? source = core.GetTrustedSourceBox(sourceId);
                string? name = source?.GetSourceName();
                if (name is null || !name.StartsWith("GCIDE 0.54", StringComparison.Ordinal)) continue;
                foreach (Guid groupId in source!.GetGroupingIDs() ?? new List<Guid>())
                {
                    GroupBox? group = core.GetTrustedGroupBox(groupId);
                    foreach (Guid sentenceId in group?.GetSentenceIDs() ?? new List<Guid>())
                    {
                        SenseBox? sense = core.GetTrustedSentenceBox(sentenceId)?.GetSenseID() is Guid senseId
                            ? core.GetTrustedSenseBox(senseId)
                            : null;
                        if (sense is not null) return sense.GetSenseID();
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Counts exact, variant, multi-subword, and multi-word headwords without mutating a graph or store.
        /// The summary uses the same decoded-surface and byte-level encoding rules as <see cref="CrossLink"/>.
        /// </summary>
        /// <param name="headwords">Canonical GCIDE headwords to inspect.</param>
        /// <param name="cancellationToken">Cancellation token checked while indexing and scanning headwords.</param>
        /// <returns>Counts suitable for recording in a future GCIDE import manifest.</returns>
        public GcideA12OverlapReport AnalyzeOverlap(
            IEnumerable<string> headwords,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(headwords);
            SurfaceIndex index = BuildSurfaceIndex(progress: null, cancellationToken);

            int headwordCount = 0;
            int emptyHeadwordCount = 0;
            int exactMatches = 0;
            int variantMatches = 0;
            int unmatchedSingleWordHeadwords = 0;
            int multiSubwordHeadwords = 0;
            int multiWordHeadwords = 0;
            foreach (string headword in headwords)
            {
                if (headwordCount % batchSize == 0) cancellationToken.ThrowIfCancellationRequested();
                headwordCount++;
                if (string.IsNullOrWhiteSpace(headword))
                {
                    emptyHeadwordCount++;
                    continue;
                }

                if (headword.IndexOf(' ') >= 0)
                {
                    multiWordHeadwords++;
                }
                else if (TryFindLexicalMatch(index, headword, out _, out bool exact))
                {
                    if (exact) exactMatches++;
                    else variantMatches++;
                }
                else
                {
                    unmatchedSingleWordHeadwords++;
                    if (tokenizer.Encode(headword).Length > 1) multiSubwordHeadwords++;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return new GcideA12OverlapReport(
                fileSha256,
                headwordCount,
                emptyHeadwordCount,
                index.IndexedTokenCount,
                exactMatches,
                variantMatches,
                unmatchedSingleWordHeadwords,
                multiSubwordHeadwords,
                multiWordHeadwords);
        }

        /// <summary>
        /// Cross-links the trusted GCIDE words under <see cref="GcideA12CrossLinkResult.GcideSenseId"/> to the
        /// <c>.a12</c> token words in the same core. When either corpus is absent the pass reports zero work.
        /// </summary>
        /// <param name="core">Core containing the trusted GCIDE and <c>.a12</c> words.</param>
        /// <param name="progress">Optional progress sink.</param>
        /// <param name="cancellationToken">Cancellation token checked between batches.</param>
        /// <returns>Counts describing the links added, reused, and skipped.</returns>
        public GcideA12CrossLinkResult CrossLink(
            LRD_Core core,
            IProgress<GcideA12CrossLinkProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(core);
            if (!core.initialized)
            {
                core.InitializeCore();
            }

            List<Guid> gcideWordIds = core.GetTrustedWordsBySenseID(gcideSenseId);
            if (gcideWordIds.Count == 0)
            {
                return new GcideA12CrossLinkResult(fileSha256, gcideSenseId, 0, 0, 0, 0, 0, 0, 0);
            }

            SurfaceIndex index = BuildSurfaceIndex(progress, cancellationToken);
            using IDisposable suspension = core.SuspendPresentationRecalculation();

            int exactMatches = 0;
            int variantMatches = 0;
            int skipped = 0;
            List<UnmatchedHeadword> unmatched = new List<UnmatchedHeadword>();

            progress?.Report(new GcideA12CrossLinkProgress(GcideA12CrossLinkPhase.LexicalLinks, 0, gcideWordIds.Count));
            for (int indexInList = 0; indexInList < gcideWordIds.Count; indexInList++)
            {
                if (indexInList % batchSize == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                Guid gcideWordId = gcideWordIds[indexInList];
                string text = core.GetTextFromWordID(gcideWordId);
                if (text.Length == 0)
                {
                    skipped++;
                    continue;
                }

                if (TryFindLexicalMatch(index, text, out int tokenId, out bool exact))
                {
                    if (AddLexicalLink(core, gcideWordId, tokenId, exact))
                    {
                        if (exact) exactMatches++;
                        else variantMatches++;
                    }
                    else
                    {
                        skipped++;
                    }
                }
                else if (text.IndexOf(' ') < 0)
                {
                    unmatched.Add(new UnmatchedHeadword(gcideWordId, text));
                }

                if ((indexInList + 1) % batchSize == 0 || indexInList + 1 == gcideWordIds.Count)
                {
                    progress?.Report(new GcideA12CrossLinkProgress(GcideA12CrossLinkPhase.LexicalLinks, indexInList + 1, gcideWordIds.Count));
                }
            }

            int subwordLinks = 0;
            progress?.Report(new GcideA12CrossLinkProgress(GcideA12CrossLinkPhase.SubwordLinks, 0, unmatched.Count));
            for (int indexInList = 0; indexInList < unmatched.Count; indexInList++)
            {
                if (indexInList % batchSize == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                UnmatchedHeadword headword = unmatched[indexInList];
                int[] tokenIds = tokenizer.Encode(headword.Text);
                int subwordCount = tokenIds.Length;
                for (int tokenIndex = 0; tokenIndex < subwordCount; tokenIndex++)
                {
                    if (AddSubwordLink(core, headword.WordId, tokenIds[tokenIndex], tokenIndex, subwordCount))
                    {
                        subwordLinks++;
                    }
                    else
                    {
                        skipped++;
                    }
                }

                if ((indexInList + 1) % batchSize == 0 || indexInList + 1 == unmatched.Count)
                {
                    progress?.Report(new GcideA12CrossLinkProgress(GcideA12CrossLinkPhase.SubwordLinks, indexInList + 1, unmatched.Count));
                }
            }

            return new GcideA12CrossLinkResult(
                fileSha256, gcideSenseId, gcideWordIds.Count, index.IndexedTokenCount,
                exactMatches, variantMatches, unmatched.Count, subwordLinks, skipped);
        }

        private SurfaceIndex BuildSurfaceIndex(
            IProgress<GcideA12CrossLinkProgress>? progress,
            CancellationToken cancellationToken)
        {
            Dictionary<string, int> exact = new Dictionary<string, int>(vocab.Tokens.Count, StringComparer.Ordinal);
            Dictionary<string, int> lowercase = new Dictionary<string, int>(vocab.Tokens.Count, StringComparer.Ordinal);
            int indexed = 0;
            progress?.Report(new GcideA12CrossLinkProgress(GcideA12CrossLinkPhase.Indexing, 0, vocab.Tokens.Count));
            for (int tokenId = 0; tokenId < vocab.Tokens.Count; tokenId++)
            {
                if (tokenId % batchSize == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                string raw = tokenizer.RawToken(tokenId);
                if (tokenizer.Specials.ContainsKey(raw))
                {
                    continue;
                }

                string decoded = tokenizer.DecodeSingleToken(tokenId);
                if (decoded.Length == 0 || IsByteHexFallback(decoded))
                {
                    continue;
                }

                // Keep the lowest token id for a surface so repeated imports and vocabularies stay deterministic.
                if (!exact.ContainsKey(decoded))
                {
                    exact.Add(decoded, tokenId);
                }

                string lower = decoded.ToLowerInvariant();
                if (!lowercase.ContainsKey(lower))
                {
                    lowercase.Add(lower, tokenId);
                }
                indexed++;

                if ((tokenId + 1) % batchSize == 0 || tokenId + 1 == vocab.Tokens.Count)
                {
                    progress?.Report(new GcideA12CrossLinkProgress(GcideA12CrossLinkPhase.Indexing, tokenId + 1, vocab.Tokens.Count));
                }
            }
            return new SurfaceIndex(exact, lowercase, indexed);
        }

        private static bool IsByteHexFallback(string decoded) =>
            decoded.Length >= 4 && decoded[0] == '<' && decoded[1] == '0' && decoded[2] == 'x' &&
            decoded[decoded.Length - 1] == '>';

        private static bool TryFindLexicalMatch(SurfaceIndex index, string text, out int tokenId, out bool exact)
        {
            if (index.Exact.TryGetValue(text, out tokenId))
            {
                exact = true;
                return true;
            }

            // Case-only variants, then a leading-space token (" cat" for the headword "cat").
            if (index.Lowercase.TryGetValue(text.ToLowerInvariant(), out tokenId))
            {
                exact = false;
                return true;
            }

            string spaced = " " + text;
            if (index.Exact.TryGetValue(spaced, out tokenId) ||
                index.Lowercase.TryGetValue(spaced.ToLowerInvariant(), out tokenId))
            {
                exact = false;
                return true;
            }

            exact = false;
            tokenId = -1;
            return false;
        }

        private bool AddLexicalLink(LRD_Core core, Guid gcideWordId, int tokenId, bool exact)
        {
            if (!TryResolveTokenWordId(tokenId, out Guid tokenWordId))
            {
                return false;
            }

            Node? gcideNode = core.GetTrustedNodeByTarget(NodeTargetKind.Word, gcideWordId);
            Node? tokenNode = core.GetTrustedNodeByTarget(NodeTargetKind.Word, tokenWordId);
            if (gcideNode == null || tokenNode == null)
            {
                return false;
            }

            string label = exact ? ExactLabel : VariantLabel;
            double weight = exact ? 1.0 : 0.95;
            Guid sourceNodeId = gcideNode.GetNodeID();
            Guid targetNodeId = tokenNode.GetNodeID();
            if (sourceNodeId == targetNodeId)
            {
                return false;
            }

            NodeLinkProvenance deterministic = NodeLinkProvenance.CreateForLink(
                sourceNodeId, targetNodeId, NodeRelationType.Synonym, label, NodeLinkOrigin.Import, weight);
            NodeLinkProvenance provenance = new NodeLinkProvenance(
                deterministic.AssertionId,
                NodeLinkOrigin.Import,
                DateTimeOffset.UnixEpoch,
                author: Author,
                sourceTargetId: gcideWordId,
                confidence: weight);
            return core.AddTrustedLink(
                new NodeLink(sourceNodeId, targetNodeId, NodeRelationType.Synonym, weight, label, provenance));
        }

        private bool AddSubwordLink(LRD_Core core, Guid gcideWordId, int tokenId, int tokenIndex, int subwordCount)
        {
            if (!TryResolveTokenWordId(tokenId, out Guid tokenWordId))
            {
                return false;
            }

            Node? gcideNode = core.GetTrustedNodeByTarget(NodeTargetKind.Word, gcideWordId);
            Node? tokenNode = core.GetTrustedNodeByTarget(NodeTargetKind.Word, tokenWordId);
            if (gcideNode == null || tokenNode == null)
            {
                return false;
            }

            Guid sourceNodeId = tokenNode.GetNodeID();
            Guid targetNodeId = gcideNode.GetNodeID();
            if (sourceNodeId == targetNodeId)
            {
                return false;
            }

            double weight = 1.0 / subwordCount;
            string label = TokenizesPrefix + tokenIndex.ToString(CultureInfo.InvariantCulture);
            NodeLinkProvenance deterministic = NodeLinkProvenance.CreateForLink(
                sourceNodeId, targetNodeId, NodeRelationType.PartOf, label, NodeLinkOrigin.Import, weight);
            NodeLinkProvenance provenance = new NodeLinkProvenance(
                deterministic.AssertionId,
                NodeLinkOrigin.Import,
                DateTimeOffset.UnixEpoch,
                author: Author,
                sourceTargetId: tokenWordId,
                confidence: weight);
            return core.AddTrustedLink(
                new NodeLink(sourceNodeId, targetNodeId, NodeRelationType.PartOf, weight, label, provenance));
        }

        private bool TryResolveTokenWordId(int tokenId, out Guid wordId)
        {
            if (tokenWordIds != null)
            {
                if (tokenWordIds.TryGetValue(tokenId, out wordId))
                {
                    return true;
                }
                wordId = Guid.Empty;
                return false;
            }

            wordId = A12DeterministicIds.Create(
                "token-word", fileSha256, tokenId.ToString(CultureInfo.InvariantCulture));
            return true;
        }

        private readonly struct SurfaceIndex
        {
            public SurfaceIndex(Dictionary<string, int> exact, Dictionary<string, int> lowercase, int indexedTokenCount)
            {
                Exact = exact;
                Lowercase = lowercase;
                IndexedTokenCount = indexedTokenCount;
            }

            public Dictionary<string, int> Exact { get; }

            public Dictionary<string, int> Lowercase { get; }

            public int IndexedTokenCount { get; }
        }

        private readonly struct UnmatchedHeadword
        {
            public UnmatchedHeadword(Guid wordId, string text)
            {
                WordId = wordId;
                Text = text;
            }

            public Guid WordId { get; }

            public string Text { get; }
        }
    }
}
