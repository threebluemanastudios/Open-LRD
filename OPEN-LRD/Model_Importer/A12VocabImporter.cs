using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using OPEN_LRD.Foundations;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Model_Importer
{
    /// <summary>Identifies the phase of an <c>.a12</c> vocabulary import.</summary>
    public enum A12VocabImportPhase
    {
        /// <summary>The shared provenance sense, usage, group, and source are being registered.</summary>
        Provenance,
        /// <summary>Canonical byte-unicode symbols are being registered.</summary>
        Symbols,
        /// <summary>One trusted <see cref="PartOfSpeech.Model"/> word is being registered per token.</summary>
        Tokens,
        /// <summary>Ranked BPE merge links are being wired.</summary>
        Merges
    }

    /// <summary>Reports progress for an <c>.a12</c> vocabulary import.</summary>
    public sealed class A12VocabImportProgress
    {
        /// <summary>Creates a progress report.</summary>
        /// <param name="phase">Current import phase.</param>
        /// <param name="completed">Items finished in the current phase.</param>
        /// <param name="total">Total items in the current phase, or 0 when unknown.</param>
        public A12VocabImportProgress(A12VocabImportPhase phase, int completed, int total)
        {
            Phase = phase;
            Completed = completed;
            Total = total;
        }

        /// <summary>Current import phase.</summary>
        public A12VocabImportPhase Phase { get; }

        /// <summary>Items finished in the current phase.</summary>
        public int Completed { get; }

        /// <summary>Total items in the current phase, or 0 when unknown.</summary>
        public int Total { get; }
    }

    /// <summary>Describes one <c>.a12</c> vocabulary token.</summary>
    public sealed class A12TokenInfo
    {
        /// <summary>Creates a token description.</summary>
        /// <param name="tokenId">Token id in the vocabulary.</param>
        /// <param name="raw">Exact GPT-2 byte-unicode key stored for the token.</param>
        /// <param name="decoded">Readable decoded text or byte-hex fallback.</param>
        /// <param name="isSpecial">Whether the token has a <c>&lt;|...|&gt;</c> special shape.</param>
        /// <param name="label">Readable summary containing the id, decoded text, and raw form when it differs.</param>
        public A12TokenInfo(int tokenId, string raw, string decoded, bool isSpecial, string label)
        {
            TokenId = tokenId;
            Raw = raw;
            Decoded = decoded;
            IsSpecial = isSpecial;
            Label = label;
        }

        /// <summary>Token id in the vocabulary.</summary>
        public int TokenId { get; }

        /// <summary>Exact GPT-2 byte-unicode key stored for the token, for example <c>"Ġcat"</c>.</summary>
        public string Raw { get; }

        /// <summary>Readable decoded text, or a byte-hex fallback for partial UTF-8 byte tokens.</summary>
        public string Decoded { get; }

        /// <summary>Whether the token has a <c>&lt;|...|&gt;</c> special shape.</summary>
        public bool IsSpecial { get; }

        /// <summary>Readable summary containing the id, decoded text, and raw form when it differs.</summary>
        public string Label { get; }
    }

    /// <summary>Result of importing an <c>.a12</c> vocabulary and its BPE merges into the trusted graph.</summary>
    public sealed class A12VocabImportResult
    {
        /// <summary>Creates an import result.</summary>
        /// <param name="fileSha256">Normalized lowercase SHA-256 of the source weight file.</param>
        /// <param name="senseId">Shared trusted model sense id.</param>
        /// <param name="usageId">Shared trusted vocabulary usage id.</param>
        /// <param name="sourceId">Trusted provenance source id.</param>
        /// <param name="groupId">Trusted provenance group id.</param>
        /// <param name="tokenCount">Number of vocabulary tokens processed.</param>
        /// <param name="tokensAdded">Number of token words newly added.</param>
        /// <param name="tokensReused">Number of token words already present.</param>
        /// <param name="mergeCount">Number of BPE merges processed.</param>
        /// <param name="linksAdded">Number of merge links newly added.</param>
        /// <param name="linksSkipped">Number of merge links already present or unresolved.</param>
        /// <param name="tokenWordIds">Token id to trusted word id map.</param>
        public A12VocabImportResult(
            string fileSha256,
            Guid senseId,
            Guid usageId,
            Guid sourceId,
            Guid groupId,
            int tokenCount,
            int tokensAdded,
            int tokensReused,
            int mergeCount,
            int linksAdded,
            int linksSkipped,
            IReadOnlyDictionary<int, Guid> tokenWordIds)
        {
            FileSha256 = fileSha256;
            SenseId = senseId;
            UsageId = usageId;
            SourceId = sourceId;
            GroupId = groupId;
            TokenCount = tokenCount;
            TokensAdded = tokensAdded;
            TokensReused = tokensReused;
            MergeCount = mergeCount;
            LinksAdded = linksAdded;
            LinksSkipped = linksSkipped;
            TokenWordIds = tokenWordIds;
        }

        /// <summary>Normalized lowercase SHA-256 of the source weight file.</summary>
        public string FileSha256 { get; }

        /// <summary>Shared trusted model sense id.</summary>
        public Guid SenseId { get; }

        /// <summary>Shared trusted vocabulary usage id.</summary>
        public Guid UsageId { get; }

        /// <summary>Trusted provenance source id.</summary>
        public Guid SourceId { get; }

        /// <summary>Trusted provenance group id.</summary>
        public Guid GroupId { get; }

        /// <summary>Number of vocabulary tokens processed.</summary>
        public int TokenCount { get; }

        /// <summary>Number of token words newly added.</summary>
        public int TokensAdded { get; }

        /// <summary>Number of token words already present.</summary>
        public int TokensReused { get; }

        /// <summary>Number of BPE merges processed.</summary>
        public int MergeCount { get; }

        /// <summary>Number of merge links newly added.</summary>
        public int LinksAdded { get; }

        /// <summary>Number of merge links already present or unresolved.</summary>
        public int LinksSkipped { get; }

        /// <summary>Token id to trusted word id map for every processed token.</summary>
        public IReadOnlyDictionary<int, Guid> TokenWordIds { get; }

        /// <summary>True when every token and merge link was already present before this run.</summary>
        public bool WasAlreadyImported => TokensAdded == 0 && LinksAdded == 0;
    }

    /// <summary>
    /// Imports a byte-level BPE vocabulary and its ranked merge relationships from an <c>.a12</c> weight file into
    /// the trusted graph. Every token becomes a trusted <see cref="PartOfSpeech.Model"/> word sharing one model
    /// sense, one vocabulary usage, and the canonical GPT-2 byte-unicode symbols. Every merge contributes directed
    /// <see cref="NodeRelationType.PartOf"/> links from both operands to the merged token.
    /// </summary>
    /// <remarks>
    /// Identifiers are derived from the source file SHA-256 and the token id or symbol character, so a second import
    /// of the same file reuses existing foundations and skips duplicate links. Import is wrapped in a single
    /// presentation-recalculation suspension, so the graph is recalculated once when the import completes.
    /// </remarks>
    internal sealed class A12VocabImporter
    {
        /// <summary>Default number of items processed between progress reports and cancellation checks.</summary>
        public const int DefaultBatchSize = 25_000;

        private readonly VocabData vocab;
        private readonly ByteLevelTokenizer tokenizer;
        private readonly string fileSha256;
        private readonly string fileName;
        private readonly int batchSize;

        /// <summary>Creates an importer for vocabulary data that has already been read from an <c>.a12</c> file.</summary>
        /// <param name="vocab">Vocabulary and ordered BPE merges.</param>
        /// <param name="fileSha256">SHA-256 of the source weight file, in either case.</param>
        /// <param name="fileName">Human-readable source file name used in the provenance source name.</param>
        /// <param name="batchSize">Items processed between progress reports and cancellation checks.</param>
        public A12VocabImporter(VocabData vocab, string fileSha256, string fileName, int batchSize = DefaultBatchSize)
        {
            this.vocab = vocab ?? throw new ArgumentNullException(nameof(vocab));
            this.fileSha256 = A12DeterministicIds.NormalizeSha256(fileSha256);
            this.fileName = string.IsNullOrWhiteSpace(fileName) ? "model.a12" : fileName.Trim();
            if (batchSize <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(batchSize), "The batch size must be positive.");
            }
            this.batchSize = batchSize;
            tokenizer = new ByteLevelTokenizer(vocab);
        }

        /// <summary>Creates an importer by reading only the header and vocabulary of an <c>.a12</c> weight file.</summary>
        /// <param name="path">Path to the weight file.</param>
        /// <param name="expectedSha256">Optional expected SHA-256 of the file content before the trailer.</param>
        /// <returns>An importer ready to run against a core.</returns>
        public static A12VocabImporter FromFile(string path, string? expectedSha256 = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            (_, VocabData vocab, WeightSource source, _, string fileSha256) = WeightFile.ReadHeaderAndVocab(path, expectedSha256);
            return new A12VocabImporter(vocab, fileSha256, source.File);
        }

        /// <summary>Gets the normalized lowercase SHA-256 of the source weight file.</summary>
        public string FileSha256 => fileSha256;

        /// <summary>Gets the number of vocabulary tokens.</summary>
        public int TokenCount => vocab.Tokens.Count;

        /// <summary>Gets the number of ordered BPE merges.</summary>
        public int MergeCount => vocab.Merges.Count;

        /// <summary>Describes one token with its exact raw form, readable text, special shape, and a display label.</summary>
        /// <param name="tokenId">Token id in the vocabulary.</param>
        /// <returns>The token description.</returns>
        public A12TokenInfo DescribeToken(int tokenId)
        {
            string raw = tokenizer.RawToken(tokenId);
            string decoded = tokenizer.DecodeSingleToken(tokenId);
            bool isSpecial = tokenizer.Specials.ContainsKey(raw);
            string label = string.Equals(raw, decoded, StringComparison.Ordinal)
                ? $"token {tokenId}: {decoded}"
                : $"token {tokenId}: {decoded} [raw {raw}]";
            return new A12TokenInfo(tokenId, raw, decoded, isSpecial, label);
        }

        /// <summary>Gets the deterministic B21 sub-cluster key for one model token.</summary>
        /// <param name="token">Token metadata.</param>
        /// <returns>Stable byte/special ID-band or subword initial key.</returns>
        internal static string GetSubClusterKey(A12TokenInfo token)
        {
            ArgumentNullException.ThrowIfNull(token);
            return GetSubClusterKey(token.TokenId, token.Decoded, token.IsSpecial);
        }

        private static string GetSubClusterKey(int tokenId, string decoded, bool isSpecial)
        {
            if (isSpecial || tokenId < 256)
            {
                int bandStart = tokenId / 1000 * 1000;
                int bandEnd = bandStart + 999;
                return "a12:byte-special:" + bandStart.ToString("D6", System.Globalization.CultureInfo.InvariantCulture) +
                       "-" + bandEnd.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
            }

            foreach (char character in decoded)
            {
                if (character is >= 'A' and <= 'Z')
                {
                    return "a12:subword:" + (char)(character + ('a' - 'A'));
                }
                if (character is >= 'a' and <= 'z')
                {
                    return "a12:subword:" + character;
                }
            }
            return "a12:subword:other";
        }

        /// <summary>Imports every token and BPE merge into the trusted graph.</summary>
        /// <param name="core">Core to import into. It must be initialized or initializable in memory.</param>
        /// <param name="progress">Optional progress sink.</param>
        /// <param name="cancellationToken">Cancellation token checked between batches.</param>
        /// <returns>Counts and identifier maps describing the import.</returns>
        public A12VocabImportResult Import(
            LRD_Core core,
            IProgress<A12VocabImportProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(core);
            if (!core.initialized)
            {
                core.InitializeCore();
            }

            using IDisposable suspension = core.SuspendPresentationRecalculation();

            progress?.Report(new A12VocabImportProgress(A12VocabImportPhase.Provenance, 0, 1));
            Guid senseId = EnsureSense(core);
            Guid usageId = EnsureUsage(core);
            Guid groupId = EnsureGroup(core);
            Guid sourceId = EnsureSource(core, groupId);
            progress?.Report(new A12VocabImportProgress(A12VocabImportPhase.Provenance, 1, 1));

            Dictionary<char, Guid> symbolIds = EnsureSymbols(core, senseId, progress, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            Dictionary<int, Guid> tokenWordIds = new Dictionary<int, Guid>(vocab.Tokens.Count);
            Guid[] tokenNodeIds = new Guid[vocab.Tokens.Count];
            int tokensAdded = 0;
            int tokensReused = 0;
            for (int tokenId = 0; tokenId < vocab.Tokens.Count; tokenId++)
            {
                if (tokenId % batchSize == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                Guid wordId = A12DeterministicIds.Create("token-word", fileSha256, tokenId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (!core.IsTrustedIdRegistered(NodeTargetKind.Word, wordId))
                {
                    List<Guid> symbols = SymbolIdsForToken(vocab.Tokens[tokenId], symbolIds);
                    WordBox word = new WordBox(wordId, senseId, usageId, symbols, PartOfSpeech.Model, allowRegisteredTrustedId: true);
                    if (core.AddTrustedWord(word))
                    {
                        tokensAdded++;
                    }
                    else
                    {
                        wordId = ResolveExistingWordId(core, symbols, senseId, usageId);
                        tokensReused++;
                    }
                }
                else
                {
                    tokensReused++;
                }

                Node? node = core.GetTrustedNodeByTarget(NodeTargetKind.Word, wordId);
                if (node == null)
                {
                    throw new InvalidDataException($"Imported token {tokenId} has no trusted word node.");
                }
                string rawToken = vocab.Tokens[tokenId];
                string decodedToken = tokenizer.DecodeSingleToken(tokenId);
                bool isSpecial = tokenizer.Specials.ContainsKey(rawToken);
                if (!core.SetNodeClusterKey(node.GetNodeID(), GetSubClusterKey(tokenId, decodedToken, isSpecial)))
                {
                    throw new InvalidDataException($"Imported token {tokenId} has no node presentation for its cluster key.");
                }
                tokenWordIds.Add(tokenId, wordId);
                tokenNodeIds[tokenId] = node.GetNodeID();

                if ((tokenId + 1) % batchSize == 0 || tokenId + 1 == vocab.Tokens.Count)
                {
                    progress?.Report(new A12VocabImportProgress(A12VocabImportPhase.Tokens, tokenId + 1, vocab.Tokens.Count));
                }
            }

            Dictionary<string, int> tokenIdsByRaw = new Dictionary<string, int>(vocab.Tokens.Count, StringComparer.Ordinal);
            for (int tokenId = 0; tokenId < vocab.Tokens.Count; tokenId++)
            {
                tokenIdsByRaw[vocab.Tokens[tokenId]] = tokenId;
            }

            int linksAdded = 0;
            int linksSkipped = 0;
            int mergeCount = vocab.Merges.Count;
            for (int rank = 0; rank < mergeCount; rank++)
            {
                if (rank % batchSize == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                (string left, string right) = vocab.Merges[rank];
                bool hasLeft = tokenIdsByRaw.TryGetValue(left, out int leftId);
                bool hasRight = tokenIdsByRaw.TryGetValue(right, out int rightId);
                bool hasMerged = tokenIdsByRaw.TryGetValue(left + right, out int mergedId);
                if (!hasMerged || (!hasLeft && !hasRight))
                {
                    linksSkipped += 2;
                    continue;
                }

                double weight = Math.Clamp(1.0 - (double)rank / mergeCount, 1e-4, 1.0);
                string label = "bpe_merge:" + rank.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (hasLeft)
                {
                    if (AddMergeLink(core, tokenNodeIds[leftId], tokenNodeIds[mergedId], tokenWordIds[leftId], weight, label)) linksAdded++;
                    else linksSkipped++;
                }
                else
                {
                    linksSkipped++;
                }
                if (hasRight)
                {
                    if (AddMergeLink(core, tokenNodeIds[rightId], tokenNodeIds[mergedId], tokenWordIds[rightId], weight, label)) linksAdded++;
                    else linksSkipped++;
                }
                else
                {
                    linksSkipped++;
                }

                if ((rank + 1) % batchSize == 0 || rank + 1 == mergeCount)
                {
                    progress?.Report(new A12VocabImportProgress(A12VocabImportPhase.Merges, rank + 1, mergeCount));
                }
            }

            return new A12VocabImportResult(
                fileSha256, senseId, usageId, sourceId, groupId,
                vocab.Tokens.Count, tokensAdded, tokensReused, mergeCount, linksAdded, linksSkipped, tokenWordIds);
        }

        private Guid EnsureSense(LRD_Core core)
        {
            Guid id = A12DeterministicIds.Create("model-sense", fileSha256, "v1");
            if (!core.IsTrustedIdRegistered(NodeTargetKind.Sense, id) &&
                !core.AddTrustedSense(new SenseBox(id, allowRegisteredTrustedId: true)) &&
                core.GetTrustedSenseBox(id) == null)
            {
                throw new InvalidDataException("The shared model sense could not be trusted.");
            }
            return id;
        }

        private Guid EnsureUsage(LRD_Core core)
        {
            Guid id = A12DeterministicIds.Create("vocab-usage", fileSha256, "v1");
            if (!core.IsTrustedIdRegistered(NodeTargetKind.Usage, id) &&
                !core.AddTrustedUsage(new UsageBox(id, allowRegisteredTrustedId: true)) &&
                core.GetTrustedUsageBox(id) == null)
            {
                throw new InvalidDataException("The shared vocabulary usage could not be trusted.");
            }
            return id;
        }

        private Guid EnsureGroup(LRD_Core core)
        {
            Guid id = A12DeterministicIds.Create("vocab-group", fileSha256, "v1");
            if (!core.IsTrustedIdRegistered(NodeTargetKind.Group, id) &&
                !core.AddTrustedGroup(new GroupBox(id, "A12 Vocabulary", Array.Empty<Guid>(), allowRegisteredTrustedId: true)) &&
                core.GetTrustedGroupBox(id) == null)
            {
                throw new InvalidDataException("The A12 vocabulary group could not be trusted.");
            }
            return id;
        }

        private Guid EnsureSource(LRD_Core core, Guid groupId)
        {
            Guid id = A12DeterministicIds.Create("vocab-source", fileSha256, "v1");
            if (!core.IsTrustedIdRegistered(NodeTargetKind.Source, id))
            {
                string shortHash = fileSha256.Substring(0, 8);
                string sourceName = "Model: " + fileName + " [" + shortHash + "]";
                if (!core.AddTrustedSource(new SourceBox(id, sourceName, new[] { groupId }, allowRegisteredTrustedId: true)) &&
                    core.GetTrustedSourceBox(id) == null)
                {
                    throw new InvalidDataException("The model provenance source could not be trusted.");
                }
            }
            return id;
        }

        private Dictionary<char, Guid> EnsureSymbols(
            LRD_Core core,
            Guid senseId,
            IProgress<A12VocabImportProgress>? progress,
            CancellationToken cancellationToken)
        {
            HashSet<char> characters = new HashSet<char>();
            foreach (string token in vocab.Tokens)
            {
                foreach (char c in token)
                {
                    characters.Add(c);
                }
            }

            List<char> ordered = new List<char>(characters);
            ordered.Sort();
            Dictionary<char, Guid> symbols = new Dictionary<char, Guid>(ordered.Count);
            progress?.Report(new A12VocabImportProgress(A12VocabImportPhase.Symbols, 0, ordered.Count));
            for (int index = 0; index < ordered.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                char c = ordered[index];
                Guid id = SymbolId(c);
                if (!core.IsTrustedIdRegistered(NodeTargetKind.Symbol, id))
                {
                    SymbolBox symbol = new SymbolBox(id, c, allowRegisteredTrustedId: true);
                    symbol.SetSenseID(senseId);
                    if (!core.AddTrustedSymbol(symbol))
                    {
                        id = ResolveExistingSymbolId(core, c, senseId);
                    }
                }
                symbols.Add(c, id);
                if ((index + 1) % batchSize == 0 || index + 1 == ordered.Count)
                {
                    progress?.Report(new A12VocabImportProgress(A12VocabImportPhase.Symbols, index + 1, ordered.Count));
                }
            }
            return symbols;
        }

        private Guid SymbolId(char c) =>
            A12DeterministicIds.Create("symbol", fileSha256, ((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));

        private static List<Guid> SymbolIdsForToken(string token, Dictionary<char, Guid> symbolIds)
        {
            List<Guid> symbols = new List<Guid>(token.Length);
            foreach (char c in token)
            {
                symbols.Add(symbolIds[c]);
            }
            return symbols;
        }

        private static Guid ResolveExistingSymbolId(LRD_Core core, char c, Guid senseId)
        {
            SymbolBox existing = core.GetNewSymbolBox(c, senseId);
            if (core.GetTrustedSymbolBox(existing.GetSymbolID()) == null)
            {
                throw new InvalidDataException($"The symbol for character U+{(int)c:X4} could not be trusted.");
            }
            return existing.GetSymbolID();
        }

        private static Guid ResolveExistingWordId(LRD_Core core, List<Guid> symbols, Guid senseId, Guid usageId)
        {
            WordBox existing = core.GetNewWordBox(symbols, senseId, usageId, PartOfSpeech.Model);
            if (core.GetTrustedWordBox(existing.GetWordID()) == null)
            {
                throw new InvalidDataException("A token word with the same identity exists but could not be resolved.");
            }
            return existing.GetWordID();
        }

        private static bool AddMergeLink(
            LRD_Core core,
            Guid sourceNodeId,
            Guid targetNodeId,
            Guid sourceWordId,
            double weight,
            string label)
        {
            if (sourceNodeId == targetNodeId)
            {
                return false;
            }

            NodeLinkProvenance deterministic = NodeLinkProvenance.CreateForLink(
                sourceNodeId, targetNodeId, NodeRelationType.PartOf, label, NodeLinkOrigin.Import, weight);
            NodeLinkProvenance provenance = new NodeLinkProvenance(
                deterministic.AssertionId,
                NodeLinkOrigin.Import,
                DateTimeOffset.UnixEpoch,
                author: "A12VocabImporter",
                sourceTargetId: sourceWordId,
                confidence: weight);
            return core.AddTrustedLink(new NodeLink(sourceNodeId, targetNodeId, NodeRelationType.PartOf, weight, label, provenance));
        }
    }
}
