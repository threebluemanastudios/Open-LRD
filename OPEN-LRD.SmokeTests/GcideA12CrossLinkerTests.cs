using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text;
using System.Text.Json;
using OPEN_LRD.Foundations;
using OPEN_LRD.Gcide_Importer;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.SmokeTests
{
    internal static class GcideA12CrossLinkerTests
    {
        private const string TestSha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        private const string TestGcideSha256 = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
        private const int CatTokenId = 256;
        private const int SpaceCatTokenId = 257;
        private const int SpaceDogTokenId = 258;
        private const int SpecialTokenId = 259;
        private const int ByteSTokenId = 115;

        internal static void RunAll()
        {
            Program.Run("GCIDE corpus reader adapts legacy comments, br/, and bare ampersands", ReadsLegacyCorpusParagraphs());
            Program.Run("Synthetic GCIDE import gates unknown POS and writes definitions and overlap manifest", SyntheticImportWritesManifest());
            Program.Run("GCIDE entry parser extracts canonical headwords, POS, and cleaned definitions", ParsesGcideEntryXml());
            Program.Run("GCIDE POS mapper applies the Step 6.4 aliases and preserves raw codes", MapsGcidePartOfSpeechCodes());
            Program.Run("GCIDE to A12 overlap report counts exact, variant, and subword classes without mutation", AnalyzeOverlapReportsCounts());
            Program.Run("GCIDE to A12 cross-linker wires exact, variant, and subword links", CrossLinkWiresExactVariantAndSubwordLinks());
            Program.Run("GCIDE to A12 cross-linking is idempotent", CrossLinkIsIdempotent());
            Program.Run("GCIDE to A12 cross-links round-trip through the v4 partitioned store", CrossLinksRoundTripThroughDiskStore());
        }

        private static Action ReadsLegacyCorpusParagraphs()
        {
            return () =>
            {
                string directory = Path.Combine(Path.GetTempPath(), "open-lrd-gcide-reader-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    for (char letter = 'A'; letter <= 'Z'; letter++)
                    {
                        File.WriteAllText(
                            Path.Combine(directory, "CIDE." + letter),
                            "<-- file comment -->\n<p><ent>" + letter + " word</ent><hw>" + letter + "* word</hw>" +
                            "<pos>n.</pos><def>meaning & usage</def><br/\r\n</p>");
                    }
                    string entityPrefix = "270 184  b8 <rdquo/";
                    File.WriteAllText(
                        Path.Combine(directory, "webfont.txt"),
                        entityPrefix + new string(' ', 43 - entityPrefix.Length) + "”   \"     close double quote\n",
                        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                    File.AppendAllText(
                        Path.Combine(directory, "CIDE.Z"),
                        "\n<p><ent>quote</ent><pos>n.</pos><def>letter <rdquo/x</def><br/\n</p>");

                    IReadOnlyList<string> files = GcideCorpusReader.GetLetterFiles(directory);
                    Program.Assert(files.Count == 26 && Path.GetFileName(files[0]) == "CIDE.A" &&
                                   Path.GetFileName(files[^1]) == "CIDE.Z",
                        "The corpus reader should require and order the complete A-to-Z letter file set.");
                    List<GcideParsedEntry> entries = GcideCorpusReader.ReadEntries(directory).ToList();
                    Program.AssertEqual(27, entries.Count,
                        "The letter files should produce all entries including the special-character case.");
                    Program.Assert(entries.Take(26).Select(entry => entry.Headwords.Single().Text)
                            .SequenceEqual(Enumerable.Range('A', 26).Select(letter => ((char)letter) + " word")),
                        "Canonical ent values should be parsed from the actual CIDE paragraph format.");
                    Program.Assert(entries.Take(26).All(entry => entry.Headwords.Single().PartOfSpeech.PartOfSpeech == PartOfSpeech.Noun &&
                                                                  entry.Definitions.Single() == "meaning & usage") &&
                                   entries[^1].Definitions.Single() == "letter ”x",
                        "The reader should repair legacy br/ tags and bare ampersands before using the XML entry parser: " +
                        string.Join(" | ", entries.Skip(25).Select(entry => entry.Headwords.Single().Text + ":" +
                            string.Join(",", entry.Definitions))));
                    Program.Assert(GcideCorpusReader.ComputeCorpusSha256(directory) ==
                                   GcideCorpusReader.ComputeCorpusSha256(directory),
                        "The aggregate corpus hash should be deterministic for an unchanged letter-file set.");
                }
                finally
                {
                    if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
                }
            };
        }

        private static Action SyntheticImportWritesManifest()
        {
            return () =>
            {
                string directory = Path.Combine(Path.GetTempPath(), "open-lrd-gcide-pipeline-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                string manifestPath = Path.Combine(directory, "manifest.json");
                LRD_Core core = LRD_Core.Instance;
                core.ResetCore();
                core.InitializeCore();
                try
                {
                    GcideParsedEntry[] entries =
                    {
                        GcideEntryParser.Parse("<entry><ent>cat</ent><ent>Cat</ent><pos>n.</pos><def>small feline</def><def>domestic animal</def></entry>"),
                        GcideEntryParser.Parse("<entry><ent>cats</ent><pos>n. pl.</pos><def>plural of cat</def></entry>"),
                        GcideEntryParser.Parse("<entry><ent>cat dog</ent><pos>v. t. &amp; i.</pos><def>synthetic phrase definition</def></entry>"),
                        GcideEntryParser.Parse("<entry><ent>mystery</ent><pos>rare.</pos><def>must not be trusted</def></entry>")
                    };
                    Guid crossLinkSenseId = Guid.NewGuid();
                    var crossLinker = new GcideA12CrossLinker(
                        BuildVocabulary(), TestSha256, crossLinkSenseId, batchSize: 2);

                    using var cancellationSource = new CancellationTokenSource();
                    bool cancelledAfterDurableBatch = false;
                    try
                    {
                        _ = GcideImportPipeline.Run(
                            core,
                            entries,
                            crossLinker,
                            TestGcideSha256,
                            manifestPath,
                            batchSize: 2,
                            cancellationToken: cancellationSource.Token,
                            progress: new CancelAfterEntryCountProgress(cancellationSource, 2));
                    }
                    catch (OperationCanceledException)
                    {
                        cancelledAfterDurableBatch = true;
                    }
                    Program.Assert(cancelledAfterDurableBatch,
                        "Cancellation requested after a batch should stop before processing the next batch.");
                    using (JsonDocument partialManifest = JsonDocument.Parse(File.ReadAllText(manifestPath)))
                    {
                        Program.Assert(partialManifest.RootElement.GetProperty("NextEntryIndex").GetInt32() == 2 &&
                                       !partialManifest.RootElement.GetProperty("IsComplete").GetBoolean(),
                            "The durable sidecar manifest should record the completed batch cursor before cancellation.");
                    }
                    bool changedBatchSizeRejected = false;
                    try
                    {
                        _ = GcideImportPipeline.Run(
                            core, entries, crossLinker, TestGcideSha256, manifestPath, batchSize: 3, resume: true);
                    }
                    catch (InvalidDataException)
                    {
                        changedBatchSizeRejected = true;
                    }
                    Program.Assert(changedBatchSizeRejected,
                        "Resume must reject a batch-size change instead of interpreting the saved cursor differently.");

                    core.ResetCore();
                    core.InitializeCore();
                    GcideImportManifest manifest = GcideImportPipeline.Run(
                        core, entries, crossLinker, TestGcideSha256, manifestPath, batchSize: 2, resume: true);

                    Program.Assert(manifest.ParsedEntryCount == 4 && manifest.ParsedHeadwordCount == 5,
                        "The manifest should count every parsed entry/headword before POS gating.");
                    Program.Assert(manifest.IsComplete && manifest.NextEntryIndex == entries.Length &&
                                   manifest.LastCompletedBatchIndex == 1 && manifest.GroupCount == 2,
                        "The resumed manifest should identify both committed batches and the complete cursor.");
                    Program.Assert(manifest.TrustedHeadwordCount == 4 && manifest.UnknownPosHeadwordCount == 1,
                        "Only recognized POS values should pass the synthetic trust gate.");
                    Program.Assert(manifest.TrustedWordCount == 5 && manifest.TrustedSentenceCount == 1,
                        "Single-word entries should create words and the multi-word entry should create constituent words plus a sentence.");
                    Program.Assert(manifest.ParsedDefinitionCount == 5 && manifest.StoredDefinitionCount == 7,
                        "Definitions from a shared multi-headword entry should be attached to each headword usage, including unknown-POS records.");
                    Program.Assert(manifest.A12Overlap is { HeadwordCount: 5, ExactTokenMatches: 1, VariantTokenMatches: 1,
                                                            UnmatchedSingleWordHeadwords: 2, MultiSubwordHeadwords: 2,
                                                            MultiWordHeadwords: 1 },
                        $"Overlap reporting should include all parsed headwords, including the POS-rejected one. Actual: " +
                        $"{manifest.A12Overlap?.HeadwordCount}/{manifest.A12Overlap?.ExactTokenMatches}/" +
                        $"{manifest.A12Overlap?.VariantTokenMatches}/{manifest.A12Overlap?.UnmatchedSingleWordHeadwords}/" +
                        $"{manifest.A12Overlap?.MultiSubwordHeadwords}/{manifest.A12Overlap?.MultiWordHeadwords}");
                    Program.Assert(manifest.PosMappings.Any(item => item.RawPos == "rare." &&
                                                                    item.MappedPos == nameof(PartOfSpeech.Unknown) &&
                                                                    !item.IsRecognized && item.HeadwordCount == 1),
                        "The manifest should retain the raw unknown POS and its rejected count.");

                    List<Guid> importedWords = core.GetTrustedWordsBySenseID(manifest.SharedSenseId);
                    Program.AssertEqual(5, importedWords.Count,
                        "The shared GCIDE sense should contain all trusted word constituents.");
                    Program.Assert(!importedWords.Any(id => core.GetTextFromWordID(id) == "mystery"),
                        "A headword with an unrecognized POS must not enter the trusted word dictionary.");
                    foreach (Guid wordId in importedWords)
                    {
                        string text = core.GetTextFromWordID(wordId);
                        if (text is not ("cat" or "Cat" or "cats" or "dog")) continue;
                        PartOfSpeech partOfSpeech = core.GetTrustedWordBox(wordId)!.GetPartOfSpeech()!.Value;
                        string expectedKey = GcideImportPipeline.GetWordClusterKey(partOfSpeech);
                        Node? wordNode = core.GetTrustedNodeByTarget(NodeTargetKind.Word, wordId);
                        string actualKey = wordNode is null ? "<no-node>" : core.GetNodeRepresentationByNodeId(wordNode.GetNodeID())?.GetClusterKey() ?? "<null>";
                        Program.Assert(wordNode is not null && actualKey == expectedKey,
                            $"GCIDE word '{text}' ({partOfSpeech}) should persist cluster key '{expectedKey}', actual '{actualKey}'.");
                    }
                    Guid phraseSentenceId = core.GetTrustedSentencesBySenseID(manifest.SharedSenseId).Single();
                    Node? phraseNode = core.GetTrustedNodeByTarget(NodeTargetKind.Sentence, phraseSentenceId);
                    Program.Assert(phraseNode is not null &&
                                   core.GetNodeRepresentationByNodeId(phraseNode.GetNodeID())?.GetClusterKey() == "gcide:initial:c",
                        "A multi-word GCIDE headword should persist its initial-letter cluster key.");
                    Guid catsWordId = importedWords.First(id => core.GetTextFromWordID(id) == "cats");
                    Node catsNode = core.GetTrustedNodeByTarget(NodeTargetKind.Word, catsWordId)!;
                    Program.Assert(core.SetNodeClusterKey(catsNode.GetNodeID(), null) &&
                                   GcideImportPipeline.ApplyClusterKeys(core, manifest.SharedSenseId) >= importedWords.Count,
                        "The Step 8 backfill helper should restore missing GCIDE cluster keys.");
                    Program.Assert(core.GetNodeRepresentationByNodeId(catsNode.GetNodeID())?.GetClusterKey() == "gcide:pos:noun",
                        "The backfill helper should restore the POS cluster key without changing the word identity.");
                    IReadOnlyDictionary<string, int> clusterCounts = core.GetPersistedClusterCounts();
                    Program.Assert(clusterCounts.TryGetValue("gcide:pos:noun", out int nounCount) && nounCount > 0 &&
                                   clusterCounts.TryGetValue("gcide:pos:verb", out int verbCount) && verbCount > 0 &&
                                   clusterCounts.TryGetValue("gcide:initial:c", out int initialCount) && initialCount == 1,
                        "The persisted cluster summary should count every assigned GCIDE word and sentence key.");
                    Program.Assert(core.GetTrustedUsageIds().Any(id =>
                            core.GetTrustedUsageBox(id)!.GetDefinitions().Contains("must not be trusted", StringComparer.Ordinal)),
                        "An unknown-POS entry should still retain its definitions on a trusted UsageBox.");
                    Program.Assert(core.GetTrustedSymbolsBySenseID(manifest.SharedSenseId)
                            .Select(id => core.GetTrustedSymbolBox(id)!.GetSymbolChar())
                            .Contains('m'),
                        "An unknown-POS entry should still trust and share its character symbols.");
                    Program.AssertEqual(1, core.GetTrustedSentencesBySenseID(manifest.SharedSenseId).Count,
                        "The accepted multi-word headword should be represented by one trusted sentence.");
                    SourceBox source = core.GetTrustedSourceBox(manifest.SourceId) ??
                                       throw new InvalidOperationException("The GCIDE provenance source should be trusted.");
                    Program.Assert(source.GetSourceName() == "GCIDE 0.54" &&
                                   source.GetGroupingIDs()!.SequenceEqual(manifest.GroupIds),
                        "The GCIDE source should own the deterministic per-batch groups in manifest order.");
                    Program.Assert(GcideA12CrossLinker.TryFindGcideSenseId(core) == manifest.SharedSenseId,
                        "Automatic chaining should discover the shared GCIDE sense from the imported source.");
                    Program.Assert(core.GetTrustedGroupBox(manifest.GroupIds[1])!.GetSentences()!.Count == 1,
                        "The second batch's group should contain its trusted multi-word sentence.");

                    var usageIds = importedWords
                        .Select(id => core.GetTrustedWordBox(id)!.GetUsageID() ??
                                     throw new InvalidOperationException("Imported trusted words must reference a UsageBox."))
                        .Distinct()
                        .ToArray();
                    Program.AssertEqual(4, usageIds.Length,
                        "The trusted-word subset should reference the four recognized-POS usages.");
                    Program.AssertEqual(6, usageIds.Sum(id => core.GetTrustedUsageBox(id)!.GetDefinitionCount()),
                        "Recognized headword definitions should persist on their trusted UsageBox records.");

                    using JsonDocument document = JsonDocument.Parse(File.ReadAllText(manifestPath));
                    JsonElement root = document.RootElement;
                    Program.Assert(root.GetProperty("UnknownPosHeadwordCount").GetInt32() == 1 &&
                                   root.GetProperty("StoredDefinitionCount").GetInt32() == 7,
                        "The atomically written JSON manifest should include the trust and definition counts.");
                    Program.Assert(root.GetProperty("A12Overlap").GetProperty("MultiSubwordHeadwords").GetInt32() == 2,
                        "The JSON manifest should persist A12 overlap counts.");

                    int trustedWordCountBeforeRepeat = core.GetTrustedWordsBySenseID(manifest.SharedSenseId).Count;
                    _ = GcideImportPipeline.Run(
                        core, entries, crossLinker, TestGcideSha256, manifestPath, batchSize: 2, resume: true);
                    Program.AssertEqual(trustedWordCountBeforeRepeat, core.GetTrustedWordsBySenseID(manifest.SharedSenseId).Count,
                        "Re-running the same deterministic synthetic batch should not add duplicate trusted words.");
                }
                finally
                {
                    core.ResetCore();
                    if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
                }
            };
        }

        private static Action ParsesGcideEntryXml()
        {
            return () =>
            {
                const string multiHeadwordXml = """
                    <entry>
                      <ent>  alpha
                        beta </ent>
                      <ent>Gamma</ent>
                      <hw>Ignored-Fallback</hw>
                      <pos> a. &amp; n. </pos>
                      <def>Main <as>included <i>nested</i></as> <q>quote omitted</q><qex>example omitted</qex>
                        <xex>cross-reference omitted</xex><source>source omitted</source><pr>pronunciation omitted</pr>
                        <ety>etymology omitted</ety><fld>field omitted</fld><pos>nested verb omitted</pos> tail
                        <!-- XML comment omitted -->
                      </def>
                      <def>Second <as>definition text</as></def>
                    </entry>
                    """;

                GcideParsedEntry parsed = GcideEntryParser.Parse(multiHeadwordXml);
                Program.Assert(parsed.Headwords.Count == 2 &&
                               parsed.Headwords.Select(headword => headword.Text)
                                   .SequenceEqual(new[] { "alpha beta", "Gamma" }),
                    "All canonical ent headwords should be whitespace-normalized and share the entry data.");
                Program.Assert(parsed.Headwords.All(headword => !headword.UsedHwFallback &&
                                                                  headword.PartOfSpeech.RawValue == "a. & n." &&
                                                                  headword.PartOfSpeech.PartOfSpeech == PartOfSpeech.Adjective &&
                                                                  headword.PartOfSpeech.IsRecognized),
                    "Parsed headwords should carry the raw POS and the first recognized compound mapping.");
                Program.Assert(parsed.Definitions.SequenceEqual(new[]
                    {
                        "Main included nested tail",
                        "Second definition text"
                    }),
                    "Definitions should include nested as text, strip excluded markup/comments, and collapse whitespace.");

                GcideParsedEntry fallback = GcideEntryParser.Parse(
                    "<entry><hw>Aa*ron\"ic</hw><hw>Aard\"-wolf</hw><pos>n.</pos><def>word</def></entry>");
                Program.Assert(fallback.Headwords.Count == 2 &&
                               fallback.Headwords.Select(headword => headword.Text)
                                   .SequenceEqual(new[] { "Aaronic", "Aard-wolf" }) &&
                               fallback.Headwords.All(headword => headword.UsedHwFallback),
                    "When ent is absent, hw fallback should strip known pronunciation markers but preserve a real hyphen.");

                GcideParsedEntry absentPos = GcideEntryParser.Parse(
                    "<entry><ent>unclassified</ent><pos>rare. class</pos><def>text</def></entry>");
                Program.Assert(absentPos.Headwords.Single().PartOfSpeech.PartOfSpeech == PartOfSpeech.Unknown &&
                               !absentPos.Headwords.Single().PartOfSpeech.IsRecognized &&
                               absentPos.Headwords.Single().PartOfSpeech.RawValue == "rare. class",
                    "Unknown raw POS values should be retained and reported as non-recognized rather than trusted classification.");

                GcideParsedEntry noPos = GcideEntryParser.Parse("<entry><ent>no pos</ent><def>text</def></entry>");
                Program.Assert(noPos.Headwords.Single().PartOfSpeech.RawValue is null &&
                               noPos.Headwords.Single().PartOfSpeech.PartOfSpeech == PartOfSpeech.Unknown &&
                               !noPos.Headwords.Single().PartOfSpeech.IsRecognized,
                    "Entries without a POS element should remain Unknown for importer trust gating.");

                GcideParsedEntry nestedPos = GcideEntryParser.Parse(
                    "<entry><ent>spoke</ent><def><pos>pret.</pos>past form</def></entry>");
                Program.Assert(nestedPos.Headwords.Single().PartOfSpeech.RawValue == "pret." &&
                               nestedPos.Headwords.Single().PartOfSpeech.PartOfSpeech == PartOfSpeech.Verb &&
                               nestedPos.Definitions.Single() == "past form",
                    "A legacy nested POS should classify the headword while remaining excluded from definition text.");

                string repairedLegacy = GcideCorpusReader.RepairLegacyMarkup(
                    "<ent>fish & chips</ent><br/\r\n<pos>a. & n.</pos><def>fish & chips</def>");
                GcideParsedEntry legacy = GcideEntryParser.Parse("<entry>" + repairedLegacy + "</entry>");
                Program.Assert(legacy.Headwords.Single().Text == "fish & chips" &&
                               legacy.Headwords.Single().PartOfSpeech.PartOfSpeech == PartOfSpeech.Adjective &&
                               legacy.Definitions.Single() == "fish & chips",
                    "Legacy CIDE bare ampersands and unterminated br/ tags should be repaired before XML entry parsing.");
            };
        }

        private static Action MapsGcidePartOfSpeechCodes()
        {
            return () =>
            {
                (string Raw, PartOfSpeech Expected)[] mappings =
                {
                    ("n.", PartOfSpeech.Noun),
                    ("prop. n.", PartOfSpeech.Noun),
                    ("n. pl.", PartOfSpeech.Noun),
                    ("v.", PartOfSpeech.Verb),
                    ("v. t.", PartOfSpeech.Verb),
                    ("v. i.", PartOfSpeech.Verb),
                    ("v. t. & i.", PartOfSpeech.Verb),
                    ("a.", PartOfSpeech.Adjective),
                    ("adj.", PartOfSpeech.Adjective),
                    ("adj. prenom.", PartOfSpeech.Adjective),
                    ("comp.", PartOfSpeech.Adjective),
                    ("superl.", PartOfSpeech.Adjective),
                    ("adv.", PartOfSpeech.Adverb),
                    ("pron.", PartOfSpeech.Pronoun),
                    ("prep.", PartOfSpeech.Preposition),
                    ("conj.", PartOfSpeech.Conjunction),
                    ("interj.", PartOfSpeech.Interjection),
                    ("p. pr. & vb. n.", PartOfSpeech.Verb),
                    ("imp. & p. p.", PartOfSpeech.Verb),
                    ("p. p.", PartOfSpeech.Verb),
                    ("pret.", PartOfSpeech.Verb),
                    ("3d sing. pres.", PartOfSpeech.Verb),
                    ("a. & n.", PartOfSpeech.Adjective),
                    ("adv. & a.", PartOfSpeech.Adverb),
                    ("unknown & n.", PartOfSpeech.Noun)
                };

                foreach ((string raw, PartOfSpeech expected) in mappings)
                {
                    GcidePartOfSpeechMapping mapping = GcidePartOfSpeechMapper.Map(raw);
                    Program.Assert(mapping.IsRecognized && mapping.PartOfSpeech == expected,
                        $"GCIDE POS '{raw}' should map to {expected}.");
                    Program.Assert(mapping.RawValue == raw,
                        $"GCIDE POS '{raw}' should be retained verbatim for the import manifest.");
                }

                GcidePartOfSpeechMapping trimmed = GcidePartOfSpeechMapper.Map("  ADJ.  ");
                Program.Assert(trimmed.IsRecognized && trimmed.PartOfSpeech == PartOfSpeech.Adjective &&
                               trimmed.RawValue == "  ADJ.  " && trimmed.MatchedCode == "ADJ.",
                    "Matching should trim and ignore case without losing the raw POS value.");
                GcidePartOfSpeechMapping firstCompound = GcidePartOfSpeechMapper.Map("v. t. & i.");
                Program.Assert(firstCompound.MatchedCode == "v. t.",
                    "Compound POS values should retain the first recognized component as the match basis.");
                GcidePartOfSpeechMapping compoundAlias = GcidePartOfSpeechMapper.Map("p. pr. & vb. n.");
                Program.Assert(compoundAlias.IsRecognized && compoundAlias.PartOfSpeech == PartOfSpeech.Verb,
                    "Explicit compound aliases should still map when their individual components are not aliases.");

                foreach (string? unknown in new string?[] { null, string.Empty, "   ", "particle", "n" })
                {
                    GcidePartOfSpeechMapping mapping = GcidePartOfSpeechMapper.Map(unknown);
                    Program.Assert(!mapping.IsRecognized && mapping.PartOfSpeech == PartOfSpeech.Unknown &&
                                   mapping.RawValue == unknown && mapping.MatchedCode is null,
                        "Missing or unsupported POS values should remain Unknown and retain their raw input.");
                }
            };
        }

        private static Action AnalyzeOverlapReportsCounts()
        {
            return () =>
            {
                var linker = new GcideA12CrossLinker(
                    BuildVocabulary(), TestSha256, Guid.NewGuid(), batchSize: 2);
                string[] headwords = { "cat", "Cat", "dog", "cats", "cat dog", " " };
                GcideA12OverlapReport report = linker.AnalyzeOverlap(headwords);

                Program.Assert(report.HeadwordCount == 6 && report.EmptyHeadwordCount == 1,
                    "The report should account for all input records and separately count blank headwords.");
                Program.Assert(report.ExactTokenMatches == 1,
                    "The exact decoded single-token surface should be counted once.");
                Program.Assert(report.VariantTokenMatches == 2,
                    "Case-only and leading-space token variants should be counted as variants.");
                Program.Assert(report.UnmatchedSingleWordHeadwords == 1 && report.MultiSubwordHeadwords == 1,
                    "An unmatched single-word headword should be counted and classified by its encoded token count.");
                Program.Assert(report.MultiWordHeadwords == 1,
                    "A multi-word headword should be reported separately instead of being treated as a single word.");
                Program.Assert(report.IndexedTokenCount > 0,
                    "The report should disclose the usable token-surface index size.");

                GcideA12OverlapReport repeated = linker.AnalyzeOverlap(headwords);
                Program.Assert(report.HeadwordCount == repeated.HeadwordCount &&
                               report.ExactTokenMatches == repeated.ExactTokenMatches &&
                               report.VariantTokenMatches == repeated.VariantTokenMatches &&
                               report.MultiSubwordHeadwords == repeated.MultiSubwordHeadwords,
                    "Running analysis twice should produce stable counts without changing graph/store state.");

                bool cancellationObserved = false;
                try
                {
                    _ = linker.AnalyzeOverlap(headwords, new CancellationToken(canceled: true));
                }
                catch (OperationCanceledException)
                {
                    cancellationObserved = true;
                }
                Program.Assert(cancellationObserved,
                    "The vocabulary indexing/analysis pass should honor cancellation before doing work.");
            };
        }

        private static Action CrossLinkWiresExactVariantAndSubwordLinks()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                core.ResetCore();
                core.InitializeCore();
                try
                {
                    Fixture fixture = BuildFixture(core);
                    GcideA12CrossLinkResult result = CreateLinker(fixture).CrossLink(core);

                    Program.Assert(result.GcideWordCount == 4, "Every GCIDE word should be inspected.");
                    Program.Assert(result.IndexedTokenCount == 131,
                        "The surface index should keep printable and merged tokens and skip byte-hex fallbacks and specials.");
                    Program.Assert(result.ExactMatches == 1, "One headword should match a token exactly.");
                    Program.Assert(result.VariantMatches == 2, "One case variant and one leading-space variant should match.");
                    Program.Assert(result.SubwordHeadwordCount == 1,
                        "Only the unmatched single-word headword should be encoded.");
                    Program.Assert(result.SubwordLinks == 2,
                        "The two constituent tokens should each link to the unmatched headword.");
                    Program.Assert(result.SkippedLinks == 0, "A first pass should not skip any link.");
                    Program.Assert(!result.WasAlreadyImported, "A first pass should report new links.");

                    List<NodeLink> synonyms = core.GetAllTrustedLinks(NodeRelationType.Synonym);
                    Program.Assert(synonyms.Count == 6,
                        "Three synonym assertions should store both directions.");
                    Program.Assert(synonyms.Count(link => link.Label == "lexicon_match:exact") == 2,
                        "The exact match should store a forward and reverse link.");
                    Program.Assert(synonyms.Count(link => link.Label == "lexicon_match:variant") == 4,
                        "Each variant match should store a forward and reverse link.");

                    Guid gcideCatNode = NodeId(core, fixture.GcideWordIds["cat"]);
                    Guid tokenCatNode = NodeId(core, fixture.A12.TokenWordIds[CatTokenId]);
                    NodeLink exact = synonyms.Single(link =>
                        link.SourceNodeId == gcideCatNode && link.TargetNodeId == tokenCatNode);
                    Program.Assert(exact.Weight == 1.0 && exact.Label == "lexicon_match:exact",
                        "The exact link should carry full confidence.");
                    Program.Assert(exact.Provenance.Origin == NodeLinkOrigin.Import &&
                                   exact.Provenance.Author == "GcideA12CrossLinker" &&
                                   exact.Provenance.AssertedAt == DateTimeOffset.UnixEpoch,
                        "Cross-links should use deterministic import provenance.");

                    Guid gcideDogNode = NodeId(core, fixture.GcideWordIds["dog"]);
                    Guid tokenSpaceDogNode = NodeId(core, fixture.A12.TokenWordIds[SpaceDogTokenId]);
                    NodeLink leadingSpace = synonyms.Single(link =>
                        link.SourceNodeId == gcideDogNode && link.TargetNodeId == tokenSpaceDogNode);
                    Program.Assert(leadingSpace.Weight == 0.95 && leadingSpace.Label == "lexicon_match:variant",
                        "A leading-space token should be a variant match at reduced confidence.");

                    Guid gcideCatVariantNode = NodeId(core, fixture.GcideWordIds["Cat"]);
                    NodeLink caseVariant = synonyms.Single(link =>
                        link.SourceNodeId == gcideCatVariantNode && link.TargetNodeId == tokenCatNode);
                    Program.Assert(caseVariant.Weight == 0.95 && caseVariant.Label == "lexicon_match:variant",
                        "A case-only token should be a variant match at reduced confidence.");

                    List<NodeLink> tokenizes = core.GetAllTrustedLinks(NodeRelationType.PartOf)
                        .Where(link => link.Label!.StartsWith("tokenizes_to:", StringComparison.Ordinal))
                        .ToList();
                    Program.Assert(tokenizes.Count == 2, "The unmatched headword should contribute two token links.");
                    Guid gcideCatsNode = NodeId(core, fixture.GcideWordIds["cats"]);
                    Guid tokenSNode = NodeId(core, fixture.A12.TokenWordIds[ByteSTokenId]);
                    Program.Assert(tokenizes.All(link => link.TargetNodeId == gcideCatsNode && link.Weight == 0.5),
                        "Every constituent token should point at the headword with 1/subwordCount weight.");
                    Program.Assert(tokenizes.Select(link => link.SourceNodeId).ToHashSet()
                            .SetEquals(new[] { tokenCatNode, tokenSNode }),
                        "The encoded headword should resolve to the cat and s tokens.");
                    Program.Assert(tokenizes.Select(link => link.Label).ToHashSet()
                            .SetEquals(new[] { "tokenizes_to:0", "tokenizes_to:1" }),
                        "Each constituent token should carry its index label.");
                }
                finally
                {
                    core.ResetCore();
                }
            };
        }

        private static Action CrossLinkIsIdempotent()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                core.ResetCore();
                core.InitializeCore();
                try
                {
                    Fixture fixture = BuildFixture(core);
                    GcideA12CrossLinker linker = CreateLinker(fixture);
                    linker.CrossLink(core);
                    GcideA12CrossLinkResult second = linker.CrossLink(core);

                    Program.Assert(second.WasAlreadyImported, "The second pass should report no new work.");
                    Program.Assert(second.ExactMatches == 0 && second.VariantMatches == 0 && second.SubwordLinks == 0,
                        "The second pass should add no lexical or subword links.");
                    Program.Assert(second.SkippedLinks == 5,
                        "The second pass should skip the three synonym assertions and two subword links.");
                    Program.Assert(core.GetAllTrustedLinks(NodeRelationType.Synonym).Count == 6,
                        "Re-running should not duplicate synonym links.");
                    Program.Assert(core.GetAllTrustedLinks(NodeRelationType.PartOf)
                            .Count(link => link.Label!.StartsWith("tokenizes_to:", StringComparison.Ordinal)) == 2,
                        "Re-running should not duplicate subword links.");
                }
                finally
                {
                    core.ResetCore();
                }
            };
        }

        private static Action CrossLinksRoundTripThroughDiskStore()
        {
            return () =>
            {
                string directory = Path.Combine(Path.GetTempPath(), "open-lrd-gcide-a12-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                LRD_Core core = LRD_Core.Instance;
                core.ResetCore();
                core.InitializeCore();
                try
                {
                    Fixture fixture = BuildFixture(core);
                    CreateLinker(fixture).CrossLink(core);
                    int nodeCount = core.GetTrustedNodeCount();
                    core.StreamTrustedDictionariesToDisk(directory);

                    core.ResetCore();
                    core.InitializeCore();
                    core.StreamTrustedDictionariesFromDisk(directory);
                    core.ValidateDiskStore();

                    Program.Assert(core.GetTrustedNodeCount() == nodeCount, "Reload should preserve the exact node count.");
                    Program.Assert(core.GetTrustedWordsBySenseID(fixture.GcideSenseId).Count == 4,
                        "Reload should preserve every GCIDE word.");
                    Program.Assert(core.GetAllTrustedLinks(NodeRelationType.Synonym).Count == 6,
                        "Reload should preserve all synonym links.");

                    List<NodeLink> tokenizes = core.GetAllTrustedLinks(NodeRelationType.PartOf)
                        .Where(link => link.Label!.StartsWith("tokenizes_to:", StringComparison.Ordinal))
                        .ToList();
                    Program.Assert(tokenizes.Count == 2, "Reload should preserve both subword links.");
                    Program.Assert(tokenizes.All(link => link.Weight == 0.5 &&
                                                         link.Provenance.AssertedAt == DateTimeOffset.UnixEpoch),
                        "Reload should preserve subword weights and deterministic provenance.");

                    Guid catWordId = fixture.GcideWordIds["cat"];
                    Guid catNode = NodeId(core, catWordId);
                    NodeLink exact = core.GetAllTrustedLinks(NodeRelationType.Synonym)
                        .Single(link => link.SourceNodeId == catNode && link.Label == "lexicon_match:exact");
                    Program.Assert(exact.Weight == 1.0, "Reload should preserve the exact link weight.");
                }
                finally
                {
                    core.ResetCore();
                    if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
                }
            };
        }

        private static GcideA12CrossLinker CreateLinker(Fixture fixture) =>
            new GcideA12CrossLinker(
                fixture.Vocab, TestSha256, fixture.GcideSenseId, batchSize: 2, tokenWordIds: fixture.A12.TokenWordIds);

        private static Guid NodeId(LRD_Core core, Guid wordId)
        {
            Node? node = core.GetTrustedNodeByTarget(NodeTargetKind.Word, wordId);
            if (node == null)
            {
                throw new InvalidOperationException($"Word {wordId} has no trusted node.");
            }
            return node.GetNodeID();
        }

        private static Fixture BuildFixture(LRD_Core core)
        {
            VocabData vocab = BuildVocabulary();
            A12VocabImportResult a12 = new A12VocabImporter(vocab, TestSha256, "phi-test.a12", batchSize: 4).Import(core);

            Guid gcideSenseId = Guid.NewGuid();
            Guid gcideUsageId = Guid.NewGuid();
            Program.Assert(core.AddTrustedSense(new SenseBox(gcideSenseId)), "The GCIDE sense should be trusted.");
            Program.Assert(core.AddTrustedUsage(new UsageBox(gcideUsageId)), "The GCIDE usage should be trusted.");

            Dictionary<string, Guid> gcideWordIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
            foreach ((string text, PartOfSpeech partOfSpeech) in new[]
                     {
                         ("cat", PartOfSpeech.Noun),
                         ("Cat", PartOfSpeech.Noun),
                         ("dog", PartOfSpeech.Noun),
                         ("cats", PartOfSpeech.Noun)
                     })
            {
                gcideWordIds.Add(text, AddGcideWord(core, gcideSenseId, gcideUsageId, text, partOfSpeech));
            }

            return new Fixture(vocab, a12, gcideSenseId, gcideUsageId, gcideWordIds);
        }

        private static Guid AddGcideWord(
            LRD_Core core,
            Guid senseId,
            Guid usageId,
            string text,
            PartOfSpeech partOfSpeech)
        {
            List<Guid> symbols = new List<Guid>(text.Length);
            foreach (char c in text)
            {
                SymbolBox candidate = core.GetNewSymbolBox(c, senseId);
                if (core.GetTrustedSymbolBox(candidate.GetSymbolID()) == null &&
                    !core.AddTrustedSymbol(candidate))
                {
                    throw new InvalidOperationException($"The GCIDE symbol U+{(int)c:X4} could not be trusted.");
                }
                symbols.Add(candidate.GetSymbolID());
            }

            WordBox word = core.GetNewWordBox(symbols, senseId, usageId, partOfSpeech);
            if (core.GetTrustedWordBox(word.GetWordID()) == null && !core.AddTrustedWord(word))
            {
                throw new InvalidOperationException($"The GCIDE word '{text}' could not be trusted.");
            }
            return word.GetWordID();
        }

        private static VocabData BuildVocabulary()
        {
            List<string> tokens = new List<string>(260);
            for (int b = 0; b < 256; b++)
            {
                tokens.Add(ByteLevelTokenizer.ByteToken((byte)b));
            }
            string cat = ByteLevelTokenizer.ByteToken((byte)'c') + ByteLevelTokenizer.ByteToken((byte)'a') +
                         ByteLevelTokenizer.ByteToken((byte)'t');
            tokens.Add(cat);
            tokens.Add(ByteLevelTokenizer.ByteToken((byte)' ') + cat);
            tokens.Add(ByteLevelTokenizer.ByteToken((byte)' ') + ByteLevelTokenizer.ByteToken((byte)'d') +
                       ByteLevelTokenizer.ByteToken((byte)'o') + ByteLevelTokenizer.ByteToken((byte)'g'));
            tokens.Add("<|endoftext|>");

            List<(string Left, string Right)> merges = new List<(string Left, string Right)>
            {
                (ByteLevelTokenizer.ByteToken((byte)'c'), ByteLevelTokenizer.ByteToken((byte)'a')),
                (ByteLevelTokenizer.ByteToken((byte)'c') + ByteLevelTokenizer.ByteToken((byte)'a'),
                    ByteLevelTokenizer.ByteToken((byte)'t'))
            };
            return new VocabData(tokens, merges, bos: SpecialTokenId, eos: SpecialTokenId, pad: -1, unk: -1);
        }

        private sealed class CancelAfterEntryCountProgress : IProgress<GcideImportProgress>
        {
            private readonly CancellationTokenSource cancellationSource;
            private readonly int cancelAtNextEntryIndex;

            public CancelAfterEntryCountProgress(CancellationTokenSource cancellationSource, int cancelAtNextEntryIndex)
            {
                this.cancellationSource = cancellationSource;
                this.cancelAtNextEntryIndex = cancelAtNextEntryIndex;
            }

            public void Report(GcideImportProgress value)
            {
                if (value.NextEntryIndex >= cancelAtNextEntryIndex) cancellationSource.Cancel();
            }
        }

        private sealed class Fixture
        {
            public Fixture(
                VocabData vocab,
                A12VocabImportResult a12,
                Guid gcideSenseId,
                Guid gcideUsageId,
                Dictionary<string, Guid> gcideWordIds)
            {
                Vocab = vocab;
                A12 = a12;
                GcideSenseId = gcideSenseId;
                GcideUsageId = gcideUsageId;
                GcideWordIds = gcideWordIds;
            }

            public VocabData Vocab { get; }

            public A12VocabImportResult A12 { get; }

            public Guid GcideSenseId { get; }

            public Guid GcideUsageId { get; }

            public Dictionary<string, Guid> GcideWordIds { get; }
        }
    }
}
