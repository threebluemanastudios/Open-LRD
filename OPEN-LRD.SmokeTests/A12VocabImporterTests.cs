using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OPEN_LRD.Foundations;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Persistence;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.SmokeTests
{
    internal static class A12VocabImporterTests
    {
        private const string TestSha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        private const int LeftTokenId = 256;
        private const int CatTokenId = 257;
        private const int SpaceCatTokenId = 258;
        private const int SpecialTokenId = 259;

        internal static void RunAll()
        {
            Program.Run("A12 vocabulary import creates trusted model words and ranked BPE merge links", ImportCreatesTokensAndMergeLinks());
            Program.Run("A12 vocabulary import is idempotent", ImportIsIdempotent());
            Program.Run("A12 vocabulary import round-trips through the v4 partitioned store", ImportRoundTripsThroughDiskStore());
            Program.Run("A12 cluster keys follow deterministic B21 bands and initial letters", ClusterKeysFollowB21Rules());
            Program.Run("Node presentation cluster extension preserves legacy record compatibility", ClusterExtensionReadsLegacyRecords());
            Program.Run("A12 token descriptions keep raw and decoded forms", DescribeTokenKeepsRawAndDecodedForms());
        }

        private static Action ImportCreatesTokensAndMergeLinks()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                core.ResetCore();
                core.InitializeCore();
                try
                {
                    A12VocabImporter importer = CreateImporter();
                    A12VocabImportResult result = importer.Import(core);

                    Program.Assert(result.TokenCount == 260, "All vocabulary tokens should be processed.");
                    Program.Assert(result.TokensAdded == 260 && result.TokensReused == 0, "A fresh core should add every token word.");
                    Program.Assert(result.MergeCount == 3 && result.LinksAdded == 6 && result.LinksSkipped == 0,
                        "Three merges should add six directed part-of links.");
                    Program.Assert(!result.WasAlreadyImported, "A fresh import should not report as already imported.");

                    Program.Assert(core.GetTrustedSenseBox(result.SenseId) != null, "The shared model sense should be trusted.");
                    Program.Assert(core.GetTrustedUsageBox(result.UsageId) != null, "The shared vocabulary usage should be trusted.");
                    Program.Assert(core.GetTrustedGroupBox(result.GroupId)?.GetGroupingName() == "A12 Vocabulary",
                        "The provenance group should be named A12 Vocabulary.");
                    SourceBox? source = core.GetTrustedSourceBox(result.SourceId);
                    Program.Assert(source != null && source.ContainsGrouping(result.GroupId),
                        "The provenance source should contain the vocabulary group.");
                    Program.Assert(source!.GetSourceName()!.StartsWith("Model: phi-test.a12 [01234567]", StringComparison.Ordinal),
                        "The source name should include the file name and short hash.");

                    HashSet<char> distinctChars = new HashSet<char>();
                    foreach (string token in BuildVocabulary().Tokens)
                    {
                        foreach (char c in token) distinctChars.Add(c);
                    }
                    Program.Assert(core.GetTrustedSymbolsBySenseID(result.SenseId).Count == distinctChars.Count,
                        "Every distinct byte-unicode character should share one canonical symbol.");
                    Program.Assert(core.GetTrustedWordsBySenseID(result.SenseId).Count == 260,
                        "Every token should be a trusted model word under the shared sense.");

                    Guid catWordId = result.TokenWordIds[CatTokenId];
                    WordBox? cat = core.GetTrustedWordBox(catWordId);
                    Program.Assert(cat != null && cat.GetPartOfSpeech() == PartOfSpeech.Model,
                        "The token word should carry PartOfSpeech.Model.");
                    Program.Assert(cat!.GetSenseID() == result.SenseId && cat.GetUsageID() == result.UsageId,
                        "The token word should use the shared sense and usage.");
                    Program.Assert(core.GetTextFromWordID(catWordId) == "cat", "The cat token should reconstruct its raw form.");
                    Program.Assert(core.GetNodeRepresentationByNodeId(core.GetTrustedNodeByTarget(NodeTargetKind.Word, catWordId)!.GetNodeID())
                                      ?.GetClusterKey() == "a12:subword:c",
                        "Imported subword presentations should persist the first decoded ASCII letter cluster.");
                    Guid byteWordId = result.TokenWordIds[0];
                    Program.Assert(core.GetNodeRepresentationByNodeId(core.GetTrustedNodeByTarget(NodeTargetKind.Word, byteWordId)!.GetNodeID())
                                      ?.GetClusterKey() == "a12:byte-special:000000-000999",
                        "Byte token presentations should persist their deterministic 1,000-ID band.");
                    Guid specialWordId = result.TokenWordIds[SpecialTokenId];
                    Program.Assert(core.GetNodeRepresentationByNodeId(core.GetTrustedNodeByTarget(NodeTargetKind.Word, specialWordId)!.GetNodeID())
                                      ?.GetClusterKey() == "a12:byte-special:000000-000999",
                        "Special token presentations should share the byte/special ID-band partition.");

                    List<NodeLink> links = core.GetAllTrustedLinks(NodeRelationType.PartOf);
                    Program.Assert(links.Count == 6, "The graph should contain exactly six BPE merge links.");
                    Program.Assert(links.All(link => link.Label!.StartsWith("bpe_merge:", StringComparison.Ordinal)),
                        "Every merge link should carry its rank label.");
                    List<NodeLink> rankZero = links.Where(link => link.Label == "bpe_merge:0").ToList();
                    Program.Assert(rankZero.Count == 2 && rankZero.All(link => link.Weight == 1.0),
                        "Rank zero should contribute two full-confidence links.");
                    List<NodeLink> rankTwo = links.Where(link => link.Label == "bpe_merge:2").ToList();
                    double expected = 1.0 - 2.0 / 3.0;
                    Program.Assert(rankTwo.Count == 2 && rankTwo.All(link => Math.Abs(link.Weight - expected) < 1e-12),
                        "The last merge should keep its rank-normalized confidence.");
                }
                finally
                {
                    core.ResetCore();
                }
            };
        }

        private static Action ImportIsIdempotent()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                core.ResetCore();
                core.InitializeCore();
                try
                {
                    A12VocabImporter importer = CreateImporter();
                    importer.Import(core);
                    A12VocabImportResult second = importer.Import(core);

                    Program.Assert(second.WasAlreadyImported, "The second import should report no new work.");
                    Program.Assert(second.TokensAdded == 0 && second.TokensReused == 260,
                        "The second import should reuse every token word.");
                    Program.Assert(second.LinksAdded == 0 && second.LinksSkipped == 6,
                        "The second import should skip every existing merge link.");
                    Program.Assert(core.GetAllTrustedLinks(NodeRelationType.PartOf).Count == 6,
                        "Re-import should not duplicate merge links.");
                    Program.Assert(core.GetTrustedWordsBySenseID(second.SenseId).Count == 260,
                        "Re-import should not duplicate token words.");
                }
                finally
                {
                    core.ResetCore();
                }
            };
        }

        private static Action ImportRoundTripsThroughDiskStore()
        {
            return () =>
            {
                string directory = Path.Combine(Path.GetTempPath(), "open-lrd-a12-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                LRD_Core core = LRD_Core.Instance;
                core.ResetCore();
                core.InitializeCore();
                try
                {
                    A12VocabImportResult result = CreateImporter().Import(core);
                    int symbolCount = core.GetTrustedSymbolsBySenseID(result.SenseId).Count;
                    int nodeCount = core.GetTrustedNodeCount();
                    core.StreamTrustedDictionariesToDisk(directory);

                    core.ResetCore();
                    core.InitializeCore();
                    core.StreamTrustedDictionariesFromDisk(directory);
                    core.ValidateDiskStore();

                    Program.Assert(core.GetTrustedNodeCount() == nodeCount, "Reload should preserve the exact node count.");
                    Program.Assert(core.GetTrustedWordsBySenseID(result.SenseId).Count == 260,
                        "Reload should preserve every token word.");
                    Program.Assert(core.GetTrustedSymbolsBySenseID(result.SenseId).Count == symbolCount,
                        "Reload should preserve every canonical symbol.");
                    Program.Assert(core.GetTrustedUsageBox(result.UsageId)?.GetDefinitionCount() == 0,
                        "The shared vocabulary usage should round-trip without definitions.");
                    Program.Assert(core.GetTrustedSourceBox(result.SourceId)?.GetGroupingCount() == 1,
                        "The provenance source should round-trip with its group.");
                    Program.Assert(core.GetTextFromWordID(result.TokenWordIds[CatTokenId]) == "cat",
                        "Reloaded token words should reconstruct their raw form.");
                    Guid catNodeId = core.GetTrustedNodeByTarget(NodeTargetKind.Word, result.TokenWordIds[CatTokenId])!.GetNodeID();
                    Program.Assert(core.GetNodeRepresentationByNodeId(catNodeId)?.GetClusterKey() == "a12:subword:c",
                        "Sub-cluster membership should round-trip in the existing NodePresentations partition.");
                    Guid byteNodeId = core.GetTrustedNodeByTarget(NodeTargetKind.Word, result.TokenWordIds[0])!.GetNodeID();
                    Program.Assert(core.GetNodeRepresentationByNodeId(byteNodeId)?.GetClusterKey() == "a12:byte-special:000000-000999",
                        "Byte-token band membership should round-trip without adding a disk partition.");

                    List<NodeLink> links = core.GetAllTrustedLinks(NodeRelationType.PartOf);
                    Program.Assert(links.Count == 6, "Reload should preserve exactly six merge links.");
                    Program.Assert(links.Where(link => link.Label == "bpe_merge:0").All(link => link.Weight == 1.0),
                        "Reload should preserve merge link weights.");
                }
                finally
                {
                    core.ResetCore();
                    if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
                }
            };
        }

        private static Action ClusterKeysFollowB21Rules()
        {
            return () =>
            {
                Program.Assert(A12VocabImporter.GetSubClusterKey(new A12TokenInfo(259, "<|special|>", "<|special|>", true, "special")) ==
                               "a12:byte-special:000000-000999",
                    "Special tokens should be grouped by 1,000-ID bands.");
                Program.Assert(A12VocabImporter.GetSubClusterKey(new A12TokenInfo(1234, "<|special|>", "<|special|>", true, "special")) ==
                               "a12:byte-special:001000-001999",
                    "Band keys should advance deterministically at each 1,000-token boundary.");
                Program.Assert(A12VocabImporter.GetSubClusterKey(new A12TokenInfo(300, "ĠApple", " Apple", false, "token")) ==
                               "a12:subword:a",
                    "Subwords should use the first decoded ASCII letter and fold it to lowercase.");
                Program.Assert(A12VocabImporter.GetSubClusterKey(new A12TokenInfo(301, "123", "123", false, "token")) ==
                               "a12:subword:other",
                    "Subwords without an ASCII letter should use the other partition.");
            };
        }

        private static Action ClusterExtensionReadsLegacyRecords()
        {
            return () =>
            {
                Guid nodeId = Guid.NewGuid();
                NodeRepresentation representation = new NodeRepresentation(nodeId, 0xFF112233, clusterKey: "a12:subword:c");
                byte[] currentPayload = FoundationBinarySerializer.SerializeNodeRepresentation(7, representation);
                var current = FoundationBinarySerializer.DeserializeNodeRepresentation(currentPayload);
                Program.Assert(current.Representation.GetClusterKey() == "a12:subword:c",
                    "The versioned trailing extension should preserve its cluster key.");

                // The null-key extension is six bytes (magic, version, nullable-string marker); removing it produces
                // the pre-extension record with its legacy final boolean intact.
                byte[] legacyPayload = FoundationBinarySerializer.SerializeNodeRepresentation(
                    7, new NodeRepresentation(nodeId, 0xFF112233));
                byte[] truncatedLegacyPayload = legacyPayload.Take(legacyPayload.Length - 6).ToArray();
                var legacy = FoundationBinarySerializer.DeserializeNodeRepresentation(truncatedLegacyPayload);
                Program.Assert(legacy.Representation.GetClusterKey() is null,
                    "A legacy presentation record should load with no sub-cluster assignment.");
            };
        }

        private static Action DescribeTokenKeepsRawAndDecodedForms()
        {
            return () =>
            {
                A12VocabImporter importer = CreateImporter();
                A12TokenInfo spaceCat = importer.DescribeToken(SpaceCatTokenId);
                Program.Assert(spaceCat.Raw == "Ġcat", "The raw token should keep the GPT-2 byte-unicode form.");
                Program.Assert(spaceCat.Decoded == " cat", "The decoded token should expose the leading space.");
                Program.Assert(!spaceCat.IsSpecial, "A leading-space token should not be special.");
                Program.Assert(spaceCat.Label.Contains(SpaceCatTokenId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal) &&
                               spaceCat.Label.Contains("Ġcat", StringComparison.Ordinal),
                    "The label should include the token id and raw form when it differs from the decoded text.");

                A12TokenInfo special = importer.DescribeToken(SpecialTokenId);
                Program.Assert(special.Raw == "<|endoftext|>" && special.IsSpecial,
                    "Special tokens should be identified by their shape.");
            };
        }

        private static A12VocabImporter CreateImporter() =>
            new A12VocabImporter(BuildVocabulary(), TestSha256, "phi-test.a12", batchSize: 4);

        internal static VocabData BuildVocabulary()
        {
            List<string> tokens = new List<string>(260);
            for (int b = 0; b < 256; b++)
            {
                tokens.Add(ByteLevelTokenizer.ByteToken((byte)b));
            }
            tokens.Add(ByteLevelTokenizer.ByteToken((byte)'c') + ByteLevelTokenizer.ByteToken((byte)'a'));
            tokens.Add(ByteLevelTokenizer.ByteToken((byte)'c') + ByteLevelTokenizer.ByteToken((byte)'a') + ByteLevelTokenizer.ByteToken((byte)'t'));
            tokens.Add(ByteLevelTokenizer.ByteToken((byte)' ') + ByteLevelTokenizer.ByteToken((byte)'c') +
                       ByteLevelTokenizer.ByteToken((byte)'a') + ByteLevelTokenizer.ByteToken((byte)'t'));
            tokens.Add("<|endoftext|>");

            List<(string Left, string Right)> merges = new List<(string Left, string Right)>
            {
                (ByteLevelTokenizer.ByteToken((byte)'c'), ByteLevelTokenizer.ByteToken((byte)'a')),
                (ByteLevelTokenizer.ByteToken((byte)'c') + ByteLevelTokenizer.ByteToken((byte)'a'), ByteLevelTokenizer.ByteToken((byte)'t')),
                (ByteLevelTokenizer.ByteToken((byte)' '), ByteLevelTokenizer.ByteToken((byte)'c') +
                    ByteLevelTokenizer.ByteToken((byte)'a') + ByteLevelTokenizer.ByteToken((byte)'t'))
            };
            return new VocabData(tokens, merges, bos: SpecialTokenId, eos: SpecialTokenId, pad: -1, unk: -1);
        }
    }
}
