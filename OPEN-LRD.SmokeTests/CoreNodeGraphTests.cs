using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using OPEN_LRD.Foundations;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Skills;

namespace OPEN_LRD.SmokeTests
{
    internal static class CoreNodeGraphTests
    {
        private sealed record LexicalFixture(
            Guid SenseId,
            Guid UsageId,
            Guid SymbolId,
            Guid WordId,
            Guid SentenceId,
            Guid SenseNodeId,
            Guid UsageNodeId,
            Guid SymbolNodeId,
            Guid WordNodeId,
            Guid SentenceNodeId);

        internal static void RunAll(bool runFullScaleGate = false)
        {
            Program.Run("Foundation identity identifiers reject Guid.Empty", EmptyIdentityIdsAreRejected());
            Program.Run("Fresh core initializes stable default sources and groups", DefaultSourcesAreInitializedAndStable());
            Program.Run("Node presentations follow trusted and untrusted Node lifecycles", NodePresentationsFollowNodeLifecycle());
            Program.Run("GroupBox stores sentence IDs and snapshots", GroupBoxStoresSentenceIdsAndSnapshots());
            Program.Run("Trusted reverse and containment indexes", ReverseIndexesTrackTrustedIdentities());
            Program.Run("Trusted boxes create nodes and structural links", TrustedBoxesCreateNodesAndStructuralLinks());
            Program.Run("Untrusted node promotion preserves node identity", UntrustedNodePromotionPreservesNodeIdentity());
            Program.Run("Sentence subgraph promotion is atomic", SentenceSubgraphPromotionPromotesDependencies());
            Program.Run("Skills graph snapshots support graph algorithms", SkillsGraphSnapshotsSupportGraphAlgorithms());
            Program.Run("Subgraph identity collisions do not partially promote", SubgraphIdentityCollisionsAreAtomic());
            Program.Run("Trusted graph membership and link lifecycle are hardened", TrustedMembershipAndLinkLifecycleAreHardened());
            Program.Run("Reasoning links support provenance and validity queries", ReasoningLinksSupportProvenanceAndTimeQueries());
            Program.Run("Link path search, penalties, and outcome feedback (BP-4 to BP-6)", LinkPathSearchPenaltiesAndFeedback());
            Program.Run("Link path search matches exhaustive simple-path enumeration", LinkPathSearchMatchesExhaustiveEnumeration());
            Program.Run("Reasoning Cache final answers stage untrusted only and reject bad input", RcAnswerStagesUntrustedOnly());
            Program.Run("Link path search honors the hop limit, tie cap, and assertion-once rule", LinkPathSearchEdgeCases());
            Program.Run("Label ranking in path search (Step 2b)", LabelRankingInPathSearch());
            Program.Run("Imported vocabulary and lexical labels are excluded from path search by default", ImportedLabelsAreExcludedFromPathSearch());
            Program.Run("Paged link and by-target queries return deterministic pages", PagedLinkAndTargetQueriesAreDeterministic());
            Program.Run("Link removal keeps the skills graph synchronized", LinkRemovalKeepsSkillsGraphSynchronized());
            Program.Run("Feedback penalty cap, positive learning rate, and self-path", FeedbackPenaltyCapPositiveRateAndSelfPath());
            Program.Run("Feedback result reports post-update loss and weights", FeedbackResultReportsPostUpdateState());
            Program.Run("Partial link-removal rollback preserves learning state; complete removal clears it", LinkRemovalClearsFeedbackState());
            Program.Run("StageRcAnswer mid-stage failure removes its own additions", StageRcAnswerMidStageFailureRollsBack());
            Program.Run("Parallel edges tie separately; oversized MaxHops matches the bounded search", ParallelEdgesAndHopBoundSmall());
            Program.Run("Feedback updates all tied paths and shared assertions once", FeedbackUpdatesTiedPathsOnce());
            Program.Run("Feedback commit failure leaves weights, costs, and logits unchanged", FeedbackCommitFailureLeavesState());
            Program.Run("Repeated feedback reduces loss (T5.13)", RepeatedFeedbackReducesLoss());
            Program.Run("Reverse-stored synonym link is updated once (T5.11)", SynonymLinkUpdatedOnce());
            Program.Run("ResetCore clears logits and link costs (T5.16)", ResetCoreClearsFeedbackState());
            Program.Run("Conversation and function APIs return validated snapshots", ConversationAndFunctionApisAreHardened());
            Program.Run("Core assertion and checkpoint performance smoke baseline", CorePerformanceSmokeBaseline());
            if (runFullScaleGate)
            {
                Program.Run("Deterministic seeded 10k-node/100k-link scale calibration gate", RunSeededScaleCalibrationGate(10_000, 100_000));
                Program.Run("Worst-case search: tie-heavy layered and parallel-edge graphs", RunWorstCaseSearchBenchmark());
            }
        }

        private static Action DefaultSourcesAreInitializedAndStable()
        {
            return () =>
            {
                ResetCore();
                LRD_Core core = LRD_Core.Instance;
                core.InitializeCore();

                Dictionary<string, string[]> expectedGroups = new Dictionary<string, string[]>(StringComparer.Ordinal)
                {
                    ["Dictionary"] = new[] { "GCIDE" },
                    ["User"] = new[] { "TextBox", "FileLoad" },
                    ["Import"] = new[] { "FileLoad" },
                    ["Unknown"] = new[] { "TextBox", "FileLoad" }
                };
                Dictionary<string, SourceBox> sources = GetTrustedSourcesByName(core);
                Program.Assert(sources.Count == expectedGroups.Count &&
                    expectedGroups.Keys.All(sources.ContainsKey),
                    "Fresh initialization should create the four named default sources.");

                foreach (KeyValuePair<string, string[]> expected in expectedGroups)
                {
                    SourceBox source = sources[expected.Key];
                    List<Guid> groupIds = source.GetGroupingIDs()!;
                    string[] actualNames = groupIds
                        .Select(groupId => core.GetTrustedGroupBox(groupId)!.GetGroupingName()!)
                        .ToArray();
                    Program.Assert(actualNames.SequenceEqual(expected.Value),
                        $"Default source '{expected.Key}' should have its configured groups in order.");

                    Node sourceNode = core.GetTrustedNodeByTarget(
                        NodeTargetKind.Source, source.GetSourceID())!;
                    List<NodeLink> structuralLinks = core.GetOutgoingLinks(
                        sourceNode.GetNodeID(), NodeRelationType.ContainsGroup);
                    Guid[] linkedGroupIds = structuralLinks
                        .Where(link => link.Provenance.Origin == NodeLinkOrigin.Structural)
                        .Select(link => core.GetTrustedNode(link.TargetNodeId)!.GetTargetID())
                        .OrderBy(id => id)
                        .ToArray();
                    Program.Assert(linkedGroupIds.SequenceEqual(groupIds.OrderBy(id => id)),
                        $"Default source '{expected.Key}' should have canonical structural group links.");
                }

                Dictionary<string, Guid> initialIds = GetDefaultEntryIds(core, sources);
                Program.Assert(initialIds.Count == 10 && initialIds.Values.Distinct().Count() == 10,
                    "Every default source and group should have a unique stable identity.");

                core.ResetCore();
                core.InitializeCore();
                Dictionary<string, Guid> reinitializedIds = GetDefaultEntryIds(
                    core, GetTrustedSourcesByName(core));
                Program.Assert(initialIds.Count == reinitializedIds.Count &&
                    initialIds.All(entry => reinitializedIds.TryGetValue(entry.Key, out Guid id) && id == entry.Value),
                    "Default source and group identities should remain stable across reset and initialization.");
            };
        }

        private static Dictionary<string, SourceBox> GetTrustedSourcesByName(LRD_Core core)
        {
            return core.GetTrustedNodes(NodeTargetKind.Source)
                .Select(node => core.GetTrustedSourceBox(node.GetTargetID())!)
                .ToDictionary(source => source.GetSourceName()!, StringComparer.Ordinal);
        }

        private static Dictionary<string, Guid> GetDefaultEntryIds(
            LRD_Core core,
            IReadOnlyDictionary<string, SourceBox> sources)
        {
            Dictionary<string, Guid> ids = new Dictionary<string, Guid>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, SourceBox> entry in sources)
            {
                ids.Add($"source:{entry.Key}", entry.Value.GetSourceID());
                foreach (Guid groupId in entry.Value.GetGroupingIDs()!)
                {
                    string groupName = core.GetTrustedGroupBox(groupId)!.GetGroupingName()!;
                    ids.Add($"group:{entry.Key}:{groupName}", groupId);
                }
            }
            return ids;
        }

        private static Action EmptyIdentityIdsAreRejected()
        {
            return () =>
            {
                Guid senseId = Guid.NewGuid();
                Guid usageId = Guid.NewGuid();

                Program.AssertThrows<ArgumentException>(() => new SymbolBox(Guid.Empty, 'a'), "Symbol IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => new WordBox(Guid.Empty, senseId, usageId), "Word IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => new WordBox(senseId, usageId, new List<Guid> { Guid.Empty }), "Word symbol IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => new SentenceBox(Guid.Empty), "Sentence IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => new SentenceBox(senseId, Guid.NewGuid(), new List<Guid> { Guid.Empty }), "Sentence word IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => new SenseBox(Guid.Empty), "Sense IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => new UsageBox(Guid.Empty), "Usage IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => new UsageBox(usageId, new List<Guid> { Guid.Empty }), "Usage sentence IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => new GroupBox(Guid.Empty), "Group IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => new SourceBox(Guid.Empty), "Source IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => new FunctionBox(Guid.Empty, typeof(double)), "Function IDs cannot be empty.");

                SymbolBox symbol = new SymbolBox();
                WordBox word = new WordBox(senseId, usageId);
                SentenceBox sentence = new SentenceBox();
                Program.AssertThrows<ArgumentException>(() => symbol.SetSenseID(Guid.Empty), "Symbol sense IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => word.SetUsageID(Guid.Empty), "Word usage IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => word.SetSymbols(new List<Guid> { Guid.Empty }), "Word symbol IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => sentence.SetWords(new List<Guid> { Guid.Empty }), "Sentence word IDs cannot be empty.");
                Program.AssertThrows<ArgumentException>(() => sentence.SetSenseID(Guid.Empty), "Sentence sense IDs cannot be empty.");
            };
        }

        private static Action NodePresentationsFollowNodeLifecycle()
        {
            return () =>
            {
                ResetCore();
                LRD_Core core = LRD_Core.Instance;
                int initialPresentationCount = core.GetNodePresentationCount();

                Guid orphanTargetId = Guid.NewGuid();
                Node orphan = new Node(NodeTargetKind.Symbol, orphanTargetId);
                Program.Assert(core.SetUntrustedNode(orphan), "Untrusted node should register.");
                UInt128? firstPresentationId = core.GetNodePresentationId(orphan.GetNodeID());
                NodeRepresentation? orphanRepresentation = firstPresentationId.HasValue
                    ? core.GetNodeRepresentation(firstPresentationId.Value)
                    : null;
                Program.Assert(firstPresentationId == (UInt128)initialPresentationCount &&
                    orphanRepresentation?.GetNodeID() == orphan.GetNodeID(),
                    "New Nodes should receive the next presentation ID and link to their representation.");
                Program.Assert(orphanRepresentation!.GetSize() >= 0.6 && orphanRepresentation.GetSize() <= 2.0 &&
                    orphanRepresentation.GetPosition().IsFinite &&
                    orphanRepresentation.GetTextLabel()!.StartsWith("Symbol ", StringComparison.Ordinal),
                    "Derived presentation fields should be initialized for an untrusted node.");
                Program.Assert(core.GetNodePresentationCount() == initialPresentationCount + 1,
                    "Each registered untrusted node should add one presentation.");
                IReadOnlyDictionary<UInt128, NodeRepresentation> presentationSnapshot = core.GetNodePresentations();
                Program.Assert(core.RemoveUntrustedNode(orphan.GetNodeID()), "Untrusted node should be removable.");
                Program.Assert(core.GetNodeRepresentationByNodeId(orphan.GetNodeID()) == null &&
                    core.GetNodePresentationCount() == initialPresentationCount &&
                    presentationSnapshot.Count == initialPresentationCount + 1,
                    "Removing an untrusted node should remove its presentation while returned snapshots remain isolated.");

                Guid senseId = AddSense(core);
                Guid senseNodeId = core.GetTrustedNodeByTarget(NodeTargetKind.Sense, senseId)!.GetNodeID();
                Program.Assert(core.GetNodePresentationId(senseNodeId) == (UInt128)initialPresentationCount + 1,
                    "Sequential presentation IDs should advance without reusing removed IDs.");
                Guid symbolId = Guid.NewGuid();
                Node promotable = new Node(NodeTargetKind.Symbol, symbolId);
                Program.Assert(core.SetUntrustedNode(promotable), "Promotable node should be staged.");
                NodeRepresentation representation = core.GetNodeRepresentationByNodeId(promotable.GetNodeID())!;
                UInt128 presentationId = core.GetNodePresentationId(promotable.GetNodeID())!.Value;
                Program.Assert(presentationId == (UInt128)initialPresentationCount + 2,
                    "Each new Node should receive the next sequential presentation ID.");
                Program.Assert(core.UpdateNodeRepresentation(
                    promotable.GetNodeID(), new Vector3(1.25, -2.5, 3.75), 2.5, 0xFF123456, "custom display"),
                    "Core presentation update API should update a registered NodeRepresentation.");

                SymbolBox symbol = new SymbolBox(symbolId, 'p');
                symbol.SetSenseID(senseId);
                Program.Assert(core.AddTrustedSymbol(symbol), "Trusted symbol should promote its matching untrusted node.");
                Node trustedNode = core.GetTrustedNodeByTarget(NodeTargetKind.Symbol, symbolId)!;
                NodeRepresentation promotedRepresentation = core.GetNodeRepresentationByNodeId(trustedNode.GetNodeID())!;
                Program.Assert(trustedNode.GetNodeID() == promotable.GetNodeID() &&
                    core.GetNodePresentationId(trustedNode.GetNodeID()) == presentationId &&
                    ReferenceEquals(promotedRepresentation, representation),
                    "Node promotion should preserve the presentation ID and object.");
                Program.Assert(promotedRepresentation.GetColor() != 0xFF123456 &&
                    promotedRepresentation.GetSize() != 2.5 &&
                    promotedRepresentation.GetTextLabel()!.EndsWith("[HasSense]", StringComparison.Ordinal) &&
                    promotedRepresentation.GetPosition() != new Vector3(1.25, -2.5, 3.75),
                    "Node promotion should recalculate derived presentation fields while preserving the representation object.");
                Program.Assert(core.GetNodePresentationCount() == core.GetTrustedNodeCount() + core.GetUntrustedNodeCount(),
                    "Presentation registry should contain exactly one record for every registered Node.");

                Guid relabelTargetId = Guid.NewGuid();
                Node relabelNode = new Node(NodeTargetKind.Word, relabelTargetId);
                Program.Assert(core.SetUntrustedNode(relabelNode), "Relabel test node should register.");
                NodeRepresentation relabelRepresentation = core.GetNodeRepresentationByNodeId(relabelNode.GetNodeID())!;
                relabelNode.SetLabel("draft label");
                Program.Assert(relabelRepresentation.GetTextLabel() == "draft label",
                    "Derived display labels should follow untrusted Node label changes.");
                relabelRepresentation.SetTextLabel("override");
                relabelNode.SetLabel("second draft");
                Program.Assert(relabelRepresentation.GetTextLabel() == "second draft",
                    "Derived display labels should remain authoritative after label changes.");
                Program.Assert(core.RemoveUntrustedNode(relabelNode.GetNodeID()), "Relabel test node should be removable.");

                Program.AssertThrows<ArgumentException>(
                    () => new NodeRepresentation(Guid.Empty, 0xFFFFFFFF),
                    "NodeRepresentation must reject Guid.Empty Node IDs.");
                Program.AssertThrows<ArgumentOutOfRangeException>(
                    () => new NodeRepresentation(Guid.NewGuid(), 0xFFFFFFFF, 0.0),
                    "NodeRepresentation must reject non-positive sizes.");
                Program.AssertThrows<ArgumentOutOfRangeException>(
                    () => new Vector3(double.NaN, 0.0, 0.0),
                    "NodeRepresentation position components must be finite.");
            };
        }

        private static Action GroupBoxStoresSentenceIdsAndSnapshots()
        {
            return () =>
            {
                Guid groupId = Guid.NewGuid();
                Guid senseId = Guid.NewGuid();
                Guid wordId = Guid.NewGuid();
                SentenceBox sentence = new SentenceBox(Guid.NewGuid(), senseId, new List<Guid> { wordId });
                Dictionary<Guid, SentenceBox> sentences = new Dictionary<Guid, SentenceBox>
                {
                    { sentence.GetSentenceID(), sentence }
                };

                GroupBox group = new GroupBox(groupId, sentences);
                List<Guid>? sentenceIds = group.GetSentences();
                Program.Assert(sentenceIds != null && sentenceIds.Count == 1, "Group should expose stored sentence IDs.");
                AssertContains(sentenceIds!, sentence.GetSentenceID(), "Group should store the sentence ID.");
                sentenceIds!.Clear();
                AssertContains(group.GetSentenceIDs() ?? new List<Guid>(), sentence.GetSentenceID(), "Returned group snapshots must be isolated.");

                Program.Assert(!group.AddSentence(sentence.GetSentenceID()), "Duplicate sentence IDs must be ignored.");
                Program.Assert(group.AddSentence(Guid.NewGuid()), "New sentence IDs must be accepted.");
                Program.Assert(group.GetSentenceIDs()!.Count == 2, "Group should contain both sentence IDs.");
            };
        }

        private static Action ReverseIndexesTrackTrustedIdentities()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;

                AssertContains(core.GetTrustedSymbolsBySenseID(fixture.SenseId), fixture.SymbolId, "Symbol sense index should contain the trusted symbol.");
                AssertContains(core.GetTrustedWordsBySenseID(fixture.SenseId), fixture.WordId, "Word sense index should contain the trusted word.");
                AssertContains(core.GetTrustedSentencesBySenseID(fixture.SenseId), fixture.SentenceId, "Sentence sense index should contain the trusted sentence.");
                AssertContains(core.GetTrustedWordsByUsageID(fixture.UsageId), fixture.WordId, "Word usage index should contain the trusted word.");
                AssertContains(core.GetTrustedWordsContainingSymbol(fixture.SymbolId), fixture.WordId, "Symbol containment index should contain the trusted word.");
                AssertContains(core.GetTrustedSentencesContainingWord(fixture.WordId), fixture.SentenceId, "Word containment index should contain the trusted sentence.");

                List<Guid> symbols = core.GetTrustedSymbolsBySenseID(fixture.SenseId);
                symbols.Clear();
                AssertContains(core.GetTrustedSymbolsBySenseID(fixture.SenseId), fixture.SymbolId, "Returned index snapshots must be isolated.");
            };
        }

        private static Action TrustedBoxesCreateNodesAndStructuralLinks()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;

                Program.Assert(fixture.SymbolNodeId != fixture.SymbolId, "Node ID must be distinct from the wrapped box ID.");
                Program.Assert(core.GetTrustedNode(fixture.WordNodeId)?.IsTrusted == true, "Trusted boxes must have trusted nodes.");

                Node? symbolNode = core.GetTrustedNodeByTarget(NodeTargetKind.Symbol, fixture.SymbolId);
                Node? wordNode = core.GetTrustedNodeByTarget(NodeTargetKind.Word, fixture.WordId);
                Node? sentenceNode = core.GetTrustedNodeByTarget(NodeTargetKind.Sentence, fixture.SentenceId);
                Program.Assert(symbolNode != null && wordNode != null && sentenceNode != null, "Every lexical box should have a trusted node.");

                AssertContainsLink(core.GetOutgoingLinks(symbolNode!.GetNodeID(), NodeRelationType.HasSense), fixture.SenseNodeId, "Symbol should link to its sense.");
                AssertContainsLink(core.GetOutgoingLinks(wordNode!.GetNodeID(), NodeRelationType.HasSense), fixture.SenseNodeId, "Word should link to its sense.");
                AssertContainsLink(core.GetOutgoingLinks(wordNode.GetNodeID(), NodeRelationType.HasUsage), fixture.UsageNodeId, "Word should link to its usage.");
                AssertContainsLink(core.GetOutgoingLinks(wordNode.GetNodeID(), NodeRelationType.ContainsSymbol), fixture.SymbolNodeId, "Word should link to its symbol.");
                AssertContainsLink(core.GetOutgoingLinks(sentenceNode!.GetNodeID(), NodeRelationType.ContainsWord), fixture.WordNodeId, "Sentence should link to its word.");
                AssertContainsLink(core.GetOutgoingLinks(sentenceNode.GetNodeID(), NodeRelationType.LeadingWord), fixture.WordNodeId, "Sentence should link to its leading word.");
                AssertContainsLink(core.GetOutgoingLinks(sentenceNode.GetNodeID(), NodeRelationType.TrailingWord), fixture.WordNodeId, "Sentence should link to its trailing word.");
                NodeLink structuralSenseLink = core.GetOutgoingLinks(symbolNode.GetNodeID(), NodeRelationType.HasSense).Single();
                Program.Assert(structuralSenseLink.Provenance.Origin == NodeLinkOrigin.Structural,
                    "Automatically wired links should carry structural provenance.");
                Program.Assert(!core.AddTrustedLink(structuralSenseLink),
                    "External callers cannot spoof an automatically wired structural link.");
                Program.Assert(!core.UpdateTrustedLinkWeight(symbolNode.GetNodeID(), fixture.SenseNodeId,
                    NodeRelationType.HasSense, 0.5), "Structural link weights cannot be externally changed.");
                Program.Assert(!core.RemoveTrustedLink(symbolNode.GetNodeID(), fixture.SenseNodeId,
                    NodeRelationType.HasSense), "Structural links cannot be externally removed.");
                Program.Assert(!core.AddTrustedLink(symbolNode.GetNodeID(), fixture.UsageNodeId,
                    NodeRelationType.HasUsage), "Relation kinds must match the endpoint target kinds.");

                SenseBox? senseBox = core.GetTrustedSenseBox(fixture.SenseId);
                UsageBox? usageBox = core.GetTrustedUsageBox(fixture.UsageId);
                Program.Assert(senseBox != null && senseBox.GetSentences()!.Contains(fixture.SentenceId), "SenseBox should receive trusted sentence membership.");
                Program.Assert(senseBox!.GetLeadingWords()!.Contains(fixture.WordId), "SenseBox should receive leading word membership.");
                Program.Assert(senseBox.GetTrailingWords()!.Contains(fixture.WordId), "SenseBox should receive trailing word membership.");
                Program.Assert(usageBox != null && usageBox.GetSentences()!.Contains(fixture.SentenceId), "UsageBox should receive trusted sentence membership.");
            };
        }

        private static Action UntrustedNodePromotionPreservesNodeIdentity()
        {
            return () =>
            {
                ResetCore();
                LRD_Core core = LRD_Core.Instance;
                Guid senseId = AddSense(core);
                Guid symbolId = Guid.NewGuid();
                SymbolBox symbol = new SymbolBox(symbolId, 'u');
                symbol.SetSenseID(senseId);

                Program.Assert(core.SetUntrustedSymbol(symbol), "Symbol should be accepted as untrusted.");
                Node? untrustedNode = core.GetUntrustedNodeByTarget(NodeTargetKind.Symbol, symbolId);
                Program.Assert(untrustedNode != null && !untrustedNode.IsTrusted, "Untrusted symbol should have an untrusted node.");

                Program.Assert(core.ConvertUntrustedSymbolToTrusted(symbolId), "Complete symbol should promote.");
                Node? trustedNode = core.GetTrustedNodeByTarget(NodeTargetKind.Symbol, symbolId);
                Program.Assert(trustedNode != null && trustedNode.GetNodeID() == untrustedNode!.GetNodeID(), "Promotion should preserve node identity.");
                Program.Assert(trustedNode!.IsTrusted, "Promoted node should be trusted.");
                Program.Assert(core.GetUntrustedNodeByTarget(NodeTargetKind.Symbol, symbolId) == null, "Promoted node should leave the untrusted store.");
            };
        }

        private static Action SentenceSubgraphPromotionPromotesDependencies()
        {
            return () =>
            {
                ResetCore();
                LRD_Core core = LRD_Core.Instance;
                Guid senseId = AddSense(core);
                Guid usageId = AddUsage(core);
                Guid symbolId = Guid.NewGuid();
                Guid wordId = Guid.NewGuid();
                Guid sentenceId = Guid.NewGuid();

                SymbolBox symbol = new SymbolBox(symbolId, 's');
                symbol.SetSenseID(senseId);
                WordBox word = new WordBox(wordId, senseId, usageId, new List<Guid> { symbolId }, PartOfSpeech.Noun);
                SentenceBox sentence = new SentenceBox(sentenceId, senseId, new List<Guid> { wordId });

                Program.Assert(core.SetUntrustedSymbol(symbol), "Symbol should be staged.");
                Program.Assert(core.SetUntrustedWord(word), "Word should be staged.");
                Program.Assert(core.SetUntrustedSentence(sentence), "Sentence should be staged.");
                Guid symbolNodeId = core.GetUntrustedNodeByTarget(NodeTargetKind.Symbol, symbolId)!.GetNodeID();
                Guid wordNodeId = core.GetUntrustedNodeByTarget(NodeTargetKind.Word, wordId)!.GetNodeID();
                Guid sentenceNodeId = core.GetUntrustedNodeByTarget(NodeTargetKind.Sentence, sentenceId)!.GetNodeID();

                Program.Assert(!core.ConvertUntrustedSentenceToTrusted(sentenceId), "Single sentence promotion must fail with untrusted dependencies.");
                Program.Assert(core.ConvertUntrustedSentenceSubgraphToTrusted(sentenceId), "Subgraph promotion should promote all dependencies.");

                Program.Assert(core.GetTrustedSymbolBox(symbolId) != null, "Symbol should be trusted after subgraph promotion.");
                Program.Assert(core.GetTrustedWordBox(wordId) != null, "Word should be trusted after subgraph promotion.");
                Program.Assert(core.GetTrustedSentenceBox(sentenceId) != null, "Sentence should be trusted after subgraph promotion.");
                Program.Assert(core.GetUntrustedSymbolBox(symbolId) == null, "Symbol should leave untrusted storage.");
                Program.Assert(core.GetUntrustedWordBox(wordId) == null, "Word should leave untrusted storage.");
                Program.Assert(core.GetUntrustedSentenceBox(sentenceId) == null, "Sentence should leave untrusted storage.");
                Program.Assert(core.GetTrustedNodeByTarget(NodeTargetKind.Symbol, symbolId)!.GetNodeID() == symbolNodeId, "Symbol node identity should be preserved.");
                Program.Assert(core.GetTrustedNodeByTarget(NodeTargetKind.Word, wordId)!.GetNodeID() == wordNodeId, "Word node identity should be preserved.");
                Program.Assert(core.GetTrustedNodeByTarget(NodeTargetKind.Sentence, sentenceId)!.GetNodeID() == sentenceNodeId, "Sentence node identity should be preserved.");
            };
        }

        private static Action SkillsGraphSnapshotsSupportGraphAlgorithms()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                Graph<Guid> graph = core.BuildSkillsGraphSnapshot();

                Program.Assert(graph.ContainsNode(fixture.WordNodeId), "Snapshot should contain trusted node IDs.");
                Program.Assert(graph.EdgeCount > 0, "Snapshot should contain structural links.");

                GraphTraversal<Guid> traversal = GraphAlgorithms.BreadthFirstTraversal(graph, fixture.SentenceNodeId);
                Program.Assert(traversal.Order.Contains(fixture.SenseNodeId), "Traversal should reach the sense node.");
                Program.Assert(traversal.Order.Contains(fixture.WordNodeId), "Traversal should reach the word node.");
                Program.Assert(traversal.Order.Contains(fixture.SymbolNodeId), "Traversal should reach the symbol node.");

                ShortestPathResult<Guid> shortestPath = GraphAlgorithms.Dijkstra(graph, fixture.SentenceNodeId);
                Program.Assert(shortestPath.TryGetDistance(fixture.SymbolNodeId, out double distance), "Dijkstra should reach the symbol node.");
                Program.AssertEqual(distance, 2.0, "Shortest sentence-to-symbol path should pass through the word.");

                IReadOnlyDictionary<Guid, double> ranks = GraphAlgorithms.PageRank(graph);
                Program.Assert(ranks.Count == graph.NodeCount, "PageRank should cover every graph node.");

                Graph<Guid> senseOnly = core.BuildSkillsGraphSnapshot(NodeRelationType.HasSense);
                Program.Assert(senseOnly.EdgeCount > 0 && senseOnly.EdgeCount < graph.EdgeCount, "Filtered snapshots should include only selected relation types.");
            };
        }

        private static Action SubgraphIdentityCollisionsAreAtomic()
        {
            return () =>
            {
                ResetCore();
                LRD_Core core = LRD_Core.Instance;
                Guid senseId = AddSense(core);
                Guid usageId = AddUsage(core);
                Guid symbolId = AddTrustedSymbol(core, senseId, 'c');
                List<Guid> symbolIds = new List<Guid> { symbolId };
                WordBox first = new WordBox(Guid.NewGuid(), senseId, usageId, symbolIds, PartOfSpeech.Noun);
                WordBox duplicateIdentity = new WordBox(Guid.NewGuid(), senseId, usageId, symbolIds, PartOfSpeech.Noun);
                SentenceBox sentence = new SentenceBox(Guid.NewGuid(), senseId,
                    new List<Guid> { first.GetWordID(), duplicateIdentity.GetWordID() });

                Program.Assert(core.SetUntrustedWord(first), "First word should be staged.");
                Program.Assert(core.SetUntrustedWord(duplicateIdentity), "Identity-colliding word should be staged.");
                Program.Assert(core.SetUntrustedSentence(sentence), "Sentence should be staged.");
                Program.Assert(!core.ConvertUntrustedSentenceSubgraphToTrusted(sentence.GetSentenceID()),
                    "Batch-local duplicate word identities must reject promotion.");
                Program.Assert(core.GetTrustedWordBox(first.GetWordID()) == null &&
                    core.GetTrustedWordBox(duplicateIdentity.GetWordID()) == null,
                    "Rejected batch must not partially promote words.");
                Program.Assert(core.GetTrustedSentenceBox(sentence.GetSentenceID()) == null,
                    "Rejected batch must leave the sentence untrusted.");
                Program.Assert(core.GetUntrustedWordBox(first.GetWordID()) == first &&
                    core.GetUntrustedWordBox(duplicateIdentity.GetWordID()) == duplicateIdentity,
                    "Rejected batch must retain all untrusted words.");

                ResetCore();
                core = LRD_Core.Instance;
                senseId = AddSense(core);
                usageId = AddUsage(core);
                Guid firstSymbolId = Guid.NewGuid();
                Guid duplicateSymbolId = Guid.NewGuid();
                SymbolBox firstSymbol = new SymbolBox(firstSymbolId, 'x');
                firstSymbol.SetSenseID(senseId);
                SymbolBox duplicateSymbol = new SymbolBox(duplicateSymbolId, 'x');
                duplicateSymbol.SetSenseID(senseId);
                WordBox firstSymbolWord = new WordBox(Guid.NewGuid(), senseId, usageId,
                    new List<Guid> { firstSymbolId }, PartOfSpeech.Noun);
                WordBox secondSymbolWord = new WordBox(Guid.NewGuid(), senseId, usageId,
                    new List<Guid> { duplicateSymbolId }, PartOfSpeech.Verb);
                SentenceBox symbolCollisionSentence = new SentenceBox(Guid.NewGuid(), senseId,
                    new List<Guid> { firstSymbolWord.GetWordID(), secondSymbolWord.GetWordID() });
                Program.Assert(core.SetUntrustedSymbol(firstSymbol) && core.SetUntrustedSymbol(duplicateSymbol),
                    "Both symbols should be staged.");
                Program.Assert(core.SetUntrustedWord(firstSymbolWord) && core.SetUntrustedWord(secondSymbolWord),
                    "Both dependent words should be staged.");
                Program.Assert(core.SetUntrustedSentence(symbolCollisionSentence), "Symbol-collision sentence should be staged.");
                Program.Assert(!core.ConvertUntrustedSentenceSubgraphToTrusted(symbolCollisionSentence.GetSentenceID()),
                    "Batch-local duplicate symbol identities must reject promotion.");
                Program.Assert(core.GetTrustedSymbolBox(firstSymbolId) == null &&
                    core.GetTrustedSymbolBox(duplicateSymbolId) == null &&
                    core.GetTrustedWordBox(firstSymbolWord.GetWordID()) == null,
                    "Symbol collision must leave the entire subgraph unpromoted.");

                Node orphanNode = new Node(NodeTargetKind.Symbol, Guid.NewGuid());
                Program.Assert(core.AddUntrustedNode(orphanNode), "Orphan node should be accepted as untrusted.");
                Program.Assert(!core.ConvertUntrustedNodeToTrusted(orphanNode.GetNodeID()),
                    "Node promotion must reject an absent trusted target.");
                Program.Assert(core.GetUntrustedNode(orphanNode.GetNodeID()) == orphanNode,
                    "Rejected node promotion must preserve its untrusted entry.");
            };
        }

        private static Action TrustedMembershipAndLinkLifecycleAreHardened()
        {
            return () =>
            {
                ResetCore();
                LRD_Core core = LRD_Core.Instance;
                Guid senseId = AddSense(core);
                Guid usageId = AddUsage(core);
                Guid symbolId = AddTrustedSymbol(core, senseId, 'g');
                Guid wordId = AddTrustedWord(core, senseId, usageId, symbolId);
                Guid sentenceId = AddTrustedSentence(core, senseId, wordId);
                Guid secondSymbolId = AddTrustedSymbol(core, senseId, 'h');
                Guid secondWordId = AddTrustedWord(core, senseId, usageId, secondSymbolId);
                Guid secondSentenceId = AddTrustedSentence(core, senseId, secondWordId);
                GroupBox group = new GroupBox(Guid.NewGuid(), new List<Guid> { sentenceId });
                Program.Assert(core.AddTrustedGroup(group), "Trusted group should be registered.");
                Program.AssertThrows<InvalidOperationException>(() => group.AddSentence(secondSentenceId),
                    "Trusted group must reject direct membership mutation.");
                Program.Assert(core.AddSentenceToTrustedGroup(group.GetGroupingID(), secondSentenceId),
                    "Core should allow a validated trusted membership update.");
                AssertContains(core.GetTrustedGroupsContainingSentence(secondSentenceId), group.GetGroupingID(),
                    "Group-by-sentence reverse index should be updated.");
                Guid groupNodeId = NodeIdFor(core, NodeTargetKind.Group, group.GetGroupingID());
                AssertContainsLink(core.GetOutgoingLinks(groupNodeId, NodeRelationType.ContainsSentence),
                    NodeIdFor(core, NodeTargetKind.Sentence, secondSentenceId),
                    "Core-mediated group membership should wire a structural link.");

                GroupBox secondGroup = new GroupBox(Guid.NewGuid(), new List<Guid> { sentenceId });
                Program.Assert(core.AddTrustedGroup(secondGroup), "Second group should be trusted.");
                SourceBox source = new SourceBox(Guid.NewGuid(), "source", new List<Guid> { group.GetGroupingID() });
                Program.Assert(core.AddTrustedSource(source), "Source should be trusted.");
                Program.AssertThrows<InvalidOperationException>(() => source.AddGrouping(secondGroup.GetGroupingID()),
                    "Trusted source must reject direct membership mutation.");
                Program.Assert(core.AddGroupToTrustedSource(source.GetSourceID(), secondGroup.GetGroupingID()),
                    "Core should allow a validated source membership update.");
                AssertContains(core.GetTrustedSourcesContainingGroup(secondGroup.GetGroupingID()), source.GetSourceID(),
                    "Source-by-group reverse index should be updated.");
                AssertContainsLink(core.GetOutgoingLinks(NodeIdFor(core, NodeTargetKind.Source, source.GetSourceID()),
                    NodeRelationType.ContainsGroup), NodeIdFor(core, NodeTargetKind.Group, secondGroup.GetGroupingID()),
                    "Core-mediated source membership should wire a structural link.");

                LexicalFixture fixture = BuildLexicalChain();
                core = LRD_Core.Instance;
                Guid from = fixture.WordNodeId;
                Guid to = fixture.SenseNodeId;
                Program.Assert(core.AddTrustedLink(from, to, NodeRelationType.Custom, 0.2, "context-a"),
                    "First qualified custom link should be added.");
                Program.Assert(core.AddTrustedLink(from, to, NodeRelationType.Custom, 0.4, "context-b"),
                    "Different labels should allow parallel qualified links.");
                Program.Assert(!core.AddTrustedLink(from, to, NodeRelationType.Custom, 0.5, " context-a "),
                    "Normalized exact duplicate should be rejected.");
                Program.Assert(core.UpdateTrustedLinkWeight(from, to, NodeRelationType.Custom, 0.35, "context-a"),
                    "Existing qualified link weight should update.");
                Program.AssertEqual(core.GetOutgoingLinks(from, NodeRelationType.Custom)
                    .Single(link => link.Label == "context-a").Weight, 0.35,
                    "Adjacency should expose updated link weight.");
                Graph<Guid> updatedGraph = core.BuildSkillsGraphSnapshot();
                Program.Assert(updatedGraph.GetOutgoingEdges(from).Any(edge => edge.To == to && edge.Weight == 0.35),
                    "Skills graph should reflect updated link weight.");
                Program.Assert(core.RemoveTrustedLink(from, to, NodeRelationType.Custom, "context-b"),
                    "Qualified link should be removable by label.");
                Program.Assert(core.GetOutgoingLinks(from, NodeRelationType.Custom).Count == 1,
                    "Removal should keep adjacency synchronized.");
                Program.Assert(!core.RemoveTrustedLink(from, to, NodeRelationType.Custom, "missing"),
                    "Removing an absent qualified link should return false.");
                Program.AssertThrows<ArgumentOutOfRangeException>(() =>
                    new NodeLink(from, to, NodeRelationType.Custom, 1.01),
                    "Link confidence must remain in [0, 1].");

                DateTimeOffset assertionTime = DateTimeOffset.UtcNow;
                NodeLinkProvenance assertionA = new NodeLinkProvenance(Guid.NewGuid(), NodeLinkOrigin.User,
                    assertionTime, "author-a", confidence: 0.6);
                NodeLinkProvenance assertionB = new NodeLinkProvenance(Guid.NewGuid(), NodeLinkOrigin.User,
                    assertionTime, "author-b", confidence: 0.6);
                Program.Assert(core.AddTrustedLink(from, to, NodeRelationType.Custom, 0.6, "shared-evidence", assertionA) &&
                               core.AddTrustedLink(from, to, NodeRelationType.Custom, 0.6, "shared-evidence", assertionB),
                    "Separate provenance assertion IDs should allow parallel evidence-backed links.");
                Program.Assert(!core.AddTrustedLink(from, to, NodeRelationType.Custom, 0.6, "shared-evidence", assertionA),
                    "An exact provenance assertion duplicate should be rejected.");
                Program.Assert(core.UpdateTrustedLinkWeight(assertionA.AssertionId, 0.7) &&
                               core.GetOutgoingLinks(from, NodeRelationType.Custom).Single(link =>
                                   link.Provenance.AssertionId == assertionA.AssertionId).Weight == 0.7,
                    "Weights should update by stable assertion ID without replacing other assertions.");
                Program.Assert(core.RemoveTrustedLink(assertionA.AssertionId) &&
                               core.GetOutgoingLinks(from, NodeRelationType.Custom).Any(link =>
                                   link.Provenance.AssertionId == assertionB.AssertionId),
                    "Removing one evidence assertion should preserve parallel assertions.");

                Guid alternateSymbolId = AddTrustedSymbol(core, fixture.SenseId, 'p');
                Guid alternateWordId = AddTrustedWord(core, fixture.SenseId, fixture.UsageId, alternateSymbolId);
                Guid alternateWordNodeId = NodeIdFor(core, NodeTargetKind.Word, alternateWordId);
                foreach (NodeRelationType symmetricType in new[] { NodeRelationType.Synonym, NodeRelationType.Antonym })
                {
                    Program.Assert(core.AddTrustedLink(from, alternateWordNodeId, symmetricType, 0.75, "pair"),
                        $"{symmetricType} edge should be accepted.");
                    NodeLink forward = core.GetOutgoingLinks(from, symmetricType).Single(link =>
                        link.TargetNodeId == alternateWordNodeId && link.Label == "pair");
                    NodeLink reverse = core.GetOutgoingLinks(alternateWordNodeId, symmetricType).Single(link =>
                        link.TargetNodeId == from && link.Label == "pair");
                    Program.Assert(!core.AddTrustedLink(alternateWordNodeId, from, symmetricType, 0.75, "pair"),
                        $"Explicitly adding the stored reverse {symmetricType} edge should be a duplicate.");
                    Program.AssertEqual(forward.Weight, reverse.Weight,
                        $"Both directed {symmetricType} links should have the same weight.");
                    Program.Assert(core.UpdateTrustedLinkWeight(from, alternateWordNodeId, symmetricType, 0.25, "pair"),
                        $"Updating {symmetricType} should update both directions.");
                    Program.AssertEqual(core.GetOutgoingLinks(alternateWordNodeId, symmetricType)
                        .Single(link => link.TargetNodeId == from && link.Label == "pair").Weight, 0.25,
                        $"Reverse {symmetricType} weight should stay synchronized.");
                    Program.Assert(core.RemoveTrustedLink(from, alternateWordNodeId, symmetricType, "pair"),
                        $"Removing {symmetricType} should remove both directions.");
                    Program.Assert(!core.GetOutgoingLinks(from, symmetricType).Any(link => link.TargetNodeId == alternateWordNodeId && link.Label == "pair") &&
                        !core.GetOutgoingLinks(alternateWordNodeId, symmetricType).Any(link => link.TargetNodeId == from && link.Label == "pair"),
                        $"Both directed {symmetricType} links should be removed together.");
                }
                Program.AssertThrows<ArgumentOutOfRangeException>(() =>
                    core.AddTrustedLink(from, to, (NodeRelationType)999), "Undefined link relation should be rejected.");
            };
        }

        private static Action ReasoningLinksSupportProvenanceAndTimeQueries()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                Guid secondSymbolId = AddTrustedSymbol(core, fixture.SenseId, 'r');
                Guid secondWordId = AddTrustedWord(core, fixture.SenseId, fixture.UsageId, secondSymbolId);
                Guid firstNodeId = fixture.WordNodeId;
                Guid secondNodeId = NodeIdFor(core, NodeTargetKind.Word, secondWordId);
                DateTimeOffset now = DateTimeOffset.UtcNow;
                DateTimeOffset validFrom = now.AddMinutes(-5);
                DateTimeOffset validUntil = now.AddMinutes(5);

                Program.Assert(core.AddReasoningLink(firstNodeId, secondNodeId, NodeRelationType.Synonym,
                    0.82, "derived", "researcher", fixture.WordId, fixture.SenseId, validFrom, validUntil),
                    "Reasoning helper should add a trusted assertion with provenance and a validity interval.");
                Program.Assert(core.AddReasoningLink(secondNodeId, firstNodeId, NodeRelationType.Synonym,
                    0.88, " derived ", " researcher ", fixture.WordId, fixture.SenseId, validFrom, validUntil),
                    "A repeated reasoning assertion should idempotently upsert confidence across symmetric endpoint order.");

                List<NodeLink> activeReasoningLinks = core.GetAllTrustedLinks(NodeRelationType.Synonym,
                    NodeLinkOrigin.Reasoning, " RESEARCHER ", 0.8, now);
                Program.Assert(activeReasoningLinks.Count == 2 && activeReasoningLinks.All(link =>
                    link.Provenance.IsActiveAt(now) && link.Provenance.IsActiveAt(validFrom) &&
                    link.Provenance.IsActiveAt(validUntil) && link.Provenance.Origin == NodeLinkOrigin.Reasoning),
                    "Provenance filters should return both active directed edges for a symmetric assertion.");
                Guid reasoningAssertionId = activeReasoningLinks[0].Provenance.AssertionId;
                Program.Assert(core.UpdateReasoningLinkWeight(reasoningAssertionId, 0.9) &&
                    core.GetAllTrustedLinks(NodeRelationType.Synonym, NodeLinkOrigin.Reasoning,
                        "researcher", 0.9, now).Count == 2,
                    "Reasoning confidence updates should preserve assertion identity and update both symmetric edges.");
                Program.Assert(core.GetAllTrustedLinks(NodeRelationType.Synonym, NodeLinkOrigin.Reasoning,
                    "researcher", 0.8, now.AddHours(1)).Count == 0,
                    "Validity windows should exclude assertions outside their interval.");
                Program.Assert(core.FindTrustedNodes(NodeTargetKind.Word, relationFilter: NodeRelationType.Synonym,
                        minimumIncidentLinkConfidence: 0.8, activeAt: now.AddHours(1)).Count == 0,
                    "Node query incident-link filtering should omit expired assertions by default/as-of time.");
                Program.Assert(core.BuildSkillsGraphSnapshot(NodeRelationType.Synonym, NodeLinkOrigin.Reasoning,
                    "researcher", 0.8, now).EdgeCount == 2,
                    "Filtered graph snapshots should honor provenance and temporal filters.");
                TrustedKnowledgeGraphSnapshot typedSnapshot = core.BuildTrustedKnowledgeGraphSnapshot(now);
                Program.Assert(typedSnapshot.Links.Count(link => link.Provenance.Origin == NodeLinkOrigin.Reasoning) == 2 &&
                               typedSnapshot.AsOf == now,
                    "Typed knowledge snapshots should preserve provenance and active-time context.");
                Program.AssertThrows<NotSupportedException>(() => ((IList<NodeLink>)typedSnapshot.Links).Clear(),
                    "typed snapshot assertion collections should be immutable copies");
                Graph<Guid> costProjection = core.BuildSkillsCostGraphSnapshot(NodeRelationType.Synonym,
                    NodeLinkOrigin.Reasoning, "researcher", 0.8, now);
                Program.Assert(costProjection.Edges.Count == 2 && costProjection.Edges.All(edge =>
                        Math.Abs(edge.Weight - -Math.Log(0.9)) < 1e-12),
                    "confidence-to-cost projection should use documented -log(confidence) costs");
                Program.Assert(core.GetTrustedLinksByProvenanceTarget(fixture.SenseId,
                    includeSourceTarget: false).Count == 1,
                    "Reverse provenance lookup should return one assertion rather than both symmetric edges.");
                Program.Assert(core.GetTrustedLinksByProvenanceTarget(fixture.SenseId,
                        includeSourceTarget: false, activeAt: now.AddHours(1)).Count == 0,
                    "Provenance lookups should filter expired assertions at the requested time.");
                Program.Assert(core.AddReasoningLink(firstNodeId, secondNodeId, NodeRelationType.IsA,
                        0.7, "node-reference", "researcher", firstNodeId, fixture.SenseId),
                    "Trusted node IDs should be accepted as provenance targets alongside box IDs.");
                Program.Assert(core.GetTrustedLinksByProvenanceTarget(firstNodeId).Any(link =>
                        link.Label == "node-reference"),
                    "Node-target provenance should be indexed and queryable.");
                List<NodeLink> pagedProvenance = core.GetTrustedLinksByProvenanceTarget(fixture.SenseId,
                    includeSourceTarget: false, limit: 1, offset: 0);
                Program.Assert(pagedProvenance.Count == 1,
                    "Provenance queries should support deterministic paging limits.");
                Program.Assert(core.GetAggregatedLinkConfidence(firstNodeId, secondNodeId,
                        NodeRelationType.Synonym) > 0.0,
                    "Independent assertion aggregation should combine active synonym evidence.");
                Program.Assert(core.GetAggregatedLinkConfidence(Guid.NewGuid(), Guid.NewGuid(),
                        NodeRelationType.Synonym) == 0.0,
                    "Aggregation should return zero when no active assertions exist.");
                Guid sourceGroup = Guid.NewGuid();
                Program.Assert(core.AddReasoningLink(firstNodeId, secondNodeId, NodeRelationType.Custom, 0.8, "g1", "r", sourceGroupId: sourceGroup), "Grouped evidence 1 should be accepted.");
                Program.Assert(core.AddReasoningLink(firstNodeId, secondNodeId, NodeRelationType.Custom, 0.9, "g2", "r", sourceGroupId: sourceGroup), "Grouped evidence 2 should be accepted.");
                Program.Assert(core.AddReasoningLink(firstNodeId, secondNodeId, NodeRelationType.Custom, 0.5, "g3", "r"), "Independent evidence should be accepted.");
                double groupedConfidence = core.GetAggregatedLinkConfidence(firstNodeId, secondNodeId, NodeRelationType.Custom);
                Program.Assert(Math.Abs(groupedConfidence - 0.95) < 1e-12,
                    "Aggregation should collapse same SourceGroupId evidence by max before noisy-OR.");

                // Dependent inference chain without explicit SourceGroupId: same (Origin, Author, SourceTargetId) collapses by max
                Program.Assert(core.AddReasoningLink(firstNodeId, secondNodeId, NodeRelationType.Implies, 0.6, "chain-step-1", "agent-alpha", sourceTargetId: fixture.WordId),
                    "First chain assertion should be accepted.");
                Program.Assert(core.AddReasoningLink(firstNodeId, secondNodeId, NodeRelationType.Implies, 0.8, "chain-step-2", "AGENT-ALPHA", sourceTargetId: fixture.WordId),
                    "Second chain assertion from same author and source target should be accepted.");
                Program.Assert(core.AddReasoningLink(firstNodeId, secondNodeId, NodeRelationType.Implies, 0.5, "indep-step", "agent-beta", sourceTargetId: fixture.SenseId),
                    "Independent author/source assertion should be accepted.");
                double chainAggregated = core.GetAggregatedLinkConfidence(firstNodeId, secondNodeId, NodeRelationType.Implies);
                Program.Assert(Math.Abs(chainAggregated - (1.0 - (1.0 - 0.8) * (1.0 - 0.5))) < 1e-12,
                    "Noisy-OR should collapse dependent (Origin, Author, SourceTargetId) assertions by max before combining independent sources.");

                core.GetTrustedNode(firstNodeId)!.RegisterVerifiedReference(2);
                List<Node> matchingNodes = core.FindTrustedNodes(NodeTargetKind.Word, minimumNetTrustWeight: 1,
                    relationFilter: NodeRelationType.Synonym, minimumIncidentLinkConfidence: 0.8, canonicalOnly: true);
                Program.Assert(matchingNodes.Count == 1 && matchingNodes[0].GetNodeID() == firstNodeId,
                    "Node queries should combine target kind, canonical identity, trust, relation, and confidence filters.");
                List<Guid> pagedNodeIds = core.GetTrustedNodeIds(NodeTargetKind.Word, limit: 1, offset: 0);
                Program.Assert(pagedNodeIds.Count == 1, "Trusted node ID queries should support paging.");
                Program.AssertThrows<ArgumentOutOfRangeException>(() =>
                    core.GetTrustedNodeIds(limit: -1),
                    "Trusted node paging limit must be non-negative.");
                Program.AssertThrows<ArgumentOutOfRangeException>(() =>
                    core.GetAllTrustedLinks(minimumConfidence: double.NaN),
                    "Link query confidence thresholds must be finite and in range.");
                Program.Assert(core.GetAllTrustedLinks(limit: 1, offset: 1).Count <= 1,
                    "Trusted link queries should support paging.");

                int customReasoningBeforeBatch = core.GetAllTrustedLinks(NodeRelationType.Custom, NodeLinkOrigin.Reasoning).Count;
                using (LRD_Core.ReasoningWriteBatch failedBatch = core.BeginReasoningWriteBatch())
                {
                    failedBatch.AddReasoningLink(firstNodeId, secondNodeId, NodeRelationType.Custom, 0.6, "staged-valid");
                    failedBatch.AddReasoningLink(Guid.NewGuid(), secondNodeId, NodeRelationType.Custom, 0.6, "staged-invalid");
                    Program.AssertThrows<InvalidOperationException>(failedBatch.Commit,
                        "invalid batch endpoints should abort the transaction");
                }
                Program.Assert(core.GetAllTrustedLinks(NodeRelationType.Custom, NodeLinkOrigin.Reasoning).Count == customReasoningBeforeBatch,
                    "failed reasoning batches should roll back earlier staged assertions");
                int customReasoningAfterFailure = core.GetAllTrustedLinks(NodeRelationType.Custom, NodeLinkOrigin.Reasoning).Count;
                using (LRD_Core.ReasoningWriteBatch successfulBatch = core.BeginReasoningWriteBatch())
                {
                    successfulBatch.AddReasoningLink(firstNodeId, secondNodeId, NodeRelationType.Custom, 0.6, "batch-one");
                    successfulBatch.AddReasoningLink(secondNodeId, firstNodeId, NodeRelationType.Custom, 0.7, "batch-two");
                    successfulBatch.Commit();
                }
                Program.Assert(core.GetAllTrustedLinks(NodeRelationType.Custom, NodeLinkOrigin.Reasoning).Count == customReasoningAfterFailure + 2,
                    "successful reasoning batches should atomically commit all assertions");

                // BP-2: staged weight updates apply atomically with the batch and roll back with it.
                using (LRD_Core.ReasoningWriteBatch nanBatch = core.BeginReasoningWriteBatch())
                {
                    Program.AssertThrows<ArgumentOutOfRangeException>(() =>
                        nanBatch.StageLinkWeightUpdate(reasoningAssertionId, double.NaN),
                        "staged weights must be finite");
                }
                Program.AssertThrows<ArgumentOutOfRangeException>(() => _ = new LinkCost(-1.0, 0.0),
                    "link costs must be non-negative");
                using (LRD_Core.ReasoningWriteBatch weightBatch = core.BeginReasoningWriteBatch())
                {
                    weightBatch.StageLinkWeightUpdate(reasoningAssertionId, 0.35, new LinkCost(0.5, 0.25));
                    weightBatch.Commit();
                }
                Program.Assert(core.GetAllTrustedLinks(NodeRelationType.Synonym, NodeLinkOrigin.Reasoning,
                        "researcher", 0.0, now).All(link => Math.Abs(link.Weight - 0.35) < 1e-12),
                    "a committed staged weight update should apply to both symmetric edges");
                using (LRD_Core.ReasoningWriteBatch rollbackBatch = core.BeginReasoningWriteBatch())
                {
                    rollbackBatch.StageLinkWeightUpdate(reasoningAssertionId, 0.05);
                    rollbackBatch.AddReasoningLink(firstNodeId, secondNodeId, NodeRelationType.Custom, 0.6, "weight-rollback-bad", "r");
                    rollbackBatch.AddReasoningLink(Guid.NewGuid(), secondNodeId, NodeRelationType.Custom, 0.6, "weight-rollback-invalid");
                    Program.AssertThrows<InvalidOperationException>(rollbackBatch.Commit,
                        "a failing batch should abort when it includes a staged weight update");
                }
                Program.Assert(core.GetAllTrustedLinks(NodeRelationType.Synonym, NodeLinkOrigin.Reasoning,
                        "researcher", 0.0, now).All(link => Math.Abs(link.Weight - 0.35) < 1e-12),
                    "a failed batch should roll back staged weight updates");

                // Two-phase ReasoningTransaction staging boxes, nodes, and links atomically + epoch snapshot isolation
                TrustedKnowledgeGraphSnapshot preTxSnapshot = core.BuildTrustedKnowledgeGraphSnapshot();
                long epochBeforeTx = core.CurrentGraphEpoch;
                Program.Assert(preTxSnapshot.Epoch == epochBeforeTx &&
                               preTxSnapshot.NodesById.ContainsKey(firstNodeId) &&
                               preTxSnapshot.LinksByAssertionId.Count > 0,
                    "Epoch snapshot should expose NodesById, LinksByAssertionId, and current monotonic epoch.");
                Program.AssertThrows<InvalidOperationException>(() => preTxSnapshot.NodesById[firstNodeId].RegisterVerifiedReference(),
                    "Snapshot NodesById entries must be read-only clones isolated from live mutations.");

                int nodeCountBeforeFailedTx = core.GetTrustedNodeCount();
                int linkCountBeforeFailedTx = core.GetTrustedLinkCount();
                int presentationCountBeforeFailedTx = core.GetNodePresentationCount();
                Guid failedTxSymbolId = Guid.NewGuid();
                Guid failedTxWordId = Guid.NewGuid();
                using (LRD_Core.ReasoningTransaction failedTx = core.BeginReasoningTransaction())
                {
                    SymbolBox sym = new SymbolBox(failedTxSymbolId, 'z');
                    sym.SetSenseID(fixture.SenseId);
                    WordBox wrd = new WordBox(failedTxWordId, fixture.SenseId, fixture.UsageId, new List<Guid> { failedTxSymbolId }, PartOfSpeech.Noun);
                    Node customWordNode = new Node(Guid.NewGuid(), NodeTargetKind.Word, failedTxWordId);
                    failedTx.StageSymbol(sym);
                    failedTx.StageWord(wrd);
                    failedTx.StageNode(customWordNode);
                    failedTx.AddReasoningLink(customWordNode.GetNodeID(), firstNodeId, NodeRelationType.Synonym, 0.75, "tx-syn");
                    // Invalid link to non-existent node triggers rollback after boxes/nodes were staged
                    failedTx.AddReasoningLink(customWordNode.GetNodeID(), Guid.NewGuid(), NodeRelationType.Synonym, 0.5, "tx-bad");
                    Program.AssertThrows<InvalidOperationException>(failedTx.Commit,
                        "Transaction with invalid link after staged boxes/nodes must fail atomically.");
                }
                Program.Assert(core.GetTrustedSymbolBox(failedTxSymbolId) == null &&
                               core.GetTrustedWordBox(failedTxWordId) == null &&
                               core.GetTrustedWordsBySenseID(fixture.SenseId).All(id => id != failedTxWordId) &&
                               core.GetTrustedNodeCount() == nodeCountBeforeFailedTx &&
                               core.GetTrustedLinkCount() == linkCountBeforeFailedTx &&
                               core.GetNodePresentationCount() == presentationCountBeforeFailedTx &&
                               core.CurrentGraphEpoch == epochBeforeTx,
                    "Failed ReasoningTransaction must roll back staged boxes, nodes, reverse indexes, presentations, and epoch without partial visibility.");

                Guid txSymbolId = Guid.NewGuid();
                Guid txWordId = Guid.NewGuid();
                Guid txNodeId = Guid.NewGuid();
                Guid txLabeledNodeId = Guid.NewGuid();
                FunctionBox txFunc = new FunctionBox(Guid.NewGuid(), typeof(int), "Math_1.AddInt");
                txFunc.AddVariable(new FunctionVariable("a", 4, typeof(int)));
                txFunc.AddVariable(new FunctionVariable("b", 6, typeof(int)));
                MathFunctionDispatcher.Dispatch(txFunc);
                using (LRD_Core.ReasoningTransaction tx = core.BeginReasoningTransaction())
                {
                    SymbolBox sym = new SymbolBox(txSymbolId, 'k');
                    sym.SetSenseID(fixture.SenseId);
                    WordBox wrd = new WordBox(txWordId, fixture.SenseId, fixture.UsageId, new List<Guid> { txSymbolId }, PartOfSpeech.Noun);
                    Node canonicalWordNode = new Node(txNodeId, NodeTargetKind.Word, txWordId);
                    Node labeledWordNode = new Node(txLabeledNodeId, NodeTargetKind.Word, txWordId, "tx-role");
                    tx.StageSymbol(sym);
                    tx.StageWord(wrd);
                    tx.StageFunction(txFunc);
                    tx.StageNode(canonicalWordNode);
                    tx.StageNode(labeledWordNode);
                    tx.AddReasoningLink(txNodeId, firstNodeId, NodeRelationType.Synonym, 0.85, "tx-committed",
                        author: "tx-engine", sourceTargetId: txWordId, evidenceTargetId: txFunc.GetFunctionID());
                    tx.Commit();
                }
                TrustedKnowledgeGraphSnapshot postTxSnapshot = core.BuildTrustedKnowledgeGraphSnapshot();
                Program.Assert(core.GetTrustedSymbolBox(txSymbolId) != null &&
                               core.GetTrustedWordBox(txWordId) != null &&
                               core.GetTrustedFunctionBox(txFunc.GetFunctionID()) != null &&
                               core.GetTrustedNode(txNodeId) != null &&
                               core.GetTrustedNode(txLabeledNodeId) != null &&
                               postTxSnapshot.Epoch > preTxSnapshot.Epoch &&
                               postTxSnapshot.NodesById.ContainsKey(txNodeId) &&
                               !preTxSnapshot.NodesById.ContainsKey(txNodeId),
                    "Committed ReasoningTransaction should promote boxes, nodes, and links atomically and advance snapshot epoch while isolating prior snapshots.");
            };
        }

        private static Action ConversationAndFunctionApisAreHardened()
        {
            return () =>
            {
                Guid conversationId = Guid.NewGuid();
                Program.Assert(new ConversationText(conversationId).GetConversationID() == conversationId,
                    "ConversationText should preserve an explicit ID.");
                Program.Assert(new ConversationSymbolic(conversationId).GetConversationID() == conversationId,
                    "ConversationSymbolic should preserve an explicit ID.");
                Program.AssertThrows<ArgumentException>(() => new ConversationText(Guid.Empty),
                    "ConversationText must reject Guid.Empty IDs.");
                Program.AssertThrows<ArgumentException>(() => new ConversationSymbolic(Guid.Empty),
                    "ConversationSymbolic must reject Guid.Empty IDs.");
                Program.AssertThrows<ArgumentException>(() =>
                    new ConversationSymbolic(new Dictionary<UInt128, List<Guid>>
                    {
                        [0] = new List<Guid> { Guid.Empty }
                    }), "ConversationSymbolic must reject empty symbol IDs.");
                ConversationSymbolic symbolic = new ConversationSymbolic();
                Program.AssertThrows<ArgumentException>(() => symbolic.AddSymbolic(new List<Guid> { Guid.Empty }),
                    "Added symbolic sequences must reject empty symbol IDs.");

                FunctionBox function = new FunctionBox(typeof(double));
                Program.Assert(function.FunctionID == function.GetFunctionID(),
                    "FunctionBox.FunctionID should expose its stable identifier.");
                function.AddVariable(new FunctionVariable("x", 1.0, typeof(double)));
                IReadOnlyList<FunctionVariable> snapshot = function.Variables;
                function.AddVariable(new FunctionVariable("y", 2.0, typeof(double)));
                Program.Assert(snapshot.Count == 1 && function.Variables.Count == 2,
                    "Variables should return an isolated snapshot.");
            };
        }

        private static Action CorePerformanceSmokeBaseline()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                ResetCore();
                LexicalFixture fixture = BuildLexicalChain();
                string directory = Path.Combine(Path.GetTempPath(), "open-lrd-perf-" + Guid.NewGuid().ToString("N"));
                try
                {
                    List<Guid> assertionIds = new List<Guid>();
                    using (core.SuspendPresentationRecalculation())
                    {
                        for (int index = 0; index < 24; index++)
                        {
                            Guid symbolId = AddTrustedSymbol(core, fixture.SenseId, (char)(0x0400 + index));
                            Guid wordId = AddTrustedWord(core, fixture.SenseId, fixture.UsageId, symbolId);
                            Guid targetNodeId = NodeIdFor(core, NodeTargetKind.Word, wordId);
                            Guid assertionId = Guid.NewGuid();
                            NodeLinkProvenance provenance = new NodeLinkProvenance(assertionId, NodeLinkOrigin.User,
                                DateTimeOffset.UtcNow, sourceTargetId: fixture.WordId, confidence: 0.4);
                            Program.Assert(core.AddTrustedLink(new NodeLink(fixture.WordNodeId, targetNodeId,
                                NodeRelationType.Custom, 0.4, $"perf-{index}", provenance)),
                                "Performance smoke assertion should add.");
                            assertionIds.Add(assertionId);
                        }
                    }

                    Stopwatch updateTimer = Stopwatch.StartNew();
                    foreach (Guid assertionId in assertionIds)
                        Program.Assert(core.UpdateTrustedLinkWeight(assertionId, 0.55), "Indexed assertion update should succeed.");
                    updateTimer.Stop();

                    Stopwatch provenanceTimer = Stopwatch.StartNew();
                    int reverseLookupCount = 0;
                    for (int iteration = 0; iteration < 24; iteration++)
                        reverseLookupCount += core.GetTrustedLinksByProvenanceTarget(fixture.WordId).Count;
                    provenanceTimer.Stop();
                    Program.Assert(reverseLookupCount == 24 * assertionIds.Count,
                        "Indexed provenance lookups should return all matching assertions.");

                    Stopwatch removeTimer = Stopwatch.StartNew();
                    foreach (Guid assertionId in assertionIds)
                        Program.Assert(core.RemoveTrustedLink(assertionId), "Indexed assertion removal should succeed.");
                    removeTimer.Stop();
                    Program.Assert(core.GetTrustedLinksByProvenanceTarget(fixture.WordId).Count == 0,
                        "Removing indexed assertions should clean provenance indexes.");

                    Stopwatch writeTimer = Stopwatch.StartNew();
                    core.StreamTrustedDictionariesToDisk(directory);
                    writeTimer.Stop();
                    core.StreamTrustedDictionariesFromDisk(directory, true, false, 1);
                    Stopwatch validateTimer = Stopwatch.StartNew();
                    core.ValidateDiskStore();
                    validateTimer.Stop();
                    Console.WriteLine($"PERF baseline nodes={core.GetTrustedNodeCount()} links={core.GetTrustedLinkCount()} " +
                        $"updatesMs={updateTimer.Elapsed.TotalMilliseconds:F3} provenanceMs={provenanceTimer.Elapsed.TotalMilliseconds:F3} " +
                        $"removesMs={removeTimer.Elapsed.TotalMilliseconds:F3} checkpointWriteMs={writeTimer.Elapsed.TotalMilliseconds:F3} " +
                        $"checkpointValidateMs={validateTimer.Elapsed.TotalMilliseconds:F3}");
                }
                finally
                {
                    core.ResetCore();
                    if (Directory.Exists(directory)) Directory.Delete(directory, true);
                }
            };
        }

        // Pass/fail budgets for the 10k-node/100k-link scale gate. Calibrated from measured runs
        // (provenance ~0.13ms, incremental ~0.6ms, full recalc ~290ms, checkpoint write ~1.6s) with
        // roughly 3x headroom. Set OPEN_LRD_SCALE_BUDGET_MULTIPLIER (e.g. 2.0) to loosen them on slower hosts.
        private const double ScaleProvenanceLookupBudgetMs = 5.0;
        private const double ScaleIncrementalUpdateBudgetMs = 5.0;
        private const double ScaleFullPresentationRecalcBudgetMs = 1000.0;
        private const double ScaleCheckpointWriteBudgetMs = 5000.0;

        /// <summary>Runs the seeded scale gate across several graph sizes and seeds for link-path search timing.</summary>
        internal static void RunLinkPathBenchmark()
        {
            (int Nodes, int Links)[] sizes = { (1_000, 10_000), (5_000, 50_000), (10_000, 100_000), (20_000, 200_000) };
            int[] seeds = { 42, 7, 99 };
            foreach ((int nodes, int links) in sizes)
            {
                foreach (int seed in seeds)
                {
                    RunSeededScaleCalibrationGate(nodes, links, seed, enforceBudgets: false)();
                }
            }
        }

        internal static Action RunSeededScaleCalibrationGate(int targetNodeCount = 10_000, int targetLinkCount = 100_000, int seed = 42, bool enforceBudgets = true)
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                ResetCore();
                int baselineLinkCount = core.GetTrustedLinkCount();
                Random rng = new Random(seed);
                string directory = Path.Combine(Path.GetTempPath(), "open-lrd-scale-gate-" + Guid.NewGuid().ToString("N"));
                try
                {
                    Guid NextDeterministicGuid()
                    {
                        byte[] bytes = new byte[16];
                        rng.NextBytes(bytes);
                        if (bytes.All(b => b == 0)) bytes[0] = 1;
                        return new Guid(bytes);
                    }

                    List<Guid> nodeIds = new List<Guid>(targetNodeCount);
                    List<Guid> senseIds = new List<Guid>(targetNodeCount);
                    Guid primarySourceId = NextDeterministicGuid();
                    List<Guid> trackedAssertions = new List<Guid>(32);

                    using (core.SuspendPresentationRecalculation())
                    {
                        int sensesToCreate = Math.Max(16, targetNodeCount - core.GetTrustedNodeCount());
                        for (int i = 0; i < sensesToCreate; i++)
                        {
                            Guid senseId = i == 0 ? primarySourceId : NextDeterministicGuid();
                            Program.Assert(core.AddTrustedSense(new SenseBox(senseId)), "Scale sense should be trusted.");
                            senseIds.Add(senseId);
                            nodeIds.Add(core.GetTrustedNodeByTarget(NodeTargetKind.Sense, senseId)!.GetNodeID());
                        }

                        int linksCreated = 0;
                        while (linksCreated < targetLinkCount)
                        {
                            Guid sourceNodeId = nodeIds[rng.Next(nodeIds.Count)];
                            Guid targetNodeId = nodeIds[rng.Next(nodeIds.Count)];
                            if (sourceNodeId == targetNodeId) continue;
                            Guid assertionId = NextDeterministicGuid();
                            Guid? provenanceTarget = (linksCreated < 64) ? primarySourceId : null;
                            double weight = 0.25 + (rng.NextDouble() * 0.7);
                            NodeLinkProvenance prov = new NodeLinkProvenance(
                                assertionId, NodeLinkOrigin.Reasoning, DateTimeOffset.UnixEpoch,
                                author: "scale-harness", sourceTargetId: provenanceTarget, confidence: weight);
                            NodeLink link = new NodeLink(sourceNodeId, targetNodeId, NodeRelationType.Custom, weight, $"s-{linksCreated}", prov);
                            if (core.AddTrustedLink(link))
                            {
                                if (trackedAssertions.Count < 32) trackedAssertions.Add(assertionId);
                                linksCreated++;
                            }
                        }
                    }

                    Program.Assert(core.GetTrustedNodeCount() == targetNodeCount,
                        $"Scale gate should seed exactly {targetNodeCount} trusted nodes.");
                    Program.Assert(core.GetTrustedLinkCount() - baselineLinkCount == targetLinkCount,
                        $"Scale gate should add exactly {targetLinkCount} seeded links on top of the baseline.");

                    // Link path search latency on the seeded graph (MaxHops 6, Yen K = 17), reported as averages per search.
                    LinkLearningOptions searchOptions = new LinkLearningOptions(1.0, 10.0, 0.5, 0.2, 0.5, 6, 200_000_000);
                    Stopwatch bestWatch = new Stopwatch();
                    Stopwatch yenWatch = new Stopwatch();
                    int searches = 0, found = 0, truncatedCount = 0, maximumTies = 0;
                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        Guid from = nodeIds[rng.Next(nodeIds.Count)];
                        Guid to = nodeIds[rng.Next(nodeIds.Count)];
                        if (from == to) continue;
                        searches++;
                        bestWatch.Start();
                        LinkPathSearchResult result = core.FindBestLinkPath(from, to, searchOptions);
                        bestWatch.Stop();
                        if (result.Best != null) found++;
                        if (result.Truncated) truncatedCount++;
                        maximumTies = Math.Max(maximumTies, result.Ties.Count);
                    }
                    // Comparison timing with MaxHops 2, which bounds the search space. Not the same workload as bestPathMsAvg.
                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        Guid from = nodeIds[rng.Next(nodeIds.Count)];
                        Guid to = nodeIds[rng.Next(nodeIds.Count)];
                        if (from == to) continue;
                        yenWatch.Start();
                        core.FindBestLinkPath(from, to, new LinkLearningOptions(1.0, 10.0, 0.5, 0.2, 0.5, 2, 200_000_000));
                        yenWatch.Stop();
                    }
                    Console.WriteLine($"PERF link-path search nodes={targetNodeCount} links={targetLinkCount} seed={seed} searches={searches} " +
                        $"found={found} truncated={truncatedCount} maxTies={maximumTies} " +
                        $"searchMsAvg={bestWatch.Elapsed.TotalMilliseconds / Math.Max(1, searches):F2} " +
                        $"maxHops2MsAvg={yenWatch.Elapsed.TotalMilliseconds / Math.Max(1, searches):F2}");

                    // 1. O(1) link lookup & reverse provenance lookup
                    Stopwatch provenanceLookupTimer = Stopwatch.StartNew();
                    List<NodeLink> byProvenance = core.GetTrustedLinksByProvenanceTarget(primarySourceId);
                    provenanceLookupTimer.Stop();
                    Program.Assert(byProvenance.Count == 64, "Reverse provenance index should locate all 64 tagged assertions.");

                    // 2. Incremental link weight update (with presentation suspended to measure O(1) index/graph mutation)
                    Stopwatch incrementalUpdateTimer;
                    using (core.SuspendPresentationRecalculation())
                    {
                        incrementalUpdateTimer = Stopwatch.StartNew();
                        Program.Assert(core.UpdateTrustedLinkWeight(trackedAssertions[0], 0.99), "Assertion weight update should succeed at scale.");
                        incrementalUpdateTimer.Stop();
                    }

                    // 3. Full O(N + E) presentation recalculation
                    Stopwatch fullRecalcTimer = Stopwatch.StartNew();
                    core.RecalculateAllNodePresentations();
                    fullRecalcTimer.Stop();

                    // 4. Checkpoint write (serialize + incremental SHA256)
                    Stopwatch checkpointWriteTimer = Stopwatch.StartNew();
                    core.StreamTrustedDictionariesToDisk(directory);
                    checkpointWriteTimer.Stop();

                    Program.Assert(Directory.Exists(directory) && Directory.GetFiles(directory).Length > 0,
                        "Scale gate checkpoint should be written to disk.");

                    double multiplier = ScaleGateBudgetMultiplier();
                    double provenanceMs = provenanceLookupTimer.Elapsed.TotalMilliseconds;
                    double incrementalMs = incrementalUpdateTimer.Elapsed.TotalMilliseconds;
                    double fullRecalcMs = fullRecalcTimer.Elapsed.TotalMilliseconds;
                    double checkpointMs = checkpointWriteTimer.Elapsed.TotalMilliseconds;

                    Console.WriteLine($"SCALE GATE (Random(42)) nodes={core.GetTrustedNodeCount()} links={core.GetTrustedLinkCount()} " +
                        $"provenanceLookupMs={provenanceMs:F3}/{ScaleProvenanceLookupBudgetMs * multiplier:F1} " +
                        $"incrementalUpdateMs={incrementalMs:F3}/{ScaleIncrementalUpdateBudgetMs * multiplier:F1} " +
                        $"fullPresentationRecalcMs={fullRecalcMs:F3}/{ScaleFullPresentationRecalcBudgetMs * multiplier:F1} " +
                        $"checkpointWriteMs={checkpointMs:F3}/{ScaleCheckpointWriteBudgetMs * multiplier:F1} (budgets, multiplier {multiplier:F2})");

                    List<string> violations = new List<string>();
                    AddBudgetViolation(violations, "provenance lookup", provenanceMs, ScaleProvenanceLookupBudgetMs * multiplier);
                    AddBudgetViolation(violations, "incremental link weight update", incrementalMs, ScaleIncrementalUpdateBudgetMs * multiplier);
                    AddBudgetViolation(violations, "full presentation recalculation", fullRecalcMs, ScaleFullPresentationRecalcBudgetMs * multiplier);
                    AddBudgetViolation(violations, "checkpoint write", checkpointMs, ScaleCheckpointWriteBudgetMs * multiplier);
                    if (enforceBudgets)
                    {
                        Program.Assert(violations.Count == 0,
                            "Scale gate budget exceeded: " + string.Join("; ", violations));
                    }
                }
                finally
                {
                    core.ResetCore();
                    if (Directory.Exists(directory)) Directory.Delete(directory, true);
                }
            };
        }

        private static Action PagedLinkAndTargetQueriesAreDeterministic()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                for (int i = 0; i < 5; i++)
                {
                    Program.Assert(core.AddTrustedLink(fixture.WordNodeId, fixture.SenseNodeId, NodeRelationType.Custom,
                        0.3 + i * 0.1, $"page-{i}"), "Custom link should be added for paging.");
                }

                List<NodeLink> allOutgoing = core.GetOutgoingLinks(fixture.WordNodeId, NodeRelationType.Custom);
                Program.Assert(allOutgoing.Count == 5, "Five custom outgoing links should be visible.");
                List<NodeLink> pagedOutgoing = new List<NodeLink>();
                for (int offset = 0; offset < 5; offset += 2)
                {
                    pagedOutgoing.AddRange(core.GetOutgoingLinks(fixture.WordNodeId, NodeRelationType.Custom, limit: 2, offset: offset));
                }
                Program.Assert(pagedOutgoing.SequenceEqual(allOutgoing),
                    "Outgoing pages should concatenate to the full deterministic result.");

                List<NodeLink> allIncoming = core.GetIncomingLinks(fixture.SenseNodeId, NodeRelationType.Custom);
                Program.Assert(allIncoming.Count == 5, "Five custom incoming links should be visible.");
                Program.Assert(core.GetIncomingLinks(fixture.SenseNodeId, NodeRelationType.Custom, limit: 2, offset: 3)
                    .SequenceEqual(allIncoming.Skip(3).Take(2)), "Incoming pages should slice the full deterministic result.");
                Program.Assert(core.GetIncomingLinks(fixture.SenseNodeId, NodeRelationType.Custom, offset: 99).Count == 0,
                    "An offset past the end should return an empty page.");
                Program.Assert(core.GetIncomingLinks(fixture.SenseNodeId, NodeRelationType.Custom, limit: 0).Count == 0,
                    "A zero limit should return an empty page.");
                Program.AssertThrows<ArgumentOutOfRangeException>(() => core.GetOutgoingLinks(fixture.WordNodeId, offset: -1),
                    "Negative outgoing offsets should be rejected.");
                Program.AssertThrows<ArgumentOutOfRangeException>(() => core.GetIncomingLinks(fixture.SenseNodeId, limit: -1),
                    "Negative incoming limits should be rejected.");

                for (int i = 0; i < 4; i++)
                {
                    Node labeled = new Node(NodeTargetKind.Word, fixture.WordId, $"alt-{i}");
                    Program.Assert(core.SetUntrustedNode(labeled), "Labeled word node should stage.");
                    Program.Assert(core.ConvertUntrustedNodeToTrusted(labeled.GetNodeID()), "Labeled word node should promote.");
                }
                IReadOnlyList<Node> allTargetNodes = core.GetTrustedNodesByTarget(NodeTargetKind.Word, fixture.WordId);
                Program.Assert(allTargetNodes.Count == 5, "Canonical and labeled nodes should all be listed by target.");
                Program.Assert(core.GetTrustedNodesByTarget(NodeTargetKind.Word, fixture.WordId, limit: 2, offset: 1)
                        .Select(node => node.GetNodeID())
                        .SequenceEqual(allTargetNodes.Skip(1).Take(2).Select(node => node.GetNodeID())),
                    "By-target pages should slice the full deterministic result.");
                Program.Assert(core.GetTrustedNodesByTarget(NodeTargetKind.Word, fixture.WordId, limit: 3, offset: 4).Count == 1,
                    "The final by-target page should contain the remaining node.");
                Program.AssertThrows<ArgumentOutOfRangeException>(
                    () => core.GetTrustedNodesByTarget(NodeTargetKind.Word, fixture.WordId, limit: -1),
                    "Negative by-target limits should be rejected.");
            };
        }

        private static Action LinkRemovalKeepsSkillsGraphSynchronized()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                NodeLinkProvenance first = new NodeLinkProvenance(Guid.NewGuid(), NodeLinkOrigin.User,
                    DateTimeOffset.UtcNow, "author-a", confidence: 0.6);
                NodeLinkProvenance second = new NodeLinkProvenance(Guid.NewGuid(), NodeLinkOrigin.User,
                    DateTimeOffset.UtcNow, "author-b", confidence: 0.6);
                Program.Assert(core.AddTrustedLink(fixture.WordNodeId, fixture.SenseNodeId, NodeRelationType.Custom, 0.6, "edge-a", first),
                    "First evidence-backed link should be added.");
                Program.Assert(core.AddTrustedLink(fixture.WordNodeId, fixture.SenseNodeId, NodeRelationType.Custom, 0.6, "edge-b", second),
                    "Second evidence-backed link should be added.");
                Program.Assert(core.AddTrustedLink(fixture.WordNodeId, fixture.SymbolNodeId, NodeRelationType.Custom, 0.7, "edge-c"),
                    "Unrelated link should be added.");
                Program.Assert(core.BuildSkillsGraphSnapshot().EdgeCount == core.GetTrustedLinkCount(),
                    "Skills graph edges should mirror trusted links before removal.");

                Program.Assert(core.RemoveTrustedLink(first.AssertionId), "Assertion-based removal should succeed.");
                Program.Assert(core.BuildSkillsGraphSnapshot().EdgeCount == core.GetTrustedLinkCount(),
                    "Skills graph edges should mirror trusted links after assertion removal.");
                Program.Assert(!core.RemoveTrustedLink(first.AssertionId), "Removing an already removed assertion should return false.");

                Program.Assert(core.RemoveTrustedLink(fixture.WordNodeId, fixture.SymbolNodeId, NodeRelationType.Custom, "edge-c"),
                    "Exact link removal should succeed.");
                Program.Assert(core.BuildSkillsGraphSnapshot().EdgeCount == core.GetTrustedLinkCount(),
                    "Skills graph edges should mirror trusted links after exact removal.");
                List<NodeLink> remaining = core.GetOutgoingLinks(fixture.WordNodeId, NodeRelationType.Custom);
                Program.Assert(remaining.Count == 1 && remaining[0].Provenance.AssertionId == second.AssertionId,
                    "Only the second assertion should remain after removals.");
            };
        }

        private static Guid DeterministicAssertionId(int index)
        {
            byte[] bytes = new byte[16];
            BitConverter.GetBytes(index).CopyTo(bytes, 0);
            bytes[15] = 0xA5;
            return new Guid(bytes);
        }

        private static List<Guid> AddSearchSenses(LRD_Core core, int count)
        {
            List<Guid> nodes = new List<Guid>(count);
            for (int i = 0; i < count; i++)
            {
                Guid senseId = Guid.NewGuid();
                Program.Assert(core.AddTrustedSense(new SenseBox(senseId)), "Search sense should be trusted.");
                nodes.Add(core.GetTrustedNodeByTarget(NodeTargetKind.Sense, senseId)!.GetNodeID());
            }
            return nodes;
        }

        private static int searchAssertionCounter;

        private static void AddSearchLink(LRD_Core core, Guid from, Guid to, double weight)
        {
            int assertionIndex = ++searchAssertionCounter;
            Guid assertionId = DeterministicAssertionId(assertionIndex);
            NodeLinkProvenance provenance = new NodeLinkProvenance(assertionId, NodeLinkOrigin.Reasoning,
                DateTimeOffset.UnixEpoch, author: "search", confidence: weight);
            NodeLink link = new NodeLink(from, to, NodeRelationType.Custom, weight, "e-" + assertionIndex, provenance);
            Program.Assert(core.AddTrustedLink(link), "Search link should be added.");
        }

        /// <summary>Layered graph: every node links to every node in the next layer. All weights equal, so ties abound.</summary>
        private static List<List<Guid>> BuildLayeredGraph(LRD_Core core, int layers, int width, double weight)
        {
            List<List<Guid>> result = new List<List<Guid>>(layers);
            for (int layer = 0; layer < layers; layer++) result.Add(AddSearchSenses(core, width));
            for (int layer = 0; layer + 1 < layers; layer++)
                foreach (Guid from in result[layer])
                    foreach (Guid to in result[layer + 1])
                        AddSearchLink(core, from, to, weight);
            return result;
        }

        /// <summary>Chain where every consecutive pair is joined by several parallel assertions of equal weight.</summary>
        private static List<Guid> BuildParallelChain(LRD_Core core, int length, int parallel, double weight)
        {
            List<Guid> nodes = AddSearchSenses(core, length);
            for (int i = 0; i + 1 < length; i++)
                for (int p = 0; p < parallel; p++)
                    AddSearchLink(core, nodes[i], nodes[i + 1], weight);
            return nodes;
        }

        /// <summary>
        /// Worst-case search benchmark (plan gap 6). Tie-heavy layered graph and parallel-edge chain, both with equal
        /// weights, so Yen's algorithm must find and truncate many tied routes. Also checks that a MaxHops far above
        /// the node bound returns the same result as the bounded search. Heavy: runs under --scale-gate.
        /// </summary>
        internal static Action RunWorstCaseSearchBenchmark()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                ResetCore();
                try
                {
                    using (core.SuspendPresentationRecalculation())
                    {
                        List<List<Guid>> layered = BuildLayeredGraph(core, 20, 8, 0.9);
                        List<Guid> chain = BuildParallelChain(core, 50, 4, 0.9);
                        int nodeCount = core.GetTrustedNodeCount();
                        int linkCount = core.GetTrustedLinkCount();
                        Console.WriteLine($"PERF worst-case graph nodes={nodeCount} links={linkCount}");

                        LinkLearningOptions exact = new LinkLearningOptions(1.0, 10.0, 0.5, 0.2, 0.5, 19, 200_000_000);
                        LinkLearningOptions loose = new LinkLearningOptions(1.0, 10.0, 0.5, 0.2, 0.5, 100_000, 200_000_000);

                        Stopwatch layeredWatch = Stopwatch.StartNew();
                        LinkPathSearchResult layeredResult = core.FindBestLinkPath(layered[0][0], layered[19][0], exact);
                        layeredWatch.Stop();
                        Program.Assert(layeredResult.Best != null && layeredResult.Truncated && layeredResult.Ties.Count == TieCapForBenchmark,
                            "Layered tie-heavy search should find a route and truncate ties at the cap.");
                        Program.Assert(layeredResult.Ties.All(path => path.Hops == 19 && path.AssertionIds.Distinct().Count() == 19),
                            "Every layered route should be loopless with one assertion per hop.");

                        LinkPathSearchResult layeredLoose = core.FindBestLinkPath(layered[0][0], layered[19][0], loose);
                        Program.Assert(layeredLoose.Ties.Select(p => string.Join(",", p.AssertionIds)).SequenceEqual(layeredResult.Ties.Select(p => string.Join(",", p.AssertionIds))),
                            "A MaxHops far above the node bound must return the same ties as the bounded search.");

                        Stopwatch chainWatch = Stopwatch.StartNew();
                        LinkLearningOptions chainExact = new LinkLearningOptions(1.0, 10.0, 0.5, 0.2, 0.5, 49, 200_000_000);
                        LinkPathSearchResult chainResult = core.FindBestLinkPath(chain[0], chain[49], chainExact);
                        chainWatch.Stop();
                        Program.Assert(chainResult.Best != null && chainResult.Truncated && chainResult.Ties.Count == TieCapForBenchmark,
                            "Parallel-edge search should find a route and truncate ties at the cap.");
                        Program.Assert(chainResult.Ties.All(path => path.Hops == 49 && path.AssertionIds.Distinct().Count() == 49),
                            "Every parallel-edge route should use one distinct parallel assertion per hop.");

                        Stopwatch looseWatch = Stopwatch.StartNew();
                        LinkPathSearchResult chainLoose = core.FindBestLinkPath(chain[0], chain[49], loose);
                        looseWatch.Stop();
                        Program.Assert(chainLoose.Ties.Count == chainResult.Ties.Count,
                            "A MaxHops far above the node bound must not change the parallel-edge result.");

                        Console.WriteLine($"PERF tie-heavy layered 20x8 maxHops=19 ties={layeredResult.Ties.Count} truncated={layeredResult.Truncated} " +
                            $"searchMs={layeredWatch.Elapsed.TotalMilliseconds:F1}");
                        Console.WriteLine($"PERF tie-heavy layered 20x8 maxHops=100000 (clamped to {nodeCount - 1}) searchMs={looseWatch.Elapsed.TotalMilliseconds:F1}");
                        Console.WriteLine($"PERF parallel chain 50x4 maxHops=49 ties={chainResult.Ties.Count} truncated={chainResult.Truncated} " +
                            $"searchMs={chainWatch.Elapsed.TotalMilliseconds:F1}");
                    }
                }
                finally
                {
                    core.ResetCore();
                }
            };
        }

        private const int TieCapForBenchmark = 16;

        private static double ScaleGateBudgetMultiplier()
        {
            string? raw = Environment.GetEnvironmentVariable("OPEN_LRD_SCALE_BUDGET_MULTIPLIER");
            return double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value)
                && value > 0 && !double.IsInfinity(value) && !double.IsNaN(value)
                ? value
                : 1.0;
        }

        private static void AddBudgetViolation(List<string> violations, string operation, double measuredMs, double budgetMs)
        {
            if (measuredMs > budgetMs)
            {
                violations.Add($"{operation} took {measuredMs:F3}ms (budget {budgetMs:F1}ms)");
            }
        }

        private static Action RcAnswerStagesUntrustedOnly()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                core.ResetCore();
                OutputGateTests.InitCoreWithTestGate(core);
                Guid sessionId = Guid.NewGuid();
                Program.Assert(core.AddRcSession(new RcSession(sessionId, new[]
                    { new RcTurn(Guid.NewGuid(), RcTurnKind.Reasoning, "think", 1, 1, "boxed", null) })),
                    "Session should be added before staging an answer.");

                int trustedNodesBefore = core.GetTrustedNodeCount();
                int trustedSentencesBefore = core.GetTrustedNodeIds(NodeTargetKind.Sentence).Count;
                Guid sentenceId = core.StageRcAnswer(sessionId, "x4");
                Program.Assert(core.GetUntrustedSentenceBox(sentenceId) != null,
                    "The answer should be staged as an untrusted sentence.");
                Program.Assert(core.GetTrustedSentenceBox(sentenceId) == null,
                    "The answer must not be trusted by staging.");
                Program.Assert(core.GetTrustedNodeCount() == trustedNodesBefore &&
                    core.GetTrustedNodeIds(NodeTargetKind.Sentence).Count == trustedSentencesBefore,
                    "Staging an answer must not add trusted nodes or sentences.");
                Program.Assert(core.StageRcAnswer(sessionId, "x4") == sentenceId,
                    "Staging the same answer again should reuse the staged sentence.");

                Program.AssertThrows<KeyNotFoundException>(() => core.StageRcAnswer(Guid.NewGuid(), "x4"),
                    "Staging for an unknown session should be rejected.");
                Program.AssertThrows<ArgumentException>(() => core.StageRcAnswer(sessionId, "   "),
                    "An empty answer should be rejected.");
            };
        }

        private static Action LinkPathSearchMatchesExhaustiveEnumeration()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                LexicalFixture fixture = BuildLexicalChain();
                Random rng = new Random(7);
                const double lambda = 0.7;
                int comparisons = 0;
                for (int iteration = 0; iteration < 40; iteration++)
                {
                    Guid senseId = Guid.NewGuid();
                    Program.Assert(core.AddTrustedSense(new SenseBox(senseId)), "Brute-force sense should be trusted.");
                    List<Guid> nodes = new List<Guid>();
                    for (int index = 0; index < 6; index++)
                    {
                        Guid symbolId = AddTrustedSymbol(core, senseId, (char)('A' + index));
                        Guid wordId = AddTrustedWord(core, senseId, fixture.UsageId, symbolId);
                        nodes.Add(NodeIdFor(core, NodeTargetKind.Word, wordId));
                    }

                    string author = "brute-" + iteration;
                    using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                    {
                        for (int from = 0; from < nodes.Count; from++)
                        for (int to = 0; to < nodes.Count; to++)
                        {
                            if (from == to || rng.NextDouble() > 0.35) continue;
                            // One in four edges has weight 1, which gives zero log-weight; costs below may be zero too.
                            double weight = rng.Next(4) == 0 ? 1.0 : 0.2 + 0.8 * rng.NextDouble();
                            batch.AddReasoningLink(nodes[from], nodes[to], NodeRelationType.Custom, weight,
                                $"e-{from}-{to}", author);
                        }
                        batch.Commit();
                    }

                    List<NodeLink> links = core.GetAllTrustedLinks(NodeRelationType.Custom, NodeLinkOrigin.Reasoning, author, 0.0, null);
                    using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                    {
                        foreach (NodeLink link in links)
                        {
                            double baseCost = rng.Next(3) == 0 ? 0.0 : rng.NextDouble();
                            batch.StageLinkWeightUpdate(link.Provenance.AssertionId, link.Weight, new LinkCost(baseCost, 0.0));
                        }
                        batch.Commit();
                    }

                    Dictionary<Guid, List<NodeLink>> adjacency = links.GroupBy(link => link.SourceNodeId)
                        .ToDictionary(group => group.Key, group => group.ToList());
                    for (int pair = 0; pair < 6; pair++)
                    {
                        Guid source = nodes[pair];
                        Guid target = nodes[(pair + 3) % nodes.Count];
                        foreach (int maxHops in new[] { 2, 4 })
                        {
                            LinkLearningOptions options = new LinkLearningOptions(lambda, 10.0, 0.5, 0.2, 0.5, maxHops, 10_000_000);
                            LinkPathSearchResult yen = core.FindBestLinkPath(source, target, options);

                            List<LinkPathCandidate> brute = new List<LinkPathCandidate>();
                            List<(Guid Assertion, double Weight, double Cost)> stack = new List<(Guid, double, double)>();
                            void Enumerate(Guid node, HashSet<Guid> visited)
                            {
                                if (!adjacency.TryGetValue(node, out List<NodeLink>? outgoing)) return;
                                foreach (NodeLink link in outgoing)
                                {
                                    if (!(link.Weight > 0.0) || visited.Contains(link.TargetNodeId)) continue;
                                    double cost = Math.Min(core.GetLinkCost(link.Provenance.AssertionId)?.Base ?? 0.0, 10.0);
                                    stack.Add((link.Provenance.AssertionId, link.Weight, cost));
                                    if (link.TargetNodeId == target)
                                    {
                                        brute.Add(new LinkPathCandidate(stack.Select(e => e.Assertion).ToList(),
                                            stack.Select(e => e.Weight).ToList(), stack.Select(e => e.Cost).ToList()));
                                    }
                                    else if (stack.Count < maxHops)
                                    {
                                        visited.Add(link.TargetNodeId);
                                        Enumerate(link.TargetNodeId, visited);
                                        visited.Remove(link.TargetNodeId);
                                    }
                                    stack.RemoveAt(stack.Count - 1);
                                }
                            }
                            Enumerate(source, new HashSet<Guid> { source });
                            LinkPathSearchResult reference = LinkPathSelection.Select(brute, lambda, 16);

                            comparisons++;
                            Program.Assert((reference.Best == null) == (yen.Best == null),
                                "Yen and exhaustive search should agree on whether a path exists.");
                            if (reference.Best == null) continue;
                            Program.Assert(Math.Abs(reference.Score - yen.Score) < 1e-9,
                                "Yen and exhaustive search should find the same best score.");
                            Program.Assert(reference.Truncated == yen.Truncated,
                                "Yen and exhaustive search should agree on tie truncation.");
                            if (!reference.Truncated)
                            {
                                Program.Assert(reference.Ties.Select(t => string.Join(",", t.AssertionIds))
                                    .SequenceEqual(yen.Ties.Select(t => string.Join(",", t.AssertionIds))),
                                    "Yen and exhaustive search should report the same ties in the same order.");
                            }
                        }
                    }
                }
                Program.Assert(comparisons >= 200, "The randomized comparison should cover many searches.");
            };
        }

        private static Action LinkPathSearchEdgeCases()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                LexicalFixture fixture = BuildLexicalChain();
                Guid senseId = Guid.NewGuid();
                Program.Assert(core.AddTrustedSense(new SenseBox(senseId)), "Edge-case sense should be trusted.");
                List<Guid> nodes = Enumerable.Range(0, 24).Select(index =>
                    NodeIdFor(core, NodeTargetKind.Word, AddTrustedWord(core, senseId, fixture.UsageId,
                        AddTrustedSymbol(core, senseId, (char)('A' + index))))).ToList();
                Guid source = nodes[0];
                Guid target = nodes[1];

                // Hop limit is hard: a cheaper two-hop route must lose to the direct link when only one hop is allowed.
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.AddReasoningLink(source, target, NodeRelationType.Custom, 0.5, "hop-direct", "edge");
                    batch.AddReasoningLink(source, nodes[2], NodeRelationType.Custom, 0.99, "hop-a", "edge");
                    batch.AddReasoningLink(nodes[2], target, NodeRelationType.Custom, 0.99, "hop-b", "edge");
                    batch.Commit();
                }
                LinkPathSearchResult oneHop = core.FindBestLinkPath(source, target, new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 1, 1000));
                Program.Assert(oneHop.Best != null && oneHop.Best.Hops == 1,
                    "With MaxHops 1 the direct link must be chosen even though a two-hop route is more likely.");
                LinkPathSearchResult twoHop = core.FindBestLinkPath(source, target, new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 2, 1000));
                Program.Assert(twoHop.Best != null && twoHop.Best.Hops == 2,
                    "With MaxHops 2 the more likely two-hop route must be chosen.");

                // Zero-cost ties: 24 parallel two-hop routes with w = 1 and cost 0 all score 0. The cap keeps 16 and flags truncation.
                Guid zeroSource = nodes[3];
                Guid zeroTarget = nodes[4];
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    for (int index = 5; index < 24; index++)
                    {
                        batch.AddReasoningLink(zeroSource, nodes[index], NodeRelationType.Custom, 1.0, $"zero-a-{index}", "edge");
                        batch.AddReasoningLink(nodes[index], zeroTarget, NodeRelationType.Custom, 1.0, $"zero-b-{index}", "edge");
                    }
                    batch.Commit();
                }
                LinkPathSearchResult zero = core.FindBestLinkPath(zeroSource, zeroTarget, new LinkLearningOptions(1.0, 10.0, 0.5, 0.2, 0.5, 2, 1_000_000));
                Program.Assert(zero.Ties.Count == 16 && zero.Truncated,
                    "Zero-cost ties beyond the cap should keep 16 paths and set Truncated.");
                Program.Assert(zero.Ties.All(path => path.Hops == 2 && path.AssertionIds.Distinct().Count() == 2),
                    "Each reported path should be loopless with distinct assertions.");

                // Assertion-once: a symmetric synonym pair yields two directed edges with one assertion. The search
                // must find the single link and never a walk that bounces back over it.
                Guid symmetricFrom = nodes[5];
                Guid symmetricTo = nodes[6];
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.AddReasoningLink(symmetricFrom, symmetricTo, NodeRelationType.Synonym, 0.8, "pair", "edge");
                    batch.Commit();
                }
                LinkPathSearchResult pair = core.FindBestLinkPath(symmetricFrom, symmetricTo, new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 5, 1000));
                Program.Assert(pair.Best != null && pair.Best.Hops == 1 && pair.Ties.Count == 1,
                    "A symmetric pair should yield exactly one one-hop path, not a path that reuses its assertion.");
            };
        }

        private static Action LabelRankingInPathSearch()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                ResetCore();
                List<Guid> nodes = AddSearchSenses(core, 8);
                const double weight = 0.9;
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.AddReasoningLink(nodes[0], nodes[1], NodeRelationType.Custom, weight, "step: first", "rank");
                    batch.AddReasoningLink(nodes[1], nodes[2], NodeRelationType.Custom, weight, "step: second", "rank");
                    batch.AddReasoningLink(nodes[0], nodes[3], NodeRelationType.Custom, weight, "plain-a", "rank");
                    batch.AddReasoningLink(nodes[3], nodes[2], NodeRelationType.Custom, weight, "plain-b", "rank");
                    batch.Commit();
                }

                Dictionary<string, double> ranking = new Dictionary<string, double>
                {
                    ["step"] = LinkLearningOptions.MaximumLabelBonus
                };
                LinkLearningOptions off = new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 2, 1000);
                LinkLearningOptions on = new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 2, 1000, ranking);
                LinkPathSearchResult offResult = core.FindBestLinkPath(nodes[0], nodes[2], off);
                LinkPathSearchResult onResult = core.FindBestLinkPath(nodes[0], nodes[2], on);
                Program.Assert(offResult.Ties.Count == 2, "With ranking off, the labeled and unlabeled two-hop paths should tie.");
                Program.Assert(onResult.Best != null && onResult.Best.Labels != null &&
                    onResult.Best.Labels.All(label => LinkLearningMath.LabelKey(label) == "step"),
                    "With ranking on, the labeled two-hop path should win.");
                Program.Assert(onResult.Score > offResult.Score,
                    "The labeled path score should exceed the unlabeled score because of its bonus.");
                Program.Assert(onResult.Best!.SearchCosts != null && onResult.Best.SearchCosts.All(cost => cost >= 0.0),
                    "Ranked search edge costs must never be negative.");

                // A bonus larger than the edge cost clamps the edge to zero instead of going negative.
                Guid clampSource = nodes[4];
                Guid clampTarget = nodes[5];
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.AddReasoningLink(clampSource, clampTarget, NodeRelationType.Custom, 1.0, "step: zero", "clamp");
                    batch.Commit();
                }
                LinkPathSearchResult clamped = core.FindBestLinkPath(clampSource, clampTarget, on);
                Program.Assert(clamped.Best != null && clamped.Best.SearchCosts != null &&
                    clamped.Best.SearchCosts.Count == 1 && clamped.Best.SearchCosts[0] == 0.0,
                    "A bonus larger than the edge cost should clamp the search cost to zero.");
                Program.Assert(clamped.Score == 0.0, "The clamped single-edge path should score zero.");

                // Exhaustive comparison with ranking on.
                Random rng = new Random(29);
                const double lambda = 0.7;
                int checks = 0;
                for (int iteration = 0; iteration < 20; iteration++)
                {
                    List<Guid> graphNodes = AddSearchSenses(core, 5);
                    string author = "rank-brute-" + iteration;
                    using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                    {
                        for (int from = 0; from < graphNodes.Count; from++)
                        for (int to = 0; to < graphNodes.Count; to++)
                        {
                            if (from == to || rng.NextDouble() > 0.5) continue;
                            double edgeWeight = rng.Next(5) == 0 ? 1.0 : 0.2 + 0.8 * rng.NextDouble();
                            string label = rng.Next(2) == 0 ? "step: edge" : "plain";
                            batch.AddReasoningLink(graphNodes[from], graphNodes[to], NodeRelationType.Custom, edgeWeight, label, author);
                        }
                        batch.Commit();
                    }

                    List<NodeLink> links = core.GetAllTrustedLinks(NodeRelationType.Custom, NodeLinkOrigin.Reasoning, author, 0.0, null);
                    Dictionary<Guid, List<NodeLink>> adjacency = links.GroupBy(link => link.SourceNodeId)
                        .ToDictionary(group => group.Key, group => group.ToList());
                    for (int pair = 0; pair < 4; pair++)
                    {
                        Guid source = graphNodes[pair];
                        Guid target = graphNodes[(pair + 2) % graphNodes.Count];
                        foreach (int maxHops in new[] { 2, 3 })
                        {
                            LinkLearningOptions ranked = new LinkLearningOptions(lambda, 10.0, 0.5, 0.2, 0.5, maxHops, 10_000_000, ranking);
                            LinkPathSearchResult yen = core.FindBestLinkPath(source, target, ranked);

                            List<LinkPathCandidate> brute = new List<LinkPathCandidate>();
                            List<(Guid Assertion, double Weight, double Cost, double SearchCost, string? Label)> stack =
                                new List<(Guid, double, double, double, string?)>();
                            void Enumerate(Guid node, HashSet<Guid> visited)
                            {
                                if (!adjacency.TryGetValue(node, out List<NodeLink>? outgoing)) return;
                                foreach (NodeLink link in outgoing)
                                {
                                    if (!(link.Weight > 0.0) || visited.Contains(link.TargetNodeId)) continue;
                                    double cost = Math.Min(core.GetLinkCost(link.Provenance.AssertionId)?.Base ?? 0.0, 10.0);
                                    double bonus = LinkLearningMath.LabelKey(link.Label) is string key && ranking.TryGetValue(key, out double value)
                                        ? value : 0.0;
                                    double searchCost = -Math.Log(link.Weight) + lambda * cost - bonus;
                                    if (bonus > 0.0) searchCost = Math.Max(0.0, searchCost);
                                    stack.Add((link.Provenance.AssertionId, link.Weight, cost, searchCost, link.Label));
                                    if (link.TargetNodeId == target)
                                    {
                                        brute.Add(new LinkPathCandidate(
                                            stack.Select(entry => entry.Assertion).ToList(),
                                            stack.Select(entry => entry.Weight).ToList(),
                                            stack.Select(entry => entry.Cost).ToList(),
                                            stack.Select(entry => entry.SearchCost).ToList(),
                                            stack.Select(entry => entry.Label).ToList()));
                                    }
                                    else if (stack.Count < maxHops)
                                    {
                                        visited.Add(link.TargetNodeId);
                                        Enumerate(link.TargetNodeId, visited);
                                        visited.Remove(link.TargetNodeId);
                                    }
                                    stack.RemoveAt(stack.Count - 1);
                                }
                            }
                            Enumerate(source, new HashSet<Guid> { source });
                            LinkPathSearchResult reference = LinkPathSelection.Select(brute, lambda, 16);

                            checks++;
                            Program.Assert((reference.Best == null) == (yen.Best == null),
                                "Ranked Yen and exhaustive search should agree on whether a path exists.");
                            if (reference.Best == null) continue;
                            Program.Assert(Math.Abs(reference.Score - yen.Score) < 1e-9,
                                "Ranked Yen and exhaustive search should find the same best score.");
                            Program.Assert(reference.Truncated == yen.Truncated,
                                "Ranked Yen and exhaustive search should agree on tie truncation.");
                            if (!reference.Truncated)
                            {
                                Program.Assert(reference.Ties.Select(t => string.Join(",", t.AssertionIds))
                                    .SequenceEqual(yen.Ties.Select(t => string.Join(",", t.AssertionIds))),
                                    "Ranked Yen and exhaustive search should report the same ties in the same order.");
                            }
                        }
                    }
                }
                Program.Assert(checks >= 100, "The randomized ranked comparison should cover many searches.");
            };
        }

        private static Action ImportedLabelsAreExcludedFromPathSearch()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                ResetCore();
                List<Guid> nodes = AddSearchSenses(core, 4);
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.AddReasoningLink(nodes[0], nodes[1], NodeRelationType.Custom, 0.99, "bpe_merge:0", "C2");
                    batch.AddReasoningLink(nodes[1], nodes[2], NodeRelationType.Custom, 0.99, "lexicon_match:exact", "C2");
                    batch.AddReasoningLink(nodes[2], nodes[3], NodeRelationType.Custom, 0.99, "tokenizes_to:0", "C2");
                    batch.AddReasoningLink(nodes[0], nodes[3], NodeRelationType.Custom, 0.99, "bpe_merge:direct", "C2");
                    batch.AddReasoningLink(nodes[0], nodes[3], NodeRelationType.Custom, 0.99, "lexicon_match:direct", "C2");
                    batch.AddReasoningLink(nodes[0], nodes[3], NodeRelationType.Custom, 0.99, "tokenizes_to:direct", "C2");
                    batch.AddReasoningLink(nodes[0], nodes[3], NodeRelationType.Custom, 0.2, "ordinary", "C2");
                    batch.Commit();
                }

                LinkLearningOptions defaults = new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 3, 10_000);
                LinkPathSearchResult excluded = core.FindBestLinkPath(nodes[0], nodes[3], defaults);
                Program.Assert(excluded.Best != null && excluded.Best.Hops == 1 &&
                               excluded.Best.Labels!.SequenceEqual(new string?[] { "ordinary" }),
                    "Default search should ignore every BPE, lexical-match, and tokenization edge.");

                LinkLearningOptions includeImported = new LinkLearningOptions(
                    0.0, 10.0, 0.5, 0.2, 0.5, 3, 10_000, excludedLabelPrefixes: Array.Empty<string>());
                LinkPathSearchResult included = core.FindBestLinkPath(nodes[0], nodes[3], includeImported);
                Program.Assert(included.Best != null && included.Best.Hops == 1 &&
                               included.Best.Labels!.Single() is string includedLabel &&
                               new[] { "bpe_merge:", "lexicon_match:", "tokenizes_to:" }
                                   .Any(prefix => includedLabel.StartsWith(prefix, StringComparison.Ordinal)),
                    "An explicit empty exclusion list should opt into direct paths through imported labels.");

                LinkPathCandidate ordinaryCandidate = new LinkPathCandidate(
                    new[] { Guid.NewGuid() }, new[] { 0.2 }, new[] { 0.0 }, searchCosts: null,
                    labels: new string?[] { "ordinary" });
                LinkPathCandidate[] excludedCandidates = new[] { "bpe_merge:0", "lexicon_match:exact", "tokenizes_to:0" }
                    .Select(label => new LinkPathCandidate(
                        new[] { Guid.NewGuid() }, new[] { 0.99 }, new[] { 0.0 }, searchCosts: null,
                        labels: new string?[] { label }))
                    .ToArray();
                Program.Assert(excludedCandidates.All(candidate =>
                        double.IsNegativeInfinity(LinkPathSelection.Score(candidate, 0.0))),
                    "The pure default score should mark all imported-label candidates ineligible.");
                Program.Assert(excludedCandidates.All(candidate =>
                        LinkPathSelection.Score(candidate, 0.0, includeImported.ExcludedLabelPrefixes) < 0.0),
                    "An explicit empty exclusion list should score imported-label candidates normally.");
                LinkPathSearchResult selected = LinkPathSelection.Select(
                    excludedCandidates.Append(ordinaryCandidate).ToArray(), 0.0, LRD_Core.TieCap);
                Program.Assert(selected.Best == ordinaryCandidate,
                    "Pure selection should not select a candidate with a default-excluded label.");
            };
        }

        private static Action LinkPathSearchPenaltiesAndFeedback()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                Guid source = fixture.WordNodeId;
                Guid target = NodeIdFor(core, NodeTargetKind.Word,
                    AddTrustedWord(core, fixture.SenseId, fixture.UsageId, AddTrustedSymbol(core, fixture.SenseId, 'q')));
                Guid firstMiddle = NodeIdFor(core, NodeTargetKind.Word,
                    AddTrustedWord(core, fixture.SenseId, fixture.UsageId, AddTrustedSymbol(core, fixture.SenseId, 'z')));
                Guid secondMiddle = NodeIdFor(core, NodeTargetKind.Word,
                    AddTrustedWord(core, fixture.SenseId, fixture.UsageId, AddTrustedSymbol(core, fixture.SenseId, 'x')));
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.AddReasoningLink(source, target, NodeRelationType.Custom, 0.5, "direct", "t");
                    batch.AddReasoningLink(source, firstMiddle, NodeRelationType.Custom, 0.9, "a1", "t");
                    batch.AddReasoningLink(firstMiddle, target, NodeRelationType.Custom, 0.9, "a2", "t");
                    batch.AddReasoningLink(source, secondMiddle, NodeRelationType.Custom, 0.9, "b1", "t");
                    batch.AddReasoningLink(secondMiddle, target, NodeRelationType.Custom, 0.9, "b2", "t");
                    batch.Commit();
                }

                // Lambda 0: confidence alone. Two-hop 0.9 * 0.9 beats the direct 0.5 link, and the two
                // two-hop routes tie, so both are reported in tie-break order.
                LinkLearningOptions options = new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 4, 1000);
                LinkPathSearchResult search = core.FindBestLinkPath(source, target, options);
                Program.Assert(search.Best != null && search.Best.Hops == 2 && search.Ties.Count == 2 && !search.Truncated,
                    "Best path should be a two-hop route, with both equal routes reported as ties.");
                Program.Assert(search.Ties[0].AssertionIds[0].CompareTo(search.Ties[1].AssertionIds[0]) < 0,
                    "Tied paths should be ordered by lexicographic assertion ID.");

                // Feedback with outcome 0 (below threshold 0.5) adds a penalty step to each path assertion and lowers weights.
                LinkLearningOptions feedbackOptions = new LinkLearningOptions(1.0, 10.0, 0.5, 0.2, 0.5, 4, 1000);
                double scoreBeforeFeedback = core.FindBestLinkPath(source, target, feedbackOptions).Score;
                LinkFeedbackResult feedback = core.ApplyOutcomeFeedback(source, target, 0.0, 0.5, feedbackOptions);
                Program.Assert(feedback.Applied && feedback.Search.Best != null && feedback.Search.Best.Hops == 2,
                    "Feedback should apply to the selected two-hop path.");
                List<Guid> penalized = feedback.Search.Best!.AssertionIds.ToList();
                Program.Assert(penalized.All(id => core.GetLinkCost(id) is LinkCost c && Math.Abs(c.Penalty - 0.2) < 1e-12),
                    "Each assertion on the path should receive one penalty step after a low outcome.");
                Program.Assert(core.GetAllTrustedLinks(NodeRelationType.Custom, NodeLinkOrigin.Reasoning, "t", 0.0, null)
                    .Where(link => penalized.Contains(link.Provenance.AssertionId))
                    .All(link => link.Weight < 0.9),
                    "A low outcome should lower the weights of the path's assertions.");

                // The penalized route now costs more; with lambda 1 the other route wins.
                LinkPathSearchResult afterPenalty = core.FindBestLinkPath(source, target, feedbackOptions);
                // Both equal two-hop routes tie, so feedback penalizes both. The selected route's score must drop
                // by the penalty cost it gained (its weights fall a little, its cost rises by two steps).
                Program.Assert(afterPenalty.Best != null && afterPenalty.Score < scoreBeforeFeedback - 0.35,
                    "Penalties on the tied routes should lower the selected route's score.");

                // A high outcome decays penalties instead of adding to them: predict the selected path, then check each
                // of its penalties is halved (decay 0.5).
                List<Guid> selected = core.FindBestLinkPath(source, target, feedbackOptions).Best!.AssertionIds.ToList();
                Dictionary<Guid, double> beforePenalty = selected.ToDictionary(id => id, id => core.GetLinkCost(id)?.Penalty ?? 0.0);
                LinkFeedbackResult high = core.ApplyOutcomeFeedback(source, target, 1.0, 0.01, feedbackOptions);
                Program.Assert(high.Applied && high.Search.Best != null && high.Search.Best.AssertionIds.SequenceEqual(selected),
                    "The feedback step should select the predicted path.");
                Program.Assert(selected.All(id => Math.Abs(core.GetLinkCost(id)!.Value.Penalty - beforePenalty[id] * 0.5) < 1e-12),
                    "A high outcome should multiply each selected penalty by the decay factor.");

                // No route in the requested direction: nothing is applied.
                LinkFeedbackResult none = core.ApplyOutcomeFeedback(target, source, 0.5, 0.5, feedbackOptions);
                Program.Assert(!none.Applied && none.Search.Best == null,
                    "Feedback with no route should apply nothing.");

                // Budget and validation.
                LinkLearningOptions tiny = new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 4, 1);
                Program.AssertThrows<InvalidOperationException>(() => core.FindBestLinkPath(source, target, tiny),
                    "Search should fail when it exceeds MaxRelaxations.");
                Program.AssertThrows<ArgumentException>(() => core.FindBestLinkPath(Guid.NewGuid(), target, options),
                    "Search endpoints must be trusted nodes.");
                Program.AssertThrows<ArgumentOutOfRangeException>(() =>
                    core.ApplyOutcomeFeedback(source, target, double.NaN, 0.5, feedbackOptions),
                    "Outcome must be finite.");
                Program.AssertThrows<ArgumentOutOfRangeException>(() => _ = new LinkLearningOptions(-1.0, 10.0, 0.5, 0.2, 0.5, 4, 10),
                    "Lambda must be non-negative.");
                Program.AssertThrows<ArgumentOutOfRangeException>(() => _ = new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 0, 10),
                    "Maximum hops must be positive.");

                // Tie cap: 20 equal candidates report 16 ties and set Truncated.
                List<LinkPathCandidate> equal = Enumerable.Range(0, 20).Select(_ =>
                    new LinkPathCandidate(new[] { Guid.NewGuid() }, new[] { 0.5 }, new[] { 0.0 })).ToList();
                LinkPathSearchResult capped = LinkPathSelection.Select(equal, 0.0, 16);
                Program.Assert(capped.Ties.Count == 16 && capped.Truncated,
                    "Ties beyond the cap should be dropped and flagged as truncated.");
            };
        }

        private static Guid AddWordNode(LRD_Core core, LexicalFixture fixture, char symbol) =>
            NodeIdFor(core, NodeTargetKind.Word, AddTrustedWord(core, fixture.SenseId, fixture.UsageId, AddTrustedSymbol(core, fixture.SenseId, symbol)));

        private static Dictionary<Guid, double> WeightsByAssertion(LRD_Core core, NodeRelationType relation, string author) =>
            core.GetAllTrustedLinks(relation, NodeLinkOrigin.Reasoning, author, 0.0, null)
                .GroupBy(link => link.Provenance.AssertionId)
                .ToDictionary(group => group.Key, group => group.First().Weight);

        private static Action ParallelEdgesAndHopBoundSmall()
        {
            return () =>
            {
                ResetCore();
                LRD_Core core = LRD_Core.Instance;
                List<Guid> nodes = AddSearchSenses(core, 3);
                // Three parallel direct assertions of equal weight, plus a longer route that must not win.
                for (int p = 0; p < 3; p++) AddSearchLink(core, nodes[0], nodes[2], 0.9);
                AddSearchLink(core, nodes[0], nodes[1], 0.9);
                AddSearchLink(core, nodes[1], nodes[2], 0.9);

                LinkLearningOptions bounded = new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 3, 1000);
                LinkLearningOptions oversized = new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 100_000, 1000);
                LinkPathSearchResult direct = core.FindBestLinkPath(nodes[0], nodes[2], bounded);
                Program.Assert(direct.Ties.Count == 3 && !direct.Truncated && direct.Ties.All(p => p.Hops == 1),
                    "Each parallel assertion should be its own one-hop tie.");
                Program.Assert(direct.Ties.Select(p => p.AssertionIds[0]).Distinct().Count() == 3,
                    "Parallel ties should use distinct assertions.");

                LinkPathSearchResult over = core.FindBestLinkPath(nodes[0], nodes[2], oversized);
                Program.Assert(over.Ties.Select(p => string.Join(",", p.AssertionIds)).SequenceEqual(direct.Ties.Select(p => string.Join(",", p.AssertionIds))),
                    "MaxHops above the node bound must return the same ties.");
                ResetCore();
            };
        }

        private static Action StageRcAnswerMidStageFailureRollsBack()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                ResetCore(); OutputGateTests.InitCoreWithTestGate(LRD_Core.Instance);
                Guid sessionId = Guid.NewGuid();
                Program.Assert(core.AddRcSession(new RcSession(sessionId, new[]
                    { new RcTurn(Guid.NewGuid(), RcTurnKind.Reasoning, "think", 1, 1, "boxed", null) })),
                    "Session should be added for the staging test.");
                // Pre-existing untrusted entries must survive a failed call untouched.
                core.StageRcAnswer(sessionId, "ab");
                (int Symbols, int Words, int Sentences) before = core.UntrustedCountsForTest();

                try
                {
                    foreach (string failAt in new[] { "symbol", "word", "sentence" })
                    {
                        string target = failAt;
                        ConversationCodec.StageStepHook = step =>
                        {
                            if (step == target) throw new InvalidOperationException("injected staging failure at " + step);
                        };
                        Program.AssertThrows<InvalidOperationException>(() => core.StageRcAnswer(sessionId, "cd"),
                            $"A failure at the {failAt} step should propagate.");
                        ConversationCodec.StageStepHook = null;
                        (int Symbols, int Words, int Sentences) after = core.UntrustedCountsForTest();
                        Program.Assert(after == before,
                            $"A failure at the {failAt} step should remove every entry added by that call.");
                    }
                }
                finally
                {
                    ConversationCodec.StageStepHook = null;
                }

                // With the hook cleared, the same answer stages normally and the session is unchanged.
                core.StageRcAnswer(sessionId, "cd");
                (int Symbols, int Words, int Sentences) recovered = core.UntrustedCountsForTest();
                Program.Assert(recovered.Symbols > before.Symbols && recovered.Sentences > before.Sentences,
                    "Staging should succeed once the injected failure is removed.");
                Program.Assert(core.GetRcSession(sessionId)!.Turns.Count == 1,
                    "Staging must not change the Reasoning Cache session.");
            };
        }

        private static Action FeedbackPenaltyCapPositiveRateAndSelfPath()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                Guid source = fixture.WordNodeId;
                Guid middle = AddWordNode(core, fixture, 'm');
                Guid target = AddWordNode(core, fixture, 'q');
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.AddReasoningLink(source, middle, NodeRelationType.Custom, 0.9, "cap-1", "cap");
                    batch.AddReasoningLink(middle, target, NodeRelationType.Custom, 0.9, "cap-2", "cap");
                    batch.Commit();
                }

                // MaxCost 0.3 caps penalties. Step 0.2 gives 0.2, then 0.3 (capped, not 0.4).
                LinkLearningOptions options = new LinkLearningOptions(1.0, 0.3, 0.5, 0.2, 0.5, 4, 1000);
                LinkFeedbackResult first = core.ApplyOutcomeFeedback(source, target, 0.0, 0.5, options);
                List<Guid> path = first.Search.Best!.AssertionIds.ToList();
                Program.Assert(path.All(id => Math.Abs(core.GetLinkCost(id)!.Value.Penalty - 0.2) < 1e-12),
                    "The first penalty step should add PenaltyStep.");
                core.ApplyOutcomeFeedback(source, target, 0.0, 0.5, options);
                Program.Assert(path.All(id => Math.Abs(core.GetLinkCost(id)!.Value.Penalty - 0.3) < 1e-12),
                    "A penalty step should saturate at MaxCost.");
                core.ApplyOutcomeFeedback(source, target, 1.0, 0.5, options);
                Program.Assert(path.All(id => Math.Abs(core.GetLinkCost(id)!.Value.Penalty - 0.15) < 1e-12),
                    "Decay should still apply from a capped penalty.");

                Program.AssertThrows<ArgumentOutOfRangeException>(
                    () => core.ApplyOutcomeFeedback(source, target, 0.0, 0.0, options),
                    "A zero learning rate must be rejected.");
                Program.AssertThrows<ArgumentOutOfRangeException>(
                    () => core.ApplyOutcomeFeedback(source, target, 0.0, -0.1, options),
                    "A negative learning rate must be rejected.");

                // source == target: nothing is searched or applied.
                LinkFeedbackResult selfPath = core.ApplyOutcomeFeedback(source, source, 0.0, 0.5, options);
                Program.Assert(!selfPath.Applied && selfPath.Search.Best == null,
                    "source == target should apply nothing and return an empty result.");
            };
        }

        private static Action FeedbackResultReportsPostUpdateState()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                Guid source = fixture.WordNodeId;
                Guid target = AddWordNode(core, fixture, 'q');
                Program.Assert(core.AddTrustedLink(source, target, NodeRelationType.Custom, 0.4, "post-update"),
                    "The test assertion should be added.");
                Guid assertionId = core.GetOutgoingLinks(source, NodeRelationType.Custom).Single(link =>
                    link.TargetNodeId == target && link.Label == "post-update").Provenance.AssertionId;

                LinkLearningOptions options = new LinkLearningOptions(1.0, 10.0, 0.5, 0.2, 0.5, 4, 1000);
                LinkFeedbackResult result = core.ApplyOutcomeFeedback(source, target, 1.0, 0.5, options);
                double actualWeight = core.GetOutgoingLinks(source, NodeRelationType.Custom).Single(link =>
                    link.Provenance.AssertionId == assertionId).Weight;

                Program.Assert(result.Applied && result.NewWeights.Count == 1 && result.NewWeights.ContainsKey(assertionId),
                    "The result should contain the changed weight keyed by assertion ID.");
                Program.AssertEqual(result.NewWeights[assertionId], actualWeight,
                    "Reported new weight should match the committed graph weight.");
                Program.Assert(result.PredictedLossAfter < result.Loss,
                    "Positive feedback toward outcome 1 should lower the predicted loss.");
            };
        }

        private static Action LinkRemovalClearsFeedbackState()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                Guid source = fixture.WordNodeId;
                Guid target = AddWordNode(core, fixture, 'q');
                Program.Assert(core.AddTrustedLink(source, target, NodeRelationType.Synonym, 0.8, "cleanup"),
                    "The symmetric assertion should be added.");
                Guid assertionId = core.GetOutgoingLinks(source, NodeRelationType.Synonym).Single(link =>
                    link.TargetNodeId == target && link.Label == "cleanup").Provenance.AssertionId;

                LinkLearningOptions options = new LinkLearningOptions(1.0, 10.0, 0.5, 0.2, 0.5, 4, 1000);
                LinkFeedbackResult feedback = core.ApplyOutcomeFeedback(source, target, 0.0, 0.5, options);
                Program.Assert(feedback.Applied && core.GetLinkCost(assertionId) != null &&
                    core.LinkLogitSnapshot().ContainsKey(assertionId),
                    "Feedback should create both cost and cached logit state.");

                LinkCost previousCost = core.GetLinkCost(assertionId)!.Value;
                Dictionary<Guid, double> previousLogits = core.LinkLogitSnapshot();
                int removalAttempts = 0;
                core.RemoveTrustedLinkInternalFailureHook = _ => ++removalAttempts == 2;
                bool removed;
                try
                {
                    removed = core.RemoveTrustedLink(assertionId);
                }
                finally
                {
                    core.RemoveTrustedLinkInternalFailureHook = null;
                }
                Program.Assert(!removed && removalAttempts == 2,
                    "An injected second-direction failure should trigger rollback after a partial removal.");
                Program.Assert(core.GetOutgoingLinks(source, NodeRelationType.Synonym).Any(link =>
                        link.TargetNodeId == target && link.Label == "cleanup") &&
                    core.GetOutgoingLinks(target, NodeRelationType.Synonym).Any(link =>
                        link.TargetNodeId == source && link.Label == "cleanup"),
                    "The failed removal should restore both directions.");
                Program.Assert(core.GetLinkCost(assertionId) is LinkCost restoredCost && restoredCost.Equals(previousCost),
                    "A failed partial removal should preserve its cost and penalty.");
                Dictionary<Guid, double> restoredLogits = core.LinkLogitSnapshot();
                Program.Assert(restoredLogits.Count == previousLogits.Count && previousLogits.All(entry =>
                    restoredLogits.TryGetValue(entry.Key, out double value) && value == entry.Value),
                    "A failed partial removal should preserve cached logits.");

                Program.Assert(core.RemoveTrustedLink(assertionId), "The complete symmetric assertion should be removed.");
                Program.Assert(core.GetLinkCost(assertionId) == null && !core.LinkLogitSnapshot().ContainsKey(assertionId),
                    "Removing the last directed link should clear orphaned cost and logit state.");
            };
        }

        private static Action FeedbackUpdatesTiedPathsOnce()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                Guid source = fixture.WordNodeId;
                Guid first = AddWordNode(core, fixture, 'm');
                Guid viaX = AddWordNode(core, fixture, 'x');
                Guid viaY = AddWordNode(core, fixture, 'y');
                Guid target = AddWordNode(core, fixture, 'q');
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    // Two equal three-hop routes share the first assertion source -> first.
                    batch.AddReasoningLink(source, first, NodeRelationType.Custom, 0.9, "tie-shared", "tie");
                    batch.AddReasoningLink(first, viaX, NodeRelationType.Custom, 0.9, "tie-x1", "tie");
                    batch.AddReasoningLink(viaX, target, NodeRelationType.Custom, 0.9, "tie-x2", "tie");
                    batch.AddReasoningLink(first, viaY, NodeRelationType.Custom, 0.9, "tie-y1", "tie");
                    batch.AddReasoningLink(viaY, target, NodeRelationType.Custom, 0.9, "tie-y2", "tie");
                    batch.Commit();
                }

                LinkLearningOptions options = new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 4, 1000);
                LinkPathSearchResult search = core.FindBestLinkPath(source, target, options);
                Program.Assert(search.Ties.Count == 2, "Both routes should tie before feedback.");
                Guid shared = search.Ties[0].AssertionIds[0];
                Program.Assert(search.Ties.All(path => path.AssertionIds[0] == shared),
                    "Both tied routes should share the first assertion.");

                LinkFeedbackResult feedback = core.ApplyOutcomeFeedback(source, target, 0.0, 1.0, options);
                Program.Assert(feedback.Applied, "Feedback on tied routes should apply.");

                // Every hop has the same gradient g = c * P_-i * w(1 - w), with c = 0.9^3 and P_-i = 0.9^2.
                double gradient = Math.Pow(0.9, 3) * Math.Pow(0.9, 2) * 0.9 * 0.1;
                double expected = LinkLearningMath.Sigmoid(LinkLearningMath.LogitFromWeight(0.9) - gradient);
                Dictionary<Guid, double> weights = WeightsByAssertion(core, NodeRelationType.Custom, "tie");
                Program.Assert(weights.Count == 5, "Five distinct assertions should exist.");
                foreach (KeyValuePair<Guid, double> entry in weights)
                {
                    Program.Assert(Math.Abs(entry.Value - expected) < 1e-9,
                        "Every assertion on every tied route should move once by the same gradient step.");
                    Program.Assert(Math.Abs(core.GetLinkCost(entry.Key)!.Value.Penalty - 0.2) < 1e-12,
                        "A shared assertion should receive one penalty step, not one per route.");
                }
            };
        }

        private static Action FeedbackCommitFailureLeavesState()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                Guid source = fixture.WordNodeId;
                Guid middle = AddWordNode(core, fixture, 'm');
                Guid target = AddWordNode(core, fixture, 'q');
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.AddReasoningLink(source, middle, NodeRelationType.Custom, 0.9, "cf-1", "cf");
                    batch.AddReasoningLink(middle, target, NodeRelationType.Custom, 0.9, "cf-2", "cf");
                    batch.Commit();
                }
                LinkLearningOptions options = new LinkLearningOptions(1.0, 10.0, 0.5, 0.2, 0.5, 4, 1000);
                Dictionary<Guid, double> weightsBefore = WeightsByAssertion(core, NodeRelationType.Custom, "cf");
                Dictionary<Guid, double> logitsBefore = core.LinkLogitSnapshot();

                core.FeedbackBeforeCommitHook = () => throw new InvalidOperationException("injected commit failure");
                try
                {
                    Program.AssertThrows<InvalidOperationException>(() => core.ApplyOutcomeFeedback(source, target, 0.0, 0.5, options),
                        "The injected commit failure should propagate.");
                }
                finally
                {
                    core.FeedbackBeforeCommitHook = null;
                }

                Dictionary<Guid, double> weightsAfter = WeightsByAssertion(core, NodeRelationType.Custom, "cf");
                Program.Assert(weightsBefore.All(entry => Math.Abs(weightsAfter[entry.Key] - entry.Value) < 1e-12),
                    "A failed feedback commit should leave weights unchanged.");
                Dictionary<Guid, double> logitsAfter = core.LinkLogitSnapshot();
                Program.Assert(logitsAfter.Count == logitsBefore.Count &&
                    logitsBefore.All(entry => logitsAfter.TryGetValue(entry.Key, out double value) && value == entry.Value),
                    "A failed feedback commit should leave logits unchanged.");
                Program.Assert(weightsBefore.Keys.All(id => core.GetLinkCost(id) == null),
                    "A failed feedback commit should leave link costs unchanged.");

                LinkFeedbackResult retry = core.ApplyOutcomeFeedback(source, target, 0.0, 0.5, options);
                Program.Assert(retry.Applied, "Feedback should succeed once the failure is removed.");
            };
        }

        private static Action RepeatedFeedbackReducesLoss()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                Guid source = fixture.WordNodeId;
                Guid middle = AddWordNode(core, fixture, 'm');
                Guid target = AddWordNode(core, fixture, 'q');
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.AddReasoningLink(source, middle, NodeRelationType.Custom, 0.5, "loss-1", "loss");
                    batch.AddReasoningLink(middle, target, NodeRelationType.Custom, 0.5, "loss-2", "loss");
                    batch.Commit();
                }
                LinkLearningOptions options = new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 4, 1000);
                double previous = double.PositiveInfinity;
                for (int step = 0; step < 5; step++)
                {
                    LinkFeedbackResult result = core.ApplyOutcomeFeedback(source, target, 1.0, 1.0, options);
                    Program.Assert(result.Applied && result.Loss < previous,
                        "Repeated feedback toward outcome 1 should strictly reduce loss.");
                    previous = result.Loss;
                }
            };
        }

        private static Action SynonymLinkUpdatedOnce()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                Guid source = fixture.WordNodeId;
                Guid target = AddWordNode(core, fixture, 'q');
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    // Synonym links are symmetric; one assertion yields two directed edges. Feedback on the
                    // single-hop route must move the assertion's weight exactly once.
                    batch.AddReasoningLink(source, target, NodeRelationType.Synonym, 0.8, "syn", "syn");
                    batch.Commit();
                }
                LinkLearningOptions options = new LinkLearningOptions(0.0, 10.0, 0.5, 0.2, 0.5, 4, 1000);
                LinkFeedbackResult result = core.ApplyOutcomeFeedback(source, target, 0.0, 1.0, options);
                Program.Assert(result.Applied && result.Search.Best!.Hops == 1, "Feedback should use the single synonym link.");

                double gradient = 0.8 * 0.8 * 0.2;
                double expected = LinkLearningMath.Sigmoid(LinkLearningMath.LogitFromWeight(0.8) - gradient);
                Dictionary<Guid, double> weights = WeightsByAssertion(core, NodeRelationType.Synonym, "syn");
                Program.Assert(weights.Count == 1 && Math.Abs(weights.Values.Single() - expected) < 1e-9,
                    "A symmetric assertion should be updated exactly once.");
            };
        }

        private static Action ResetCoreClearsFeedbackState()
        {
            return () =>
            {
                LexicalFixture fixture = BuildLexicalChain();
                LRD_Core core = LRD_Core.Instance;
                Guid source = fixture.WordNodeId;
                Guid middle = AddWordNode(core, fixture, 'm');
                Guid target = AddWordNode(core, fixture, 'q');
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.AddReasoningLink(source, middle, NodeRelationType.Custom, 0.9, "rs-1", "rs");
                    batch.AddReasoningLink(middle, target, NodeRelationType.Custom, 0.9, "rs-2", "rs");
                    batch.Commit();
                }
                LinkLearningOptions options = new LinkLearningOptions(1.0, 10.0, 0.5, 0.2, 0.5, 4, 1000);
                List<Guid> path = core.ApplyOutcomeFeedback(source, target, 0.0, 0.5, options).Search.Best!.AssertionIds.ToList();
                Program.Assert(core.LinkLogitSnapshot().Count > 0 && path.All(id => core.GetLinkCost(id) != null),
                    "Feedback should populate logits and costs before reset.");

                core.ResetCore();
                Program.Assert(core.LinkLogitSnapshot().Count == 0, "ResetCore should clear LinkLogits.");
                Program.Assert(path.All(id => core.GetLinkCost(id) == null), "ResetCore should clear LinkCosts.");
            };
        }

        private static LexicalFixture BuildLexicalChain()
        {
            ResetCore();
            LRD_Core core = LRD_Core.Instance;
            Guid senseId = AddSense(core);
            Guid usageId = AddUsage(core);
            Guid symbolId = AddTrustedSymbol(core, senseId, 'n');
            Guid wordId = AddTrustedWord(core, senseId, usageId, symbolId);
            Guid sentenceId = AddTrustedSentence(core, senseId, wordId);

            return new LexicalFixture(
                senseId,
                usageId,
                symbolId,
                wordId,
                sentenceId,
                NodeIdFor(core, NodeTargetKind.Sense, senseId),
                NodeIdFor(core, NodeTargetKind.Usage, usageId),
                NodeIdFor(core, NodeTargetKind.Symbol, symbolId),
                NodeIdFor(core, NodeTargetKind.Word, wordId),
                NodeIdFor(core, NodeTargetKind.Sentence, sentenceId));
        }

        private static Guid AddSense(LRD_Core core)
        {
            Guid senseId = Guid.NewGuid();
            Program.Assert(core.AddTrustedSense(new SenseBox(senseId)), "Test sense should be registered.");
            return senseId;
        }

        private static Guid AddUsage(LRD_Core core)
        {
            Guid usageId = Guid.NewGuid();
            Program.Assert(core.AddTrustedUsage(new UsageBox(usageId)), "Test usage should be registered.");
            return usageId;
        }

        private static Guid AddTrustedSymbol(LRD_Core core, Guid senseId, char value)
        {
            Guid symbolId = Guid.NewGuid();
            SymbolBox symbol = new SymbolBox(symbolId, value);
            symbol.SetSenseID(senseId);
            Program.Assert(core.AddTrustedSymbol(symbol), "Test symbol should be registered.");
            return symbolId;
        }

        private static Guid AddTrustedWord(LRD_Core core, Guid senseId, Guid usageId, Guid symbolId)
        {
            Guid wordId = Guid.NewGuid();
            WordBox word = new WordBox(wordId, senseId, usageId, new List<Guid> { symbolId }, PartOfSpeech.Noun);
            Program.Assert(core.AddTrustedWord(word), "Test word should be registered.");
            return wordId;
        }

        private static Guid AddTrustedSentence(LRD_Core core, Guid senseId, Guid wordId)
        {
            Guid sentenceId = Guid.NewGuid();
            SentenceBox sentence = new SentenceBox(sentenceId, senseId, new List<Guid> { wordId });
            Program.Assert(core.AddTrustedSentence(sentence), "Test sentence should be registered.");
            return sentenceId;
        }

        private static Guid NodeIdFor(LRD_Core core, NodeTargetKind kind, Guid targetId)
        {
            Node? node = core.GetTrustedNodeByTarget(kind, targetId);
            Program.Assert(node != null, "Expected trusted node was not created.");
            return node!.GetNodeID();
        }

        private static void AssertContains(List<Guid> values, Guid expected, string message)
        {
            Program.Assert(values.Contains(expected), message);
        }

        private static void AssertContainsLink(List<NodeLink> links, Guid expectedTargetNodeId, string message)
        {
            Program.Assert(links.Any(link => link.TargetNodeId == expectedTargetNodeId), message);
        }

        private static void ResetCore()
        {
            LRD_Core.Instance.ResetCore();
            LRD_Core.Instance.InitializeCore();
        }
    }
}
