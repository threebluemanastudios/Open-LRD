using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Tests.Mocks;
using OPEN_LRD.Desktop.ViewModels.Visualizer;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Desktop.Tests
{
    public static class VisualizerViewModelTests
    {
        public static void RunAll()
        {
            TestHarness.Run("VisualizerViewModel loads snapshot and populates collections", LoadSnapshotTest);
            TestHarness.Run("VisualizerViewModel token mode filters to Model words and BPE merge links", TokenViewModeTest);
            TestHarness.Run("VisualizerViewModel tensor mode projects virtual layers and tensor statistics", TensorViewModeTest);
            TestHarness.Run("VisualizerViewModel projects loaded-model layer hubs in semantic mode", SemanticLayerHubProjectionTest);
            TestHarness.Run("VisualizerViewModel projects selected-token layer attribution from measured projection norms", TokenLayerAttributionProjectionTest);
            TestHarness.Run("VisualizerViewModel projects bounded 64-token cluster-to-layer attribution", ClusterLayerAttributionProjectionTest);
            TestHarness.Run("VisualizerViewModel focuses layout buckets with a bounded reveal and overview return", ClusterFocusNavigationTest);
            TestHarness.Run("VisualizerViewModel reveals bounded cross-cluster neighbors for an inspected focused node", FocusedCrossClusterNeighborRevealTest);
            TestHarness.Run("VisualizerViewModel expands focused cross-cluster neighbors one hop at a time", TransitiveCrossClusterNeighborRevealTest);
            TestHarness.Run("VisualizerViewModel enforces the shared cap across transitive neighbor hops", TransitiveCrossClusterNeighborCapTest);
            TestHarness.Run("VisualizerViewModel expands focused Mode 3 BPE chains without lexical or semantic leakage", TokenModeTransitiveBpeRevealTest);
            TestHarness.Run("VisualizerViewModel reveals persisted sub-clusters with the configured node budget", PersistedSubClusterRevealTest);
            TestHarness.Run("VisualizerViewModel builds bounded macro hub badges and aggregates inter-cluster links", MacroOverviewAggregatesBucketsTest);
            TestHarness.Run("VisualizerViewModel filters nodes by search text, kind, and trust", VisibilityFilterTest);
            TestHarness.Run("VisualizerViewModel parameter search finds Nodes by ID, TargetID, Label, Kind, and TrustState", NodeParameterSearchTest);
            TestHarness.Run("VisualizerViewModel parameter search finds Links by AssertionID, Relation, Label, Origin, and Author", LinkParameterSearchTest);
            TestHarness.Run("VisualizerViewModel parameter search provides explicit feedback when Node or Link is not found", ParameterSearchNotFoundFeedbackTest);
            TestHarness.Run("VisualizerViewModel View Settings manages MovementSpeed, RotationSpeed, and MeshScale sliders", ViewSettingsSlidersTest);
            TestHarness.Run("VisualizerViewModel minimum-weight threshold filters weak links without changing graph totals", MinWeightThresholdTest);
            TestHarness.Run("VisualizerViewModel projects loaded-model Top-K neighbors without graph mutation", TopKSimilarityProjectionTest);
            TestHarness.Run("VisualizerViewModel projects bounded cluster-wide Top-K neighbors", ClusterTopKSimilarityProjectionTest);
            TestHarness.Run("VisualizerViewModel searches by Class and resets the opt-in layout overlay", ClassSearchAndLayoutOverlayTest);
            TestHarness.Run("VisualizerViewModel gates visual-only staged containment links", StagedContainmentLinksTest);
            TestHarness.Run("VisualizerViewModel reports full-store cluster counts for truncated snapshots", FullStoreClusterCountSummaryTest);
            TestHarness.Run("Visualizer sphere-first overview hides nodes and leaf focus reveals scoped nodes", SphereFirstOverviewAndLeafRevealTest);
            TestHarness.Run("Visualizer sphere-first leaf ceiling reports Showing N of M and loads more pages", SphereFirstLeafCeilingLoadMoreTest);
            TestHarness.Run("Visualizer sphere-first 64-sphere cap renders top sub-clusters by count then key", SphereFirstSubClusterSphereCapTest);
            TestHarness.Run("Visualizer sphere-first scoped neighbor reveal fetches on demand bounded at 32", SphereFirstScopedNeighborRevealTest);
            TestHarness.Run("Visualizer sphere-first focus change cancels stale scope loads", SphereFirstStaleScopeCancellationTest);
            TestHarness.Run("Visualizer sphere-first drill-down shows one hierarchy level at a time with Back and stable leaf layout", SphereFirstHierarchyDrillDownTest);
        }

        /// <summary>Creates a VM in legacy snapshot mode (sphere-first off) for pre-S1 behavior tests.</summary>
        private static VisualizerViewModel CreateLegacyVisualizerViewModel(
            MockCoreEngineService engine, MockDialogService dialog, ImmediateDispatcherService dispatcher)
        {
            var vm = new VisualizerViewModel(engine, dialog, dispatcher);
            vm.ShowClusterSpheres = false;
            return vm;
        }

        private static void FullStoreClusterCountSummaryTest()
        {
            var engine = new MockCoreEngineService();
            engine.MockPersistedClusterCounts["gcide:pos:noun"] = 900;
            engine.MockPersistedClusterCounts["gcide:pos:adjective"] = 100;
            engine.MockPersistedClusterCounts["gcide:initial:c"] = 3;
            engine.OnBuildGraphSnapshot = (_, _, _) => Task.FromResult(new VisualizerSnapshotDto(
                engine.MockSnapshotNodes.ToArray(),
                engine.MockSnapshotLinks.ToArray(),
                TotalGraphNodes: 1_000,
                TotalGraphLinks: 2_000,
                UntrustedGraphNodes: 1,
                Layout: engine.MockSnapshotLayout));

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();

            TestHarness.Assert(vm.StatusMessage.Contains("Full store: 1,000 node(s), 2,000 link(s), 1,003 in 3 cluster key(s)", StringComparison.Ordinal),
                "A truncated full-store snapshot should report persisted cluster counts without loading every node.");
            TestHarness.Assert(vm.StatusMessage.Contains("gcide:pos:noun (900)", StringComparison.Ordinal),
                "Full-store cluster counts should surface the largest cluster keys.");
            TestHarness.AssertEqual(1_000, vm.TotalGraphNodes,
                "Full-store node totals should remain distinct from the loaded snapshot size.");
        }

        private static void LoadSnapshotTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = CreateLegacyVisualizerViewModel(engine, dialog, dispatcher);

            TestHarness.AssertEqual(0, vm.VisibleNodes.Count, "Initially 0 visible nodes.");

            vm.RefreshSnapshotCommand.ExecuteOrThrow();

            TestHarness.AssertEqual(2, vm.VisibleNodes.Count, "Snapshot should populate 2 nodes.");
            TestHarness.AssertEqual(1, vm.VisibleLinks.Count, "Snapshot should populate 1 link.");
            TestHarness.AssertEqual(2, vm.TotalGraphNodes, "TotalGraphNodes should be 2.");
            TestHarness.AssertNotNull(vm.Layout, "Snapshot should expose virtual layout geometry.");
            TestHarness.AssertEqual("Word:trusted", vm.VisibleNodes[0].LayoutBucketKey, "Nodes should retain their layout bucket assignment.");
            TestHarness.AssertEqual(100.0, vm.SnapshotProgressPercent, "Snapshot progress should reach 100%.");
            TestHarness.Assert(vm.SnapshotProgressStatus.Contains("complete", StringComparison.OrdinalIgnoreCase),
                "Snapshot progress status should report completion.");
        }

        private static void VisibilityFilterTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = CreateLegacyVisualizerViewModel(engine, dialog, dispatcher);
            vm.RefreshSnapshotCommand.ExecuteOrThrow();

            vm.SearchText = "Node1";
            TestHarness.AssertEqual(1, vm.VisibleNodes.Count, "Only Node1 should match search.");
            TestHarness.AssertEqual(0, vm.VisibleLinks.Count, "Link excluded when only one endpoint visible.");

            vm.ResetFiltersCommand.Execute(null);
            TestHarness.AssertEqual(2, vm.VisibleNodes.Count, "All 2 nodes restored.");

            vm.TargetKindFilter = "Sentence";
            TestHarness.AssertEqual(1, vm.VisibleNodes.Count, "Only Sentence kind should match.");
            TestHarness.AssertEqual("Node2", vm.VisibleNodes[0].Label, "Node2 is Sentence.");

            vm.ResetFiltersCommand.Execute(null);
            vm.MinTrustFilter = 0.85;
            TestHarness.AssertEqual(1, vm.VisibleNodes.Count, "Only Node1 (0.9) meets 0.85 trust filter.");
        }

        private static void TokenViewModeTest()
        {
            var engine = new MockCoreEngineService();
            Guid firstModelNodeId = Guid.Parse("33333333-3333-3333-3333-333333333333");
            Guid secondModelNodeId = Guid.Parse("44444444-4444-4444-4444-444444444444");
            Guid lexicalNodeId = Guid.Parse("55555555-5555-5555-5555-555555555555");
            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                firstModelNodeId, "token 256: c", "Word", 1, 0, 0, 1, 1, 100, 180, 240,
                Guid.NewGuid(), true, "None", 0, "Model token", PartOfSpeech: "Model"));
            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                secondModelNodeId, "token 257: ca", "Word", 2, 0, 0, 1, 1, 100, 180, 240,
                Guid.NewGuid(), true, "None", 0, "Model token", PartOfSpeech: "Model"));
            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                lexicalNodeId, "cat", "Word", 3, 0, 0, 1, 1, 120, 180, 120,
                Guid.NewGuid(), true, "Noun", 0, "Lexical word", PartOfSpeech: "Noun"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                firstModelNodeId, secondModelNodeId, "PartOf", 0.8, Guid.NewGuid(), "token 256", "token 257",
                "bpe_merge:1", "Import", "A12"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                firstModelNodeId, secondModelNodeId, "Synonym", 1.0, Guid.NewGuid(), "token 256", "token 257",
                "lexicon_match:exact", "Import", "GcideA12CrossLinker"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                firstModelNodeId, lexicalNodeId, "Synonym", 0.95, Guid.NewGuid(), "token 256", "cat",
                "lexicon_match:variant", "Import", "GcideA12CrossLinker"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                firstModelNodeId, lexicalNodeId, "HasSense", 1.0, Guid.NewGuid(), "token 256", "cat",
                null, "Structural", "Core"));

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            TestHarness.AssertEqual(5, vm.AvailableViewModes.Count, "Standard, semantic, tensor, token-focused, and live reasoning views should be selectable.");
            TestHarness.Assert(vm.AvailableViewModes[4].StartsWith("Mode 4", StringComparison.Ordinal),
                "Mode 4 — Live Reasoning should be appended as the fifth view mode.");
            TestHarness.AssertEqual(vm.AvailableViewModes[0], vm.ViewMode, "Standard graph view should remain the default.");
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(5, vm.VisibleNodes.Count, "Standard view should preserve existing visibility behavior.");

            vm.ViewMode = vm.AvailableViewModes[1];
            TestHarness.AssertEqual(5, vm.VisibleNodes.Count, "Semantic mode should preserve knowledge and Model nodes.");
            TestHarness.AssertEqual(3, vm.VisibleLinks.Count,
                "Semantic mode should hide structural and BPE edges while retaining ordinary and lexical links.");
            TestHarness.Assert(vm.VisibleLinks.All(link => link.Origin != "Structural" &&
                !(link.Label?.StartsWith("bpe_merge:", StringComparison.Ordinal) ?? false)),
                "Semantic mode should not display structural or BPE merge edges.");
            TestHarness.Assert(vm.StatusMessage.Contains("load virtual layer hubs", StringComparison.Ordinal),
                "The semantic mode should disclose that loaded-model layer hubs can be projected on demand.");

            vm.ViewMode = vm.AvailableViewModes.Single(mode => mode.StartsWith("Mode 3", StringComparison.Ordinal));
            TestHarness.AssertEqual(2, vm.VisibleNodes.Count, "Token mode should show only Model part-of-speech words.");
            TestHarness.Assert(vm.VisibleNodes.All(node => node.PartOfSpeech == "Model"),
                "Every visible token-mode node should have Model POS metadata.");
            TestHarness.AssertEqual(1, vm.VisibleLinks.Count, "Token mode should show only BPE merge links between visible tokens.");
            TestHarness.Assert(vm.VisibleLinks[0].Label == "bpe_merge:1",
                "Lexical cross-links and ordinary graph links should not appear in token-only mode.");
            TestHarness.Assert(vm.StatusMessage.Contains("select a Model token to project top-K cosine neighbors", StringComparison.Ordinal),
                "The token mode should direct users to its on-demand token-neighbor projection.");

            vm.ViewMode = vm.AvailableViewModes[0];
            vm.TargetKindFilter = "Model";
            TestHarness.AssertEqual(2, vm.VisibleNodes.Count,
                "The target-kind filter should expose Model tokens without switching view modes.");
        }

        private static void TensorViewModeTest()
        {
            var engine = new MockCoreEngineService { IsModelLoaded = true };
            for (int clusterIndex = 0; clusterIndex < 65; clusterIndex++)
            {
                string clusterKey = clusterIndex == 0
                    ? "a12:subword:c"
                    : $"a12:test:{clusterIndex:D2}";
                int memberCount = clusterIndex == 0 ? 6 : 1;
                for (int memberIndex = 0; memberIndex < memberCount; memberIndex++)
                {
                    engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                        Guid.NewGuid(), $"vocab-{clusterIndex}-{memberIndex}", "Word", clusterIndex, memberIndex, 0,
                        1, 0.8, 120, 160, 220, Guid.NewGuid(), true, "Model", 0.8,
                        "Synthetic persisted A12 cluster member",
                        LayoutBucketKey: "Word:trusted",
                        PartOfSpeech: "Model",
                        ClusterKey: clusterKey));
                }
            }
            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                Guid.NewGuid(), "lexical noun", "Word", 1, 1, 1, 1, 0.8,
                180, 160, 120, Guid.NewGuid(), true, "Noun", 0.7,
                "GCIDE-like record should not be treated as A12 vocabulary",
                LayoutBucketKey: "Word:trusted",
                PartOfSpeech: "Noun",
                ClusterKey: "gcide:pos:noun"));
            engine.OnGetLoadedModelTensorStatistics = _ => Task.FromResult<IReadOnlyList<TensorStatistics>>(new[]
            {
                new TensorStatistics("blk.0.attn_q", "int8", 128, 128, 16_384, 20_000, 0.4, 0.01f, 0.03f, 0.02f, true, 0.2, 0.3),
                new TensorStatistics("blk.0.ffn_up", "int8", 256, 128, 32_768, 40_000, 0.6, 0.02f, 0.04f, 0.03f, false, 0, 0),
                new TensorStatistics("blk.1.attn_q", "int8", 128, 128, 16_384, 20_000, 0.5, 0.01f, 0.03f, 0.02f, false, 0, 0),
                new TensorStatistics("token_embd", "int8", 64, 128, 8_192, 10_000, 0.3, 0.01f, 0.02f, 0.015f, false, 0, 0),
                new TensorStatistics("output_norm", "f32", 1, 128, 128, 512, 0.2, 0, 0, 0, false, 0, 0)
            });
            var vm = CreateLegacyVisualizerViewModel(
                engine,
                new MockDialogService(),
                new ImmediateDispatcherService());

            vm.ViewMode = vm.AvailableViewModes.Single(mode => mode.StartsWith("Mode 2", StringComparison.Ordinal));
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            int trustedNodeCount = vm.TotalGraphNodes;
            int trustedLinkCount = vm.TotalGraphLinks;
            TestHarness.Assert(vm.IsTensorViewMode, "Mode 2 should reveal its tensor-summary controls.");
            TestHarness.Assert(vm.LoadTensorProjectionCommand.CanExecute(null),
                "A loaded model should enable tensor projection.");
            vm.LoadTensorProjectionCommand.ExecuteOrThrow();

            TestHarness.AssertEqual(72, vm.VisibleNodes.Count,
                "Projection should include the architecture hub, layer hubs, tensors, and at most 64 persisted vocabulary hubs.");
            TestHarness.AssertEqual(71, vm.VisibleLinks.Count,
                "Projection should link architecture tensors and each vocabulary hub to token_embd.");
            TestHarness.Assert(vm.VisibleNodes.All(node => node.IsVirtual),
                "Tensor-mode nodes should be marked as virtual model metadata, not trusted graph nodes.");
            VisualizerNodeDto tokenEmbedding = vm.VisibleNodes.Single(node => node.Label == "token_embd");
            VisualizerNodeDto subwordHub = vm.VisibleNodes.Single(node => node.ClusterKey == "a12:subword:c");
            TestHarness.AssertEqual("VocabularyCluster", subwordHub.TargetKind,
                "Mode 2 vocabulary hubs should be typed as dedicated virtual cluster nodes.");
            TestHarness.Assert(subwordHub.Label.Contains("Subwords · c", StringComparison.Ordinal) &&
                               subwordHub.Summary.Contains("6 Model token(s)", StringComparison.Ordinal),
                "Vocabulary hub labels and summaries should expose the persisted key and loaded member count.");
            VisualizerLinkDto tokenEmbeddingLink = vm.VisibleLinks.Single(link => link.Label == "tensor_vocab_cluster:a12:subword:c");
            TestHarness.Assert(tokenEmbeddingLink.SourceId == tokenEmbedding.Id && tokenEmbeddingLink.TargetId == subwordHub.Id,
                "The vocabulary-facing token_embd tensor should link to its persisted sub-cluster hub.");
            TestHarness.Assert(!vm.VisibleNodes.Any(node => node.ClusterKey == "a12:test:64"),
                "Mode 2 vocabulary hubs should be deterministically capped at the first 64 cluster keys.");
            TestHarness.Assert(!vm.VisibleNodes.Any(node => node.ClusterKey == "gcide:pos:noun"),
                "Non-Model lexical cluster keys must not be mixed into A12 vocabulary hubs.");
            Guid[] initialVocabularyHubIds = vm.VisibleNodes
                .Where(node => node.TargetKind == "VocabularyCluster")
                .OrderBy(node => node.ClusterKey, StringComparer.Ordinal)
                .Select(node => node.Id)
                .ToArray();
            Guid[] initialVocabularyLinkIds = vm.VisibleLinks
                .Where(link => link.Label?.StartsWith("tensor_vocab_cluster:", StringComparison.Ordinal) == true)
                .OrderBy(link => link.Label, StringComparer.Ordinal)
                .Select(link => link.AssertionId)
                .ToArray();
            vm.LoadTensorProjectionCommand.ExecuteOrThrow();
            Guid[] repeatedVocabularyHubIds = vm.VisibleNodes
                .Where(node => node.TargetKind == "VocabularyCluster")
                .OrderBy(node => node.ClusterKey, StringComparer.Ordinal)
                .Select(node => node.Id)
                .ToArray();
            Guid[] repeatedVocabularyLinkIds = vm.VisibleLinks
                .Where(link => link.Label?.StartsWith("tensor_vocab_cluster:", StringComparison.Ordinal) == true)
                .OrderBy(link => link.Label, StringComparer.Ordinal)
                .Select(link => link.AssertionId)
                .ToArray();
            TestHarness.Assert(initialVocabularyHubIds.SequenceEqual(repeatedVocabularyHubIds) &&
                               initialVocabularyLinkIds.SequenceEqual(repeatedVocabularyLinkIds),
                "Repeated Mode 2 vocabulary projections should preserve deterministic hub and link IDs.");
            TestHarness.Assert(vm.TensorProjectionStatus.Contains("72 virtual node(s), 71 link(s)", StringComparison.Ordinal),
                "The tensor projection status should report the generated scene size.");
            TestHarness.AssertEqual(trustedNodeCount, vm.TotalGraphNodes,
                "Virtual vocabulary hubs and tensor nodes must not alter trusted graph node totals.");
            TestHarness.AssertEqual(trustedLinkCount, vm.TotalGraphLinks,
                "Virtual tensor-to-cluster links must not alter trusted graph link totals.");

            vm.TargetKindFilter = "Tensor";
            TestHarness.AssertEqual(5, vm.VisibleNodes.Count, "Tensor kind filter should select only the tensor component nodes.");
            vm.TargetKindFilter = "VocabularyCluster";
            TestHarness.AssertEqual(64, vm.VisibleNodes.Count,
                "VocabularyCluster filtering should isolate the bounded persisted A12 hubs.");
            TestHarness.AssertEqual(0, vm.VisibleLinks.Count,
                "Filtered-out token_embd nodes should remove their incident cluster links from the visible scene.");
            vm.TargetKindFilter = "All";
            vm.SelectNodeCommand.Execute(vm.VisibleNodes.Single(node => node.Label == "blk.0.attn_q"));
            TestHarness.Assert(vm.Inspector.Summary.Contains("int8 128x128", StringComparison.Ordinal) &&
                               vm.Inspector.Summary.Contains("16,384 parameters", StringComparison.Ordinal) &&
                               vm.Inspector.Summary.Contains("20,000 payload bytes", StringComparison.Ordinal),
                "Inspecting a tensor should expose storage kind, shape, parameter count, and payload size.");
            TestHarness.Assert(vm.Inspector.Summary.Contains("Group-32 scales (512 group(s)) min/mean/max 0.01000/0.02000/0.03000", StringComparison.Ordinal),
                "Quantized tensor inspection should disclose the group size, scale-group count, and scale range/mean.");
            TestHarness.Assert(vm.Inspector.Summary.Contains("LoRA A/B norms 0.20000/0.30000", StringComparison.Ordinal),
                "Tensor inspection should expose attached adapter norm metadata.");
            TestHarness.AssertEqual("Virtual Model Metadata", vm.Inspector.TrustState,
                "Tensor projection nodes should be identified as virtual in the inspector.");

            vm.SelectNodeCommand.Execute(vm.VisibleNodes.Single(node => node.Label == "output_norm"));
            TestHarness.Assert(vm.Inspector.Summary.Contains("f32 1x128", StringComparison.Ordinal) &&
                               vm.Inspector.Summary.Contains("No quantization scale groups (f32)", StringComparison.Ordinal) &&
                               vm.Inspector.Summary.Contains("No attached LoRA factor", StringComparison.Ordinal),
                "F32 tensor inspection should clearly state that quantization groups and LoRA factors are absent.");
        }

        private static void SemanticLayerHubProjectionTest()
        {
            var engine = new MockCoreEngineService { IsModelLoaded = true };
            engine.OnGetLoadedModelTensorStatistics = _ => Task.FromResult<IReadOnlyList<TensorStatistics>>(new[]
            {
                new TensorStatistics("blk.0.attn_q", "int8", 128, 128, 16_384, 20_000, 0.4, 0.01f, 0.03f, 0.02f, false, 0, 0),
                new TensorStatistics("blk.0.ffn_up", "int8", 256, 128, 32_768, 40_000, 0.6, 0.02f, 0.04f, 0.03f, false, 0, 0),
                new TensorStatistics("blk.2.attn_q", "int8", 128, 128, 16_384, 20_000, 0.5, 0.01f, 0.03f, 0.02f, false, 0, 0),
                new TensorStatistics("token_embd", "int8", 64, 128, 8_192, 10_000, 0.3, 0.01f, 0.02f, 0.015f, false, 0, 0)
            });
            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            vm.ViewMode = vm.AvailableViewModes.Single(mode => mode.StartsWith("Mode 1", StringComparison.Ordinal));

            TestHarness.Assert(vm.IsSemanticViewMode, "Mode 1 should enable the virtual layer-hub projection controls.");
            TestHarness.Assert(vm.ProjectLayerHubsCommand.CanExecute(null),
                "A loaded model should enable the on-demand layer-hub projection.");
            vm.ProjectLayerHubsCommand.ExecuteOrThrow();

            VisualizerNodeDto[] layerHubs = vm.VisibleNodes
                .Where(node => node.TargetKind == "ModelLayer")
                .OrderBy(node => node.Label, StringComparer.Ordinal)
                .ToArray();
            TestHarness.AssertEqual(3, layerHubs.Length,
                "Mode 1 should show one virtual stack hub and one hub for each layer found in tensor statistics.");
            TestHarness.Assert(layerHubs.All(node => node.IsVirtual),
                "Layer hubs must be presentation-only virtual nodes, not trusted graph records.");
            TestHarness.Assert(vm.VisibleLinks.Count(link => link.Label?.StartsWith("model_layer:", StringComparison.Ordinal) == true) == 2,
                "The architecture hub should connect to each projected layer hub.");
            TestHarness.Assert(layerHubs.Single(node => node.Label == "Layer 0").Summary.Contains("2 tensor(s)", StringComparison.Ordinal),
                "Layer summaries should be derived from loaded-model tensor counts.");
            TestHarness.Assert(vm.LayerProjectionStatus.Contains("Projected 2 virtual layer hub(s)", StringComparison.Ordinal),
                "The projection status should report the created layer hubs.");

            Guid[] firstProjectionIds = layerHubs.Select(node => node.Id).ToArray();
            vm.ProjectLayerHubsCommand.ExecuteOrThrow();
            Guid[] secondProjectionIds = vm.VisibleNodes
                .Where(node => node.TargetKind == "ModelLayer")
                .OrderBy(node => node.Label, StringComparer.Ordinal)
                .Select(node => node.Id)
                .ToArray();
            TestHarness.Assert(firstProjectionIds.SequenceEqual(secondProjectionIds),
                "Repeating the projection should produce stable virtual hub identities and ordering.");

            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            TestHarness.AssertEqual(4, vm.VisibleNodes.Count,
                "Focusing a graph bucket should retain its virtual layer hubs without spending the cluster node budget on them.");
            TestHarness.AssertEqual(3, vm.VisibleNodes.Count(node => node.TargetKind == "ModelLayer"),
                "All Mode 1 layer hubs should remain visible alongside the focused graph bucket.");

            vm.TargetKindFilter = "ModelLayer";
            TestHarness.AssertEqual(3, vm.VisibleNodes.Count,
                "ModelLayer target-kind filtering should isolate the virtual layer hubs.");
            vm.TargetKindFilter = "All";
            vm.ReturnToOverviewCommand.Execute(null);
            vm.ViewMode = vm.AvailableViewModes.Single(mode => mode.StartsWith("Mode 0", StringComparison.Ordinal));
            TestHarness.AssertEqual(2, vm.VisibleNodes.Count,
                "The standard graph mode should not retain Mode 1 virtual layer nodes.");
        }

        private static void TokenLayerAttributionProjectionTest()
        {
            var engine = new MockCoreEngineService { IsModelLoaded = true };
            engine.MockSnapshotNodes.Clear();
            Guid tokenId = Guid.Parse("88888888-8888-8888-8888-888888888888");
            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                tokenId, "model-token-42", "Word", 1, 0, 0, 1, 0.9,
                100, 160, 220, tokenId, true, "None", 0.9,
                "Selected synthetic Model token",
                LayoutBucketKey: "Word:trusted",
                PartOfSpeech: "Model",
                ModelTokenId: 42));
            engine.OnGetLoadedModelTensorStatistics = _ => Task.FromResult<IReadOnlyList<TensorStatistics>>(new[]
            {
                new TensorStatistics("blk.0.attn_q", "int8", 4, 4, 16, 20, 0.4, 0.01f, 0.02f, 0.015f, false, 0, 0),
                new TensorStatistics("blk.1.attn_q", "int8", 4, 4, 16, 20, 0.3, 0.01f, 0.02f, 0.015f, false, 0, 0),
                new TensorStatistics("blk.31.ffn_gate", "int8", 4, 4, 16, 20, 0.2, 0.01f, 0.02f, 0.015f, false, 0, 0),
                new TensorStatistics("token_embd", "int8", 4, 4, 16, 20, 0.2, 0.01f, 0.02f, 0.015f, false, 0, 0)
            });
            int requestedTokenId = -1;
            engine.OnGetLoadedModelTokenProjectionNorms = (requested, _) =>
            {
                requestedTokenId = requested;
                return Task.FromResult<IReadOnlyList<ProjectionNorm>>(new[]
                {
                    new ProjectionNorm("blk.0.attn_q", 3.0f),
                    new ProjectionNorm("blk.0.attn_k", 4.0f),
                    new ProjectionNorm("blk.0.ffn_up", 0.0f),
                    new ProjectionNorm("blk.1.attn_v", 2.0f),
                    new ProjectionNorm("blk.31.ffn_gate", 1.0f),
                    new ProjectionNorm("blk.32.attn_q", 100.0f),
                    new ProjectionNorm("token_embd", 50.0f),
                    new ProjectionNorm("blk.1.ffn_up", float.NaN),
                    new ProjectionNorm("blk.1.ffn_gate", -1.0f)
                });
            };

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            int trustedNodeCount = vm.TotalGraphNodes;
            int trustedLinkCount = vm.TotalGraphLinks;
            vm.ViewMode = vm.AvailableViewModes.Single(mode => mode.StartsWith("Mode 1", StringComparison.Ordinal));
            vm.Inspector.SelectedNode = vm.VisibleNodes.Single(node => node.ModelTokenId == 42);
            TestHarness.Assert(vm.ProjectTokenLayerAttributionCommand.CanExecute(null),
                "A selected persisted Model token in Mode 1 should enable attribution projection.");

            vm.MinWeightThreshold = 0.5;
            vm.ProjectTokenLayerAttributionCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(42, requestedTokenId,
                "ProjectionNorms should be requested for the selected token ID.");
            TestHarness.AssertEqual(1, vm.VisibleLinks.Count(link =>
                    link.Label?.StartsWith("token_layer_attribution:", StringComparison.Ordinal) == true),
                "Normalized layer attribution should be filtered by the current minimum-weight threshold.");
            TestHarness.Assert(!vm.VisibleLinks.Any(link => link.Label == "token_layer_attribution:42:32"),
                "Layer indices outside the supported 0–31 model range should be excluded.");
            VisualizerLinkDto layerZeroLink = vm.VisibleLinks.Single(link =>
                link.Label?.StartsWith("token_layer_attribution:", StringComparison.Ordinal) == true);
            TestHarness.Assert(layerZeroLink.SourceId == tokenId &&
                               layerZeroLink.Label == "token_layer_attribution:42:0" &&
                               layerZeroLink.Confidence == 1.0,
                "The strongest layer should receive the selected token's deterministic normalized attribution link.");
            TestHarness.Assert(vm.VisibleNodes.Any(node => node.Label == "Layer 0" && node.IsVirtual),
                "Attribution targets should reuse the virtual layer hubs from loaded tensor summaries.");
            TestHarness.AssertEqual(trustedNodeCount, vm.TotalGraphNodes,
                "Token-to-layer attribution must not add trusted graph nodes.");
            TestHarness.AssertEqual(trustedLinkCount, vm.TotalGraphLinks,
                "Token-to-layer attribution must not add trusted graph links.");
            TestHarness.Assert(vm.TokenLayerAttributionStatus.Contains("aggregated Q/K/V/output/gate/up L2 norms", StringComparison.Ordinal),
                "Projection status should explain the measured norm aggregation used for attribution.");

            vm.MinWeightThreshold = 0.39;
            TestHarness.AssertEqual(2, vm.VisibleLinks.Count(link =>
                    link.Label?.StartsWith("token_layer_attribution:", StringComparison.Ordinal) == true),
                "Lowering the link threshold should reveal the layer whose normalized score is 0.4.");
            vm.MinWeightThreshold = 0.19;
            TestHarness.Assert(vm.VisibleLinks.Any(link => link.Label == "token_layer_attribution:42:31"),
                "The final supported layer 31 should remain eligible for attribution projection.");
            vm.ViewMode = vm.AvailableViewModes.Single(mode => mode.StartsWith("Mode 0", StringComparison.Ordinal));
            TestHarness.AssertEqual(0, vm.VisibleLinks.Count,
                "Mode 0 should not retain Mode 1 token-to-layer projection links.");
        }

        private static void ClusterLayerAttributionProjectionTest()
        {
            static Guid TokenGuid(int tokenId) => Guid.Parse($"99999999-9999-9999-9999-{tokenId:D12}");

            var engine = new MockCoreEngineService { IsModelLoaded = true };
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            for (int index = 0; index < 100; index++)
            {
                int tokenId = 200 + index;
                engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                    TokenGuid(tokenId), $"layer-seed-{tokenId}", "Word", index, 0, 0, 1, 0.9,
                    110, 150, 210, TokenGuid(tokenId), true, "None", 0.9,
                    "Synthetic cluster-attribution seed",
                    LayoutBucketKey: index < 4 ? "Word:trusted" : "Sentence:untrusted",
                    PartOfSpeech: "Model",
                    ModelTokenId: tokenId));
            }
            engine.OnGetLoadedModelTensorStatistics = _ => Task.FromResult<IReadOnlyList<TensorStatistics>>(new[]
            {
                new TensorStatistics("blk.0.attn_q", "int8", 4, 4, 16, 20, 0.4, 0.01f, 0.02f, 0.015f, false, 0, 0),
                new TensorStatistics("blk.1.attn_q", "int8", 4, 4, 16, 20, 0.3, 0.01f, 0.02f, 0.015f, false, 0, 0)
            });
            var requestedTokenIds = new List<int>();
            engine.OnGetLoadedModelTokenProjectionNorms = (tokenId, _) =>
            {
                requestedTokenIds.Add(tokenId);
                return Task.FromResult<IReadOnlyList<ProjectionNorm>>(new[]
                {
                    new ProjectionNorm("blk.0.attn_q", 3.0f),
                    new ProjectionNorm("blk.0.attn_k", 4.0f),
                    new ProjectionNorm("blk.1.ffn_up", 2.0f)
                });
            };

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            vm.ViewMode = vm.AvailableViewModes.Single(mode => mode.StartsWith("Mode 1", StringComparison.Ordinal));
            vm.MinWeightThreshold = 0.8;
            TestHarness.Assert(vm.ProjectClusterLayerAttributionCommand.CanExecute(null),
                "A loaded model in Mode 1 should enable the bounded cluster attribution action.");

            vm.ProjectClusterLayerAttributionCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(64, requestedTokenIds.Count,
                "Cluster layer attribution should query up to the 64-token safety budget.");
            TestHarness.Assert(requestedTokenIds.SequenceEqual(Enumerable.Range(200, 64)),
                "Cluster attribution should select deterministic seeds by token ID up to the cap.");
            TestHarness.AssertEqual(64, vm.VisibleLinks.Count(link =>
                    link.Label?.StartsWith("cluster_layer_attribution:", StringComparison.Ordinal) == true),
                "Per-token normalized layer links should obey the current minimum-weight threshold.");
            TestHarness.Assert(vm.VisibleLinks.Where(link =>
                    link.Label?.StartsWith("cluster_layer_attribution:", StringComparison.Ordinal) == true)
                .All(link => link.SourceId == TokenGuid(int.Parse(link.Label!.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture))),
                "Each bounded attribution edge should retain its source Model token identity.");
            TestHarness.AssertEqual(100, vm.TotalGraphNodes,
                "Cluster-to-layer projection must not alter trusted node totals.");

            requestedTokenIds.Clear();
            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            vm.ProjectClusterLayerAttributionCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(4, requestedTokenIds.Count,
                "Focused cluster attribution should query only the visible Model tokens in that bucket.");
            TestHarness.Assert(requestedTokenIds.All(tokenId => tokenId is >= 200 and < 204),
                "A token from another primary bucket must not be used as a focused attribution seed.");
            TestHarness.AssertEqual(4, vm.VisibleLinks.Count(link =>
                    link.Label?.StartsWith("cluster_layer_attribution:", StringComparison.Ordinal) == true),
                "Focused attribution should remain within the selected bucket and minimum-weight threshold.");
        }

        private static void ClusterFocusNavigationTest()
        {
            var engine = new MockCoreEngineService();
            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();

            TestHarness.Assert(vm.AvailableClusterFocus.Any(option => option.IsOverview),
                "The focus picker should include an overview option.");
            VisualizerClusterFocusOption wordBucket = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            TestHarness.Assert(wordBucket.DisplayName.Contains("1 loaded", StringComparison.Ordinal),
                "Focus options should disclose their count within the loaded snapshot.");
            int frameBeforeFocus = vm.FrameAllRequestId;
            vm.SelectedClusterFocus = wordBucket;
            TestHarness.Assert(vm.IsClusterFocused, "Selecting a primary layout bucket should enter focused mode.");
            TestHarness.AssertEqual(1, vm.VisibleNodes.Count, "Focus should reveal only nodes assigned to the selected bucket.");
            TestHarness.Assert(vm.FrameAllRequestId > frameBeforeFocus,
                "Focusing a bucket should frame the bounded visible selection in the 3D viewport.");
            TestHarness.Assert(vm.ClusterFocusStatus.Contains("Word:trusted", StringComparison.Ordinal),
                "Focus status should identify the selected bucket.");

            int frameBeforeOverview = vm.FrameAllRequestId;
            TestHarness.Assert(vm.ReturnToOverviewCommand.CanExecute(null), "Return-to-overview should be enabled while focused.");
            vm.ReturnToOverviewCommand.Execute(null);
            TestHarness.Assert(!vm.IsClusterFocused, "Return-to-overview should clear the bucket focus.");
            TestHarness.AssertEqual(2, vm.VisibleNodes.Count, "Overview should restore the full loaded snapshot.");
            TestHarness.Assert(vm.FrameAllRequestId > frameBeforeOverview,
                "Returning to overview should frame the restored snapshot.");

            var largeEngine = new MockCoreEngineService();
            largeEngine.MockSnapshotNodes.Clear();
            for (int index = 0; index < 600; index++)
            {
                largeEngine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                    Guid.NewGuid(), $"bucket-word-{index}", "Word", index, 0, 0, 1, 0.8,
                    80, 120, 180, Guid.NewGuid(), true, "Noun", 0.8,
                    "Synthetic cluster node", LayoutBucketKey: "Word:trusted"));
            }

            var largeVm = CreateLegacyVisualizerViewModel(
                largeEngine,
                new MockDialogService(),
                new ImmediateDispatcherService());
            largeVm.RefreshSnapshotCommand.ExecuteOrThrow();
            largeVm.ClusterNodeBudget = 500;
            largeVm.SelectedClusterFocus = largeVm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            TestHarness.AssertEqual(500, largeVm.VisibleNodes.Count,
                "Focused reveal should stop at the default 500-node lower bound.");
            largeVm.ClusterNodeBudget = 550;
            TestHarness.AssertEqual(550, largeVm.VisibleNodes.Count,
                "Increasing the budget should reveal additional nodes up to the configured cap.");
            largeVm.ClusterNodeBudget = 15_000;
            TestHarness.AssertEqual(15_000, largeVm.ClusterNodeBudget,
                "The cluster budget should clamp at the plan's 15,000-node maximum.");
            TestHarness.AssertEqual(600, largeVm.VisibleNodes.Count,
                "The budget cannot reveal more nodes than the current snapshot contains.");
        }

        private static void FocusedCrossClusterNeighborRevealTest()
        {
            var engine = new MockCoreEngineService();
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            Guid inspectedId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                inspectedId, "focused-anchor", "Word", 0, 0, 0, 1, 0.9,
                100, 150, 200, inspectedId, true, "None", 0.9,
                "Selected node in focused bucket", LayoutBucketKey: "Word:trusted"));

            var neighborIds = new List<Guid>();
            for (int index = 0; index < 40; index++)
            {
                Guid neighborId = Guid.Parse($"bbbbbbbb-bbbb-bbbb-bbbb-{index:D12}");
                neighborIds.Add(neighborId);
                engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                    neighborId, $"remote-neighbor-{index:D2}", "Word", index + 1, 0, 0, 1, 0.8,
                    120, 160, 210, neighborId, true, "None", 0.8,
                    "Cross-cluster test neighbor", LayoutBucketKey: "Sentence:untrusted"));
                engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                    inspectedId, neighborId, "Related", (index + 1) / 40.0,
                    Guid.NewGuid(), "focused-anchor", $"remote-neighbor-{index:D2}",
                    $"cross-cluster:{index:D2}", "Reasoning"));
            }
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                neighborIds[39], neighborIds[38], "Related", 1.0, Guid.NewGuid(),
                "remote-neighbor-39", "remote-neighbor-38", "remote-only-link", "Reasoning"));

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            TestHarness.AssertEqual(1, vm.VisibleNodes.Count,
                "Without an inspected focused node, cross-cluster neighbors should remain hidden.");

            vm.Inspector.SelectedNode = vm.VisibleNodes.Single(node => node.Id == inspectedId);
            TestHarness.AssertEqual(33, vm.VisibleNodes.Count,
                "Inspecting a focused node should reveal at most 32 remote neighbors in addition to focused members.");
            TestHarness.AssertEqual(32, vm.VisibleLinks.Count,
                "Only the selected node's bounded cross-cluster links should be added, not links among revealed neighbors.");
            TestHarness.Assert(vm.VisibleLinks.All(link => link.SourceId == inspectedId || link.TargetId == inspectedId),
                "Every revealed cross-cluster link should be incident to the inspected node.");
            TestHarness.Assert(neighborIds.Skip(8).All(id => vm.VisibleNodes.Any(node => node.Id == id)) &&
                               neighborIds.Take(8).All(id => vm.VisibleNodes.All(node => node.Id != id)),
                "The 32-neighbor cap should retain the highest-confidence candidates deterministically.");
            TestHarness.Assert(vm.ClusterFocusStatus.Contains("32 inspected cross-cluster neighbor(s)", StringComparison.Ordinal),
                "Focus status should disclose the extra inspected neighbors outside the reveal budget.");

            vm.MinWeightThreshold = 0.98;
            TestHarness.AssertEqual(2, vm.VisibleNodes.Count,
                "Raising the confidence threshold should also bound remote neighbor nodes to eligible links.");
            TestHarness.AssertEqual(1, vm.VisibleLinks.Count,
                "Only remote links meeting the active minimum-weight threshold should remain visible.");
            TestHarness.Assert(vm.VisibleLinks.All(link => link.SourceId == inspectedId || link.TargetId == inspectedId),
                "Threshold filtering must not expose unrelated links between remote neighbors.");
        }

        private static void TransitiveCrossClusterNeighborRevealTest()
        {
            var engine = new MockCoreEngineService();
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            Guid anchorId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
            Guid firstId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
            Guid secondId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
            Guid thirdId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
            Guid fourthId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");

            static VisualizerNodeDto Node(Guid id, string label, int x, string bucket) => new(
                id, label, "Word", x, 0, 0, 1, 0.9,
                100, 150, 200, id, true, "None", 0.9,
                "Synthetic transitive-neighbor test node", LayoutBucketKey: bucket);

            static VisualizerLinkDto Link(Guid source, Guid target, double confidence, string label) => new(
                source, target, "Related", confidence, Guid.NewGuid(), source.ToString(), target.ToString(),
                label, "Reasoning");

            engine.MockSnapshotNodes.Add(Node(anchorId, "anchor", 0, "Word:trusted"));
            engine.MockSnapshotNodes.Add(Node(firstId, "first-hop-a", 1, "Sentence:untrusted"));
            engine.MockSnapshotNodes.Add(Node(secondId, "first-hop-b", 2, "Sentence:untrusted"));
            engine.MockSnapshotNodes.Add(Node(thirdId, "second-hop", 3, "Sentence:untrusted"));
            engine.MockSnapshotNodes.Add(Node(fourthId, "third-hop-filtered", 4, "Sentence:untrusted"));
            engine.MockSnapshotLinks.Add(Link(anchorId, firstId, 0.9, "anchor-first-a"));
            engine.MockSnapshotLinks.Add(Link(anchorId, secondId, 0.8, "anchor-first-b"));
            engine.MockSnapshotLinks.Add(Link(firstId, thirdId, 0.9, "first-a-second"));
            engine.MockSnapshotLinks.Add(Link(secondId, thirdId, 0.7, "first-b-second"));
            engine.MockSnapshotLinks.Add(Link(firstId, secondId, 0.99, "cycle-between-first-hop-nodes"));
            engine.MockSnapshotLinks.Add(Link(thirdId, fourthId, 0.4, "below-threshold-third-hop"));

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            vm.Inspector.SelectedNode = vm.VisibleNodes.Single(node => node.Id == anchorId);
            vm.MinWeightThreshold = 0.5;

            TestHarness.AssertEqual(3, vm.VisibleNodes.Count,
                "Initial inspection should reveal exactly the direct cross-cluster hop: " +
                string.Join(", ", vm.VisibleNodes.Select(node => node.Label)) +
                $"; {vm.CrossClusterRevealStatus}; links={string.Join(",", vm.VisibleLinks.Select(link => link.Label))}");
            TestHarness.AssertEqual(2, vm.VisibleLinks.Count,
                "Only direct inspected-node links should render before explicit expansion.");
            TestHarness.Assert(vm.CrossClusterRevealStatus.StartsWith("Hop 1:", StringComparison.Ordinal),
                "The reveal status should identify the current direct-neighbor hop.");
            TestHarness.Assert(vm.RevealNextCrossClusterHopCommand.CanExecute(null),
                "A focused inspected node with a visible frontier should enable the next-hop command.");

            vm.RevealNextCrossClusterHopCommand.Execute(null);
            TestHarness.AssertEqual(4, vm.VisibleNodes.Count,
                "One activation should add only the next frontier node, not continue transitively.");
            TestHarness.AssertEqual(4, vm.VisibleLinks.Count,
                "The second hop should show its two eligible duplicate-route links plus the direct links.");
            TestHarness.AssertEqual(1, vm.VisibleNodes.Count(node => node.Id == thirdId),
                "A node reachable from two frontier nodes should be deduplicated.");
            TestHarness.Assert(!vm.VisibleNodes.Any(node => node.Id == fourthId),
                "Nodes beyond the current hop and below the link threshold must remain hidden.");
            TestHarness.Assert(!vm.VisibleLinks.Any(link => link.Label == "cycle-between-first-hop-nodes"),
                "A cycle between already revealed frontier nodes must not leak an unrelated link.");
            TestHarness.Assert(vm.CrossClusterRevealStatus.StartsWith("Hop 2:", StringComparison.Ordinal),
                "One activation should advance the displayed hop count by exactly one.");

            vm.RevealNextCrossClusterHopCommand.Execute(null);
            TestHarness.Assert(!vm.VisibleNodes.Any(node => node.Id == fourthId),
                "An ineligible edge must not reveal the next node.");
            TestHarness.Assert(vm.CrossClusterRevealStatus.Contains("No eligible unseen", StringComparison.Ordinal),
                "A filtered-out next hop should be reported without falsely advancing the frontier.");

            vm.MinWeightThreshold = 0.3;
            TestHarness.Assert(vm.RevealNextCrossClusterHopCommand.CanExecute(null),
                "The current frontier should remain available after relaxing a link filter.");
            vm.RevealNextCrossClusterHopCommand.Execute(null);
            TestHarness.Assert(vm.VisibleNodes.Any(node => node.Id == fourthId),
                "After relaxing the threshold, the next explicit activation should reveal exactly the third hop.");
            TestHarness.Assert(vm.CrossClusterRevealStatus.StartsWith("Hop 3:", StringComparison.Ordinal),
                "The final projection status should reflect the third one-hop expansion.");
        }

        private static void TransitiveCrossClusterNeighborCapTest()
        {
            var engine = new MockCoreEngineService();
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            Guid anchorId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
            Guid previousId = anchorId;
            for (int index = 0; index <= 40; index++)
            {
                Guid nodeId = index == 0
                    ? anchorId
                    : Guid.Parse($"ffffffff-ffff-ffff-ffff-{index:D12}");
                string bucket = index == 0 ? "Word:trusted" : "Sentence:untrusted";
                engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                    nodeId, $"chain-{index:D2}", "Word", index, 0, 0, 1, 0.9,
                    100, 150, 200, nodeId, true, "None", 0.9,
                    "Synthetic over-budget neighbor chain", LayoutBucketKey: bucket));
                if (index > 0)
                {
                    engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                        previousId, nodeId, "Related", 0.9, Guid.NewGuid(),
                        $"chain-{index - 1:D2}", $"chain-{index:D2}", $"chain-edge:{index:D2}", "Reasoning"));
                }
                previousId = nodeId;
            }

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            vm.Inspector.SelectedNode = vm.VisibleNodes.Single(node => node.Id == anchorId);
            int expansions = 0;
            while (vm.RevealNextCrossClusterHopCommand.CanExecute(null))
            {
                vm.RevealNextCrossClusterHopCommand.Execute(null);
                expansions++;
            }

            TestHarness.AssertEqual(31, expansions,
                "The direct hop consumes one slot, leaving exactly 31 explicit expansions in the shared 32-node budget.");
            TestHarness.AssertEqual(33, vm.VisibleNodes.Count,
                "The inspected anchor plus 32 remote nodes should be visible at the cap.");
            TestHarness.AssertEqual(32, vm.VisibleLinks.Count,
                "Only the 32 path links that revealed those remote nodes should be visible.");
            TestHarness.Assert(!vm.RevealNextCrossClusterHopCommand.CanExecute(null),
                "The next-hop command must disable once the existing total neighbor cap is exhausted.");
            TestHarness.Assert(vm.CrossClusterRevealStatus.Contains("32/32", StringComparison.Ordinal),
                "The status should disclose that the shared neighbor cap has been reached.");
        }

        private static void TokenModeTransitiveBpeRevealTest()
        {
            var engine = new MockCoreEngineService();
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            Guid anchorId = Guid.Parse("11111111-1111-1111-1111-111111111111");
            Guid firstMergeId = Guid.Parse("22222222-2222-2222-2222-222222222222");
            Guid secondMergeId = Guid.Parse("33333333-3333-3333-3333-333333333333");
            Guid lexicalId = Guid.Parse("44444444-4444-4444-4444-444444444444");

            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                anchorId, "token 10: a", "Word", 0, 0, 0, 1, 0.9,
                100, 160, 220, anchorId, true, "None", 0.9,
                "Model BPE anchor", LayoutBucketKey: "Word:trusted", PartOfSpeech: "Model", ModelTokenId: 10));
            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                firstMergeId, "token 11: ab", "Word", 1, 0, 0, 1, 0.9,
                100, 160, 220, firstMergeId, true, "None", 0.9,
                "First remote Model BPE token", LayoutBucketKey: "Sentence:untrusted", PartOfSpeech: "Model", ModelTokenId: 11));
            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                secondMergeId, "token 12: abc", "Word", 2, 0, 0, 1, 0.9,
                100, 160, 220, secondMergeId, true, "None", 0.9,
                "Second remote Model BPE token", LayoutBucketKey: "Sentence:untrusted", PartOfSpeech: "Model", ModelTokenId: 12));
            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                lexicalId, "abc", "Word", 3, 0, 0, 1, 0.9,
                100, 160, 220, lexicalId, true, "Noun", 0.9,
                "Lexical word must not enter token view", LayoutBucketKey: "Sentence:untrusted", PartOfSpeech: "Noun"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                anchorId, firstMergeId, "PartOf", 0.9, Guid.NewGuid(), "token 10", "token 11",
                "bpe_merge:1", "Import", "A12"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                firstMergeId, secondMergeId, "PartOf", 0.9, Guid.NewGuid(), "token 11", "token 12",
                "bpe_merge:2", "Import", "A12"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                firstMergeId, lexicalId, "PartOf", 1.0, Guid.NewGuid(), "token 11", "abc",
                "bpe_merge:3", "Import", "A12"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                anchorId, secondMergeId, "Related", 1.0, Guid.NewGuid(), "token 10", "token 12",
                "semantic-shortcut", "Reasoning"));

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            vm.ViewMode = vm.AvailableViewModes.Single(mode => mode.StartsWith("Mode 3", StringComparison.Ordinal));
            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            vm.Inspector.SelectedNode = vm.VisibleNodes.Single(node => node.Id == anchorId);

            TestHarness.AssertEqual(2, vm.VisibleNodes.Count,
                "Mode 3 focused inspection should show the anchor and only its direct Model-token BPE neighbor.");
            TestHarness.AssertEqual("bpe_merge:1", vm.VisibleLinks.Single().Label,
                "Mode 3 should allow the direct BPE merge edge.");
            vm.RevealNextCrossClusterHopCommand.Execute(null);
            TestHarness.AssertEqual(3, vm.VisibleNodes.Count,
                "One explicit Mode 3 expansion should reveal the next Model-token BPE hop.");
            TestHarness.Assert(vm.VisibleNodes.All(node => node.PartOfSpeech == "Model"),
                "Transitive Mode 3 reveals must continue to exclude lexical non-Model nodes.");
            TestHarness.Assert(vm.VisibleLinks.Select(link => link.Label).OrderBy(label => label, StringComparer.Ordinal)
                    .SequenceEqual(new[] { "bpe_merge:1", "bpe_merge:2" }),
                "Only BPE path links should render; semantic shortcuts and lexical-token links must stay hidden.");
            TestHarness.Assert(!vm.VisibleLinks.Any(link => link.Label == "semantic-shortcut" || link.Label == "bpe_merge:3"),
                "Mode 3 expansion must not leak semantic shortcuts or a merge edge to a lexical word.");
        }

        private static void PersistedSubClusterRevealTest()
        {
            var engine = new MockCoreEngineService();
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            Guid anchorId = Guid.Empty;
            Guid siblingSubClusterId = Guid.Empty;
            for (int index = 0; index < 2_601; index++)
            {
                string clusterKey = index < 2_501 ? "a12:subword:c" : $"a12:test-partition:{index}";
                Guid nodeId = Guid.NewGuid();
                if (index == 0) anchorId = nodeId;
                if (index == 2_501) siblingSubClusterId = nodeId;
                engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                    nodeId, $"token-{index}", "Word", index, 0, 0, 1, 0.8,
                    80, 120, 180, Guid.NewGuid(), true, "None", 0.8,
                    "Persisted synthetic token partition",
                    LayoutBucketKey: "Word:trusted",
                    PartOfSpeech: "Model",
                    ClusterKey: clusterKey));
            }
            Guid outsideBucketId = Guid.Parse("abababab-abab-abab-abab-abababababab");
            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                outsideBucketId, "outside-parent-bucket", "Word", 0, 0, 0, 1, 0.8,
                80, 120, 180, outsideBucketId, true, "None", 0.8,
                "Synthetic node in another primary bucket",
                LayoutBucketKey: "Sentence:untrusted",
                ClusterKey: "other:bucket"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                anchorId, siblingSubClusterId, "Related", 0.9, Guid.NewGuid(),
                "token-0", "token-2501", "same-parent-other-subcluster", "Reasoning"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                anchorId, outsideBucketId, "Related", 0.8, Guid.NewGuid(),
                "token-0", "outside-parent-bucket", "other-primary-bucket", "Reasoning"));

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(2_000, vm.ClusterNodeBudget,
                "The default reveal budget should match the accepted B21 value.");
            VisualizerClusterFocusOption subwordC = vm.AvailableClusterFocus.Single(option =>
                option.IsSubCluster && option.PersistedClusterKey == "a12:subword:c");
            TestHarness.AssertEqual(2_501, subwordC.LoadedNodeCount,
                "Persisted sub-cluster options should count loaded members accurately.");
            TestHarness.Assert(subwordC.DisplayName.Contains("Word:trusted / a12:subword:c", StringComparison.Ordinal),
                "The focus picker should show the parent layout bucket and persisted sub-cluster key.");
            TestHarness.AssertEqual(62, vm.VisibleSubClusterSpheres.Count,
                "Overview should cap persisted sub-cluster spheres so the two primary spheres keep the total at 64.");
            TestHarness.Assert(vm.VisibleSubClusterSpheres.Count + vm.Layout!.Buckets.Count <= 64,
                "Primary and persisted cluster spheres together should respect the B21 64-sphere cap.");
            TestHarness.Assert(vm.VisibleSubClusterSpheres.Any(sphere => sphere.FocusKey == subwordC.Key),
                "The rendered sphere should carry the exact dropdown focus key accepted by FocusClusterCommand.");
            TestHarness.Assert(vm.VisibleSubClusterSpheres.All(sphere =>
                    (sphere.ParentBucketKey == "Word:trusted" || sphere.ParentBucketKey == "Sentence:untrusted") && sphere.Radius > 0),
                "Persisted sub-cluster sphere DTOs should include their parent and valid bounds.");
            TestHarness.Assert(vm.VisibleSubClusterSpheres.Any(sphere => sphere.ParentBucketKey == "Sentence:untrusted"),
                "Overview sphere allocation should consider sub-clusters from every bucket, ordered by count then key.");

            vm.FocusClusterCommand.Execute(subwordC.Key);
            TestHarness.Assert(vm.SelectedClusterFocus.IsSubCluster,
                "Selecting a persisted sphere focus key should enter the matching sub-cluster through the focus command.");
            TestHarness.AssertEqual(0, vm.VisibleSubClusterSpheres.Count,
                "Entering a sub-cluster should replace the macro sub-cluster spheres rather than accumulating them.");
            TestHarness.AssertEqual(2_000, vm.VisibleNodes.Count,
                "Sub-cluster focus should reveal only its members and respect the default node budget.");
            TestHarness.Assert(vm.VisibleNodes.All(node => node.ClusterKey == "a12:subword:c"),
                "No node from another persisted sub-cluster should leak into the bounded reveal.");

            vm.Inspector.SelectedNode = vm.VisibleNodes.Single(node => node.Id == anchorId);
            TestHarness.AssertEqual(2_002, vm.VisibleNodes.Count,
                "A focused inspected A12 node should reveal cross-sub-cluster and cross-primary neighbors beyond the member budget.");
            TestHarness.Assert(vm.VisibleNodes.Any(node => node.Id == siblingSubClusterId) &&
                               vm.VisibleNodes.Any(node => node.Id == outsideBucketId),
                "Sub-cluster focus should permit loaded neighbors from another A12 partition or primary bucket.");
            TestHarness.AssertEqual(2, vm.VisibleLinks.Count,
                "Both eligible cross-scope path links should be visible in persisted sub-cluster focus.");

            VisualizerClusterFocusOption otherSubCluster = vm.AvailableClusterFocus.Single(option =>
                option.IsSubCluster && option.PersistedClusterKey == "a12:test-partition:2501");
            vm.FocusClusterCommand.Execute(otherSubCluster.Key);
            TestHarness.AssertEqual(1, vm.VisibleNodes.Count,
                "Changing the focused persisted sub-cluster should reset neighbor reveals from the previous anchor.");
            TestHarness.Assert(vm.VisibleNodes.Single().Id == siblingSubClusterId,
                "Only the newly focused sub-cluster member should remain after the focus change.");

            vm.FocusClusterCommand.Execute(subwordC.Key);
            TestHarness.AssertEqual(2_000, vm.VisibleNodes.Count,
                "Returning to the original sub-cluster should restore its bounded members without stale neighbors.");

            vm.ClusterNodeBudget = 2_400;
            TestHarness.AssertEqual(2_400, vm.VisibleNodes.Count,
                "Changing the budget should reveal additional nodes from the same persisted sub-cluster.");
            vm.ReturnToOverviewCommand.Execute(null);
            TestHarness.AssertEqual(2_602, vm.VisibleNodes.Count,
                "Returning to overview should restore all primary and persisted sub-cluster snapshot nodes.");
            TestHarness.AssertEqual(62, vm.VisibleSubClusterSpheres.Count,
                "Returning to overview should restore the bounded persisted sub-cluster sphere set.");
        }

        private static void MacroOverviewAggregatesBucketsTest()
        {
            var engine = new MockCoreEngineService();
            Guid wordNodeId = engine.MockSnapshotNodes[0].Id;
            Guid sentenceNodeId = engine.MockSnapshotNodes[1].Id;
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                sentenceNodeId, wordNodeId, "Synonym", 0.7, Guid.NewGuid(), "Node2", "Node1", "reverse", "Reasoning"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                wordNodeId, sentenceNodeId, "Synonym", 0.2, Guid.NewGuid(), "Node1", "Node2", "weak", "Reasoning"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                sentenceNodeId, wordNodeId, "ContainsWord", 1.0, Guid.NewGuid(), "Node2", "Node1", "staged", "StagedContainment", IsVisualOnly: true));

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(2, vm.MacroHubBadges.Count,
                "Overview should create one loaded-count badge for each populated primary layout bucket.");
            TestHarness.AssertEqual(2, vm.MacroLandmarks.Count,
                "Overview should expose the bounded weighted landmark candidates from the loaded snapshot.");
            TestHarness.AssertEqual("Node1", vm.MacroLandmarks[0].Label,
                "Top-weighted landmark ranking should be deterministic and descending by node weight.");
            TestHarness.Assert(vm.MacroHubBadges.All(hub => hub.LoadedNodeCount == 1),
                "Macro badges should report nodes loaded in the current snapshot, not full-store guesses.");
            TestHarness.AssertEqual(1, vm.MacroInterClusterLinks.Count,
                "Reverse-direction and parallel links should aggregate to one undirected inter-cluster beam.");
            TestHarness.AssertEqual(3, vm.MacroInterClusterLinks[0].LinkCount,
                "Aggregated beam count should include all three non-staged loaded cross-bucket links.");
            TestHarness.Assert(Math.Abs(vm.MacroInterClusterLinks[0].AggregateConfidence - 1.8) < 1e-10,
                "Aggregated beams should sum link confidence for visual weighting.");
            TestHarness.AssertEqual(3, vm.MacroHubBadges.Single(hub => hub.BucketKey == "Word:trusted").InterClusterLinkCount,
                "Each hub badge should count its incident inter-cluster assertions.");

            vm.MinWeightThreshold = 0.5;
            TestHarness.AssertEqual(2, vm.MacroInterClusterLinks[0].LinkCount,
                "Macro aggregates should respect the minimum-weight visibility threshold.");
            vm.ShowStagedContainmentLinks = true;
            TestHarness.AssertEqual(3, vm.MacroInterClusterLinks[0].LinkCount,
                "Enabling staged containment should include its cross-cluster link without changing stored data.");

            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            TestHarness.AssertEqual(0, vm.MacroHubBadges.Count,
                "Macro hub badges and beams should disappear while focused inside a primary bucket.");
            TestHarness.AssertEqual(0, vm.MacroLandmarks.Count,
                "Macro landmarks should also leave the overview while focused into a bucket.");
            vm.ReturnToOverviewCommand.Execute(null);
            TestHarness.AssertEqual(2, vm.MacroHubBadges.Count,
                "Returning to overview should rebuild the macro badges.");

            var manyNodes = new List<VisualizerNodeDto>();
            var manyBuckets = new List<VisualizerLayoutBucketDto>();
            for (int index = 0; index < 70; index++)
            {
                string bucketKey = $"Word:hub-{index:D2}";
                Guid nodeId = Guid.NewGuid();
                manyNodes.Add(new VisualizerNodeDto(
                    nodeId, $"hub-node-{index}", "Word", index * 3.0, 0, 0, 1, 0.8,
                    80, 120, 180, Guid.NewGuid(), true, "None", index / 70.0,
                    "Macro cap fixture", LayoutBucketKey: bucketKey));
                manyBuckets.Add(new VisualizerLayoutBucketDto(
                    bucketKey, "Word", true, index * 3.0, 0, 0, 2));
            }
            var manyLinks = new List<VisualizerLinkDto>();
            for (int source = 0; source < 24; source++)
            {
                for (int target = source + 1; target < 24; target++)
                {
                    manyLinks.Add(new VisualizerLinkDto(
                        manyNodes[source].Id, manyNodes[target].Id, "Synonym", 0.5,
                        Guid.NewGuid(), manyNodes[source].Label, manyNodes[target].Label,
                        "macro-fixture", "Reasoning"));
                }
            }
            var boundedEngine = new MockCoreEngineService
            {
                OnBuildGraphSnapshot = (_, _, _) => Task.FromResult(new VisualizerSnapshotDto(
                    manyNodes, manyLinks, manyNodes.Count, manyLinks.Count, 0,
                    new VisualizerLayoutDto(manyBuckets, 0, 0, 0)))
            };
            var boundedVm = CreateLegacyVisualizerViewModel(
                boundedEngine, new MockDialogService(), new ImmediateDispatcherService());
            boundedVm.RefreshSnapshotCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(64, boundedVm.MacroHubBadges.Count,
                "The macro overview should cap rendered hub badges at the accepted 64-sphere limit.");
            TestHarness.AssertEqual(256, boundedVm.MacroInterClusterLinks.Count,
                "Aggregated inter-cluster beams should be deterministically capped at 256.");
            TestHarness.AssertEqual(32, boundedVm.MacroLandmarks.Count,
                "Top-weighted macro landmark nodes should be capped at 32.");
            TestHarness.AssertEqual("hub-node-69", boundedVm.MacroLandmarks[0].Label,
                "The strongest loaded node should be selected as the first macro landmark.");
            TestHarness.Assert(boundedVm.MacroHubBadges.SequenceEqual(boundedVm.MacroHubBadges
                    .OrderByDescending(hub => hub.LoadedNodeCount).ThenBy(hub => hub.BucketKey, StringComparer.Ordinal)),
                "When capped, macro hubs should use stable loaded-count then bucket-key ordering.");
        }

        private static void NodeParameterSearchTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = CreateLegacyVisualizerViewModel(engine, dialog, dispatcher);
            vm.RefreshSnapshotCommand.ExecuteOrThrow();

            // 1. Search Node by Node ID (GUID) without clicking in 3D
            vm.SelectedSearchParameter = "Node: Node ID (GUID)";
            vm.ParameterSearchQuery = "22222222-2222-2222-2222-222222222222";
            vm.ExecuteParameterSearchCommand.Execute(null);

            TestHarness.Assert(!vm.HasSearchMiss, "Exact Node ID should be found.");
            TestHarness.Assert(vm.Inspector.HasNodeSelection, "Matched node should be selected in Inspector automatically.");
            TestHarness.AssertEqual("Node2", vm.Inspector.Label, "Inspector should inspect Node2.");

            // 2. Search Node by Target ID (GUID)
            vm.SelectedSearchParameter = "Node: Target ID (GUID)";
            vm.ParameterSearchQuery = "aaaaaaaa-1111-1111-1111-111111111111";
            vm.ExecuteParameterSearchCommand.Execute(null);
            TestHarness.Assert(!vm.HasSearchMiss, "Target ID should be found.");
            TestHarness.AssertEqual("Node1", vm.Inspector.Label, "Inspector should switch to Node1.");

            // 3. Search Node by Trust State
            vm.SelectedSearchParameter = "Node: Trust State (Trusted/Untrusted)";
            vm.ParameterSearchQuery = "Untrusted";
            vm.ExecuteParameterSearchCommand.Execute(null);
            TestHarness.AssertEqual(1, vm.ParameterSearchResults.Count, "Should find 1 untrusted node.");
            TestHarness.AssertEqual("Node2", vm.Inspector.Label, "Node2 is untrusted.");
        }

        private static void LinkParameterSearchTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = CreateLegacyVisualizerViewModel(engine, dialog, dispatcher);
            vm.RefreshSnapshotCommand.ExecuteOrThrow();

            // 1. Search Link by Assertion ID (GUID)
            vm.SelectedSearchParameter = "Link: Assertion ID (GUID)";
            vm.ParameterSearchQuery = "99999999-9999-9999-9999-999999999999";
            vm.ExecuteParameterSearchCommand.Execute(null);

            TestHarness.Assert(!vm.HasSearchMiss, "Link Assertion ID should be found.");
            TestHarness.Assert(vm.Inspector.HasLinkSelection, "Inspector should switch to Link mode.");
            TestHarness.Assert(!vm.Inspector.HasNodeSelection, "Node selection should clear when Link is inspected.");
            TestHarness.AssertEqual("ContainsWord", vm.Inspector.LinkRelationType, "Link relation should be ContainsWord.");

            // 2. Search Link by Label
            vm.ClearSelectionCommand.Execute(null);
            TestHarness.Assert(!vm.Inspector.HasSelection, "Selection cleared.");

            vm.SelectedSearchParameter = "Link: Label";
            vm.ParameterSearchQuery = "step:1";
            vm.ExecuteParameterSearchCommand.Execute(null);
            TestHarness.Assert(!vm.HasSearchMiss, "Link label 'step:1' should match.");
            TestHarness.Assert(vm.Inspector.HasLinkSelection, "Link should be selected.");

            // 3. Search Link by Author
            vm.SelectedSearchParameter = "Link: Author";
            vm.ParameterSearchQuery = "Workbench";
            vm.ExecuteParameterSearchCommand.Execute(null);
            TestHarness.AssertEqual(1, vm.ParameterSearchResults.Count, "Author 'Workbench' should match 1 link.");
        }

        private static void ParameterSearchNotFoundFeedbackTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = CreateLegacyVisualizerViewModel(engine, dialog, dispatcher);
            vm.RefreshSnapshotCommand.ExecuteOrThrow();

            // 1. Unknown Node Label
            vm.SelectedSearchParameter = "Node: Label";
            vm.ParameterSearchQuery = "NonExistentEntityXYZ";
            vm.ExecuteParameterSearchCommand.Execute(null);

            TestHarness.Assert(vm.HasSearchFeedback, "Feedback banner should be visible.");
            TestHarness.Assert(vm.HasSearchMiss, "HasSearchMiss should be true when node is not found.");
            TestHarness.Assert(vm.SearchFeedbackMessage.Contains("Not found", StringComparison.OrdinalIgnoreCase), "Feedback message should state Not found.");

            // 2. Malformed GUID for GUID parameter
            vm.SelectedSearchParameter = "Link: Assertion ID (GUID)";
            vm.ParameterSearchQuery = "bad-guid";
            vm.ExecuteParameterSearchCommand.Execute(null);

            TestHarness.Assert(vm.HasSearchMiss, "Malformed GUID should flag search miss.");
            TestHarness.Assert(vm.SearchFeedbackMessage.Contains("Invalid GUID", StringComparison.OrdinalIgnoreCase), "Feedback should report Invalid GUID.");

            // 3. Valid GUID that does not exist
            vm.SelectedSearchParameter = "Link: Assertion ID (GUID)";
            vm.ParameterSearchQuery = Guid.NewGuid().ToString();
            vm.ExecuteParameterSearchCommand.Execute(null);

            TestHarness.Assert(vm.HasSearchMiss, "Unknown Assertion GUID should flag search miss.");
            TestHarness.Assert(vm.SearchFeedbackMessage.Contains("Not found", StringComparison.OrdinalIgnoreCase), "Feedback should report Not found.");
        }

        private static void ClassSearchAndLayoutOverlayTest()
        {
            var vm = CreateLegacyVisualizerViewModel(
                new MockCoreEngineService(),
                new MockDialogService(),
                new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();

            TestHarness.Assert(!vm.ShowLayoutOverlay, "Layout overlay should default to off.");
            vm.ShowLayoutOverlay = true;
            TestHarness.Assert(vm.ShowLayoutOverlay, "Layout overlay should be opt-in.");

            vm.SelectedSearchParameter = "Node: Class";
            vm.ParameterSearchQuery = "Implies";
            vm.ExecuteParameterSearchCommand.Execute(null);
            TestHarness.Assert(!vm.HasSearchMiss, "Class search should find the derived relation class.");
            TestHarness.AssertEqual("Implies", vm.Inspector.Class, "Inspector should expose the derived Class.");

            vm.ResetViewSettingsCommand.Execute(null);
            TestHarness.Assert(!vm.ShowLayoutOverlay, "Reset View Settings should hide the layout overlay.");
        }

        private static void StagedContainmentLinksTest()
        {
            var engine = new MockCoreEngineService();
            Guid sentenceNodeId = Guid.Parse("22222222-2222-2222-2222-222222222222");
            Guid wordNodeId = Guid.Parse("11111111-1111-1111-1111-111111111111");
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                sentenceNodeId,
                wordNodeId,
                "ContainsWord",
                0.0,
                SourceLabel: "Node2",
                TargetLabel: "Node1",
                Label: "Visual-only staged containment",
                Origin: "StagedContainment",
                IsVisualOnly: true));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                wordNodeId,
                sentenceNodeId,
                "ContainsSymbol",
                0.0,
                SourceLabel: "Node1",
                TargetLabel: "Node2",
                Label: "Visual-only staged containment",
                Origin: "StagedContainment",
                IsVisualOnly: true));

            var vm = CreateLegacyVisualizerViewModel(
                engine,
                new MockDialogService(),
                new ImmediateDispatcherService());

            TestHarness.Assert(!vm.ShowStagedContainmentLinks, "Staged containment links should default to off.");
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(1, vm.VisibleLinks.Count, "Visual-only links should be hidden by default.");
            TestHarness.AssertEqual(1, vm.TotalGraphLinks, "Visual-only links must not change trusted graph totals.");

            vm.SelectedSearchParameter = "Link: Origin";
            vm.ParameterSearchQuery = "StagedContainment";
            vm.ExecuteParameterSearchCommand.Execute(null);
            TestHarness.Assert(vm.HasSearchMiss, "Hidden visual-only links should be excluded from parameter search.");

            vm.ShowStagedContainmentLinks = true;
            TestHarness.AssertEqual(3, vm.VisibleLinks.Count, "Opting in should display both staged containment links.");
            vm.ExecuteParameterSearchCommand.Execute(null);
            TestHarness.AssertEqual(2, vm.ParameterSearchResults.Count, "Visible visual-only links should be searchable.");
            TestHarness.Assert(vm.Inspector.SelectedLink?.IsVisualOnly == true, "Search should select a visual-only link.");

            vm.ShowStagedContainmentLinks = false;
            TestHarness.AssertEqual(1, vm.VisibleLinks.Count, "Turning the option off should hide visual-only links.");
            TestHarness.Assert(!vm.Inspector.HasSelection, "Turning the option off should clear a hidden link selection.");
            TestHarness.Assert(vm.SelectedSearchMatch is null, "Turning the option off should clear the selected hidden search match.");
            TestHarness.AssertEqual(0, vm.ParameterSearchResults.Count, "Turning the option off should remove hidden search results.");

            vm.ShowStagedContainmentLinks = true;
            vm.ResetViewSettingsCommand.Execute(null);
            TestHarness.Assert(!vm.ShowStagedContainmentLinks, "Reset View Settings should restore staged containment links to off.");
            TestHarness.AssertEqual(1, vm.VisibleLinks.Count, "Reset View Settings should hide visual-only links.");
            TestHarness.AssertEqual(1, vm.TotalGraphLinks, "Toggling visual-only links must not change trusted graph totals.");
        }

        private static void ViewSettingsSlidersTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = CreateLegacyVisualizerViewModel(engine, dialog, dispatcher);

            vm.MovementSpeed = 2.5;
            vm.RotationSpeed = 1.8;
            vm.MeshScale = 3.2;
            vm.MinWeightThreshold = 0.65;
            TestHarness.AssertEqual(2.5, vm.MovementSpeed, "MovementSpeed should update.");
            TestHarness.AssertEqual(1.8, vm.RotationSpeed, "RotationSpeed should update.");
            TestHarness.AssertEqual(3.2, vm.MeshScale, "MeshScale should update.");
            TestHarness.AssertEqual(0.65, vm.MinWeightThreshold, "MinWeightThreshold should update.");

            // Clamp check
            vm.MeshScale = 99.0;
            TestHarness.AssertEqual(5.0, vm.MeshScale, "MeshScale should clamp to 5.0.");
            vm.MovementSpeed = -2.0;
            TestHarness.AssertEqual(0.1, vm.MovementSpeed, "MovementSpeed should clamp to 0.1.");
            vm.MinWeightThreshold = 2.0;
            TestHarness.AssertEqual(1.0, vm.MinWeightThreshold, "MinWeightThreshold should clamp to 1.0.");

            vm.ResetViewSettingsCommand.Execute(null);
            TestHarness.AssertEqual(1.0, vm.MovementSpeed, "Reset should restore MovementSpeed = 1.0.");
            TestHarness.AssertEqual(1.0, vm.RotationSpeed, "Reset should restore RotationSpeed = 1.0.");
            TestHarness.AssertEqual(1.0, vm.MeshScale, "Reset should restore MeshScale = 1.0.");
            TestHarness.AssertEqual(0.0, vm.MinWeightThreshold, "Reset should restore MinWeightThreshold = 0.0.");
        }

        private static void MinWeightThresholdTest()
        {
            var engine = new MockCoreEngineService();
            Guid source = engine.MockSnapshotNodes[0].Id;
            Guid target = engine.MockSnapshotNodes[1].Id;
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                source, target, "Custom", 0.3, Guid.NewGuid(), "Node1", "Node2", "weak", "Reasoning"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                source, target, "Custom", 0.8, Guid.NewGuid(), "Node1", "Node2", "strong", "Reasoning"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                source, target, "ContainsWord", 0.0, Guid.NewGuid(), "Node1", "Node2", null, "Structural"));
            engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                source, target, "ContainsWord", 0.0, Guid.NewGuid(), "Node1", "Node2", "staged", "StagedContainment", IsVisualOnly: true));

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(4, vm.TotalGraphLinks,
                "Trusted graph link totals should exclude only the visual-only staged link.");
            TestHarness.AssertEqual(4, vm.VisibleLinks.Count,
                "With a zero threshold, all trusted links should remain visible.");

            vm.MinWeightThreshold = 0.5;
            TestHarness.AssertEqual(3, vm.VisibleLinks.Count,
                "Threshold should remove the weak reasoning edge but preserve structural edges.");
            TestHarness.Assert(vm.VisibleLinks.Any(link => link.Label == "strong") &&
                               vm.VisibleLinks.Any(link => link.Origin == "Structural"),
                "Strong semantic and structural links should remain visible.");

            vm.MinWeightThreshold = 0.95;
            TestHarness.AssertEqual(1, vm.VisibleLinks.Count,
                "A high threshold should keep only the structural link among trusted links.");
            TestHarness.AssertEqual(4, vm.TotalGraphLinks,
                "Changing the display threshold must not mutate trusted graph totals.");

            vm.ShowStagedContainmentLinks = true;
            TestHarness.AssertEqual(2, vm.VisibleLinks.Count,
                "The staged-containment toggle should remain independent of the weight threshold.");
            vm.MinWeightThreshold = double.NaN;
            TestHarness.AssertEqual(0.0, vm.MinWeightThreshold,
                "A non-finite slider input should return to the safe zero threshold.");
            TestHarness.AssertEqual(5, vm.VisibleLinks.Count,
                "Resetting the threshold should restore weak and staged visible links without changing the graph.");

            vm.MinWeightThreshold = 2.0;
            TestHarness.AssertEqual(1.0, vm.MinWeightThreshold, "Threshold input should clamp to the [0, 1] range.");
            vm.ResetViewSettingsCommand.Execute(null);
            TestHarness.AssertEqual(0.0, vm.MinWeightThreshold, "Reset View Settings should clear the threshold.");
        }

        private static void TopKSimilarityProjectionTest()
        {
            var engine = new MockCoreEngineService { IsModelLoaded = true };
            Guid focusWordId = Guid.NewGuid();
            Guid existingNeighborWordId = Guid.NewGuid();
            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                Guid.Parse("66666666-6666-6666-6666-666666666666"), "token 10: a", "Word", 2, 0, 0, 1, 1,
                100, 160, 220, focusWordId, true, "None", 0, "Model token", PartOfSpeech: "Model", ModelTokenId: 10));
            engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                Guid.Parse("77777777-7777-7777-7777-777777777777"), "token 11: ab", "Word", 4, 0, 0, 1, 1,
                100, 160, 220, existingNeighborWordId, true, "None", 0, "Model token", PartOfSpeech: "Model", ModelTokenId: 11));

            int requestedTokenId = -1;
            int requestedTopK = -1;
            double requestedMinimumCosine = -1;
            Guid missingNeighborWordId = Guid.NewGuid();
            engine.OnGetLoadedModelTokenSimilarities = (tokenId, topK, minimumCosine, _) =>
            {
                requestedTokenId = tokenId;
                requestedTopK = topK;
                requestedMinimumCosine = minimumCosine;
                return Task.FromResult<IReadOnlyList<VisualizerTokenSimilarityDto>>(new[]
                {
                    new VisualizerTokenSimilarityDto(10, focusWordId, "a", "a", 1.0f),
                    new VisualizerTokenSimilarityDto(11, existingNeighborWordId, "ab", "ab", 0.91f),
                    new VisualizerTokenSimilarityDto(12, missingNeighborWordId, "abc", "abc", 0.84f)
                });
            };

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            vm.ViewMode = vm.AvailableViewModes.Single(mode => mode.StartsWith("Mode 3", StringComparison.Ordinal));
            vm.TopKNeighbors = 2;
            vm.MinWeightThreshold = 0.8;
            vm.Inspector.SelectedNode = vm.VisibleNodes.Single(node => node.ModelTokenId == 10);
            TestHarness.Assert(vm.ProjectTokenSimilaritiesCommand.CanExecute(null),
                "Selecting a Model token in a similarity-capable mode should enable projection.");

            vm.ProjectTokenSimilaritiesCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(10, requestedTokenId, "Projection should query the selected token ID.");
            TestHarness.AssertEqual(3, requestedTopK,
                "The query token is included by the inspector, so projection asks for TopK plus one then removes self.");
            TestHarness.AssertEqual(0.8, requestedMinimumCosine, "The minimum-weight slider should set the cosine cutoff.");
            TestHarness.AssertEqual(3, vm.VisibleNodes.Count,
                "Projection should keep two snapshot Model words and materialize the missing neighbor as a virtual token.");
            TestHarness.AssertEqual(2, vm.VisibleLinks.Count,
                "The projection should display one link per non-self top-K neighbor.");
            TestHarness.Assert(vm.VisibleLinks.All(link => link.Label!.StartsWith("embedding_similarity:", StringComparison.Ordinal)),
                "Similarity edges should be visibly identified as virtual projections.");
            TestHarness.Assert(vm.VisibleNodes.Single(node => node.ModelTokenId == 12).IsVirtual,
                "Neighbors absent from the capped graph snapshot should be shown as virtual nodes.");

            vm.MinWeightThreshold = 0.9;
            TestHarness.AssertEqual(1, vm.VisibleLinks.Count,
                "Raising the threshold should immediately hide the weaker projected edge.");
            TestHarness.AssertEqual(4, vm.TotalGraphNodes,
                "Projected nodes must not change the stored graph node total.");
            TestHarness.AssertEqual(1, vm.TotalGraphLinks,
                "Projected similarity links must not change the stored graph link total.");
        }

        private static void ClusterTopKSimilarityProjectionTest()
        {
            static Guid TokenWordGuid(int tokenId) =>
                Guid.Parse($"00000000-0000-0000-0000-{tokenId:D12}");

            var engine = new MockCoreEngineService();
            engine.IsModelLoaded = true;
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            for (int index = 0; index < 10; index++)
            {
                int tokenId = 100 + index;
                engine.MockSnapshotNodes.Add(new VisualizerNodeDto(
                    TokenWordGuid(tokenId),
                    $"model-token-{tokenId}",
                    "Word",
                    index * 2.0,
                    0.0,
                    0.0,
                    1.0,
                    0.9,
                    100,
                    170,
                    220,
                    TokenWordGuid(tokenId),
                    true,
                    "None",
                    0.9,
                    "Synthetic Model token",
                    LayoutBucketKey: index < 4 ? "Word:trusted" : "Sentence:untrusted",
                    PartOfSpeech: "Model",
                    ModelTokenId: tokenId));
            }

            var requestedTokens = new List<(int TokenId, int TopK, double Threshold)>();
            engine.OnGetLoadedModelTokenSimilarities = (tokenId, topK, threshold, _) =>
            {
                requestedTokens.Add((tokenId, topK, threshold));
                return Task.FromResult<IReadOnlyList<VisualizerTokenSimilarityDto>>(new[]
                {
                    new VisualizerTokenSimilarityDto(tokenId, TokenWordGuid(tokenId), "q", "q", 1.0f),
                    new VisualizerTokenSimilarityDto(5_000, TokenWordGuid(5_000), "n", "shared-neighbor", 0.95f),
                    new VisualizerTokenSimilarityDto(2_000 + tokenId, TokenWordGuid(2_000 + tokenId), "w", "weak", 0.6f)
                });
            };

            var vm = CreateLegacyVisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            vm.ViewMode = vm.AvailableViewModes.Single(mode => mode.StartsWith("Mode 3", StringComparison.Ordinal));
            vm.TopKNeighbors = 2;
            vm.MinWeightThreshold = 0.8;
            TestHarness.Assert(vm.ProjectClusterSimilaritiesCommand.CanExecute(null),
                "A loaded model and a similarity-capable view should enable bounded cluster projection.");

            vm.ProjectClusterSimilaritiesCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(8, requestedTokens.Count,
                "Cluster-wide work should query no more than the eight-seed safety budget.");
            TestHarness.Assert(requestedTokens.Select(item => item.TokenId).SequenceEqual(Enumerable.Range(100, 8)),
                "Seed selection should be deterministic by loaded Model token ID.");
            TestHarness.Assert(requestedTokens.All(item => item.TopK == 3 && Math.Abs(item.Threshold - 0.8) < 1e-12),
                "Each seed request should ask for Top-K plus self and forward the current cosine threshold.");
            TestHarness.AssertEqual(19, vm.VisibleNodes.Count,
                "Eight seed projections should reuse ten loaded Model words and share one virtual neighbor across their results.");
            TestHarness.AssertEqual(1, vm.VisibleNodes.Count(node => node.ModelTokenId == 5_000),
                "A common neighbor returned for multiple seeds should materialize only one virtual node.");
            TestHarness.AssertEqual(8, vm.VisibleLinks.Count,
                "The confidence filter should retain one strong link per seed and hide weaker projected links.");
            TestHarness.Assert(vm.VisibleLinks.All(link => link.Label!.StartsWith("embedding_similarity:", StringComparison.Ordinal)),
                "Cluster projection should expose only its virtual cosine links in token mode.");
            TestHarness.AssertEqual(10, vm.TotalGraphNodes,
                "Cluster-wide virtual nodes must not change stored graph totals.");
            TestHarness.Assert(vm.ClusterSimilarityProjectionStatus.Contains("8 of at most 8 Model-token seed(s)", StringComparison.Ordinal),
                "The status should disclose the bounded seed count.");

            requestedTokens.Clear();
            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            vm.ProjectClusterSimilaritiesCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(4, requestedTokens.Count,
                "Focusing a primary bucket should project only its visible persisted Model-token seeds.");
            TestHarness.Assert(requestedTokens.All(item => item.TokenId is >= 100 and < 104),
                "No Model token from another primary bucket should be queried while focused.");
            TestHarness.AssertEqual(4, vm.VisibleLinks.Count,
                "Focused cluster projection should be re-bounded to the selected bucket and minimum weight.");
        }

        private static VisualizerNodeDto SphereNode(Guid id, string label, string bucket, string? clusterKey = null) => new(
            id, label, "Word", 0, 0, 0, 1, 0.9,
            100, 150, 200, id, true, "None", 0.8,
            "Sphere-first synthetic node", LayoutBucketKey: bucket, ClusterKey: clusterKey);

        private static void WaitUntil(Func<bool> condition, string message) =>
            WaitUntil(condition, () => message);

        private static void WaitUntil(Func<bool> condition, Func<string> message)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                if (condition()) return;
                Thread.Sleep(5);
            }
            TestHarness.Assert(condition(), message());
        }

        private static void SphereFirstOverviewAndLeafRevealTest()
        {
            var engine = new MockCoreEngineService();
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            for (int i = 0; i < 3; i++)
            {
                engine.MockSnapshotNodes.Add(SphereNode(Guid.NewGuid(), $"leaf-{i}", "Word:trusted"));
            }
            for (int i = 0; i < 2; i++)
            {
                engine.MockSnapshotNodes.Add(SphereNode(Guid.NewGuid(), $"clustered-{i}", "Sentence:untrusted", "gcide:initial:c"));
            }

            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();

            TestHarness.Assert(vm.ShowClusterSpheres, "Sphere-first mode should be on by default.");
            TestHarness.Assert(vm.IsSphereFirstOverview, "Default overview selection should be sphere-first.");
            TestHarness.AssertEqual(0, vm.VisibleNodes.Count, "Sphere-first overview should hide all snapshot nodes.");
            TestHarness.AssertEqual(0, vm.VisibleLinks.Count, "Sphere-first overview should hide all snapshot links.");
            TestHarness.AssertNotNull(vm.Overview, "Refresh should build the sphere-first overview.");
            TestHarness.AssertEqual(5, vm.Overview!.TotalNodeCount, "Overview totals should cover the full presence store.");
            TestHarness.AssertEqual(3, vm.Overview.Buckets.Single(bucket => bucket.BucketKey == "Word:trusted").NodeCount,
                "Overview bucket rows should carry full-store node counts.");
            VisualizerOverviewSubClusterDto subCluster = vm.Overview.Buckets
                .Single(bucket => bucket.BucketKey == "Sentence:untrusted").SubClusters.Single();
            TestHarness.AssertEqual("gcide:initial:c", subCluster.ClusterKey, "Overview should index persisted sub-clusters per bucket.");
            TestHarness.AssertEqual(2, subCluster.NodeCount, "Overview sub-cluster counts should match membership.");
            VisualizerClusterFocusOption sentenceSubCluster = vm.AvailableClusterFocus.Single(option =>
                option.IsSubCluster && option.PersistedClusterKey == "gcide:initial:c");
            TestHarness.AssertEqual(2, sentenceSubCluster.TotalNodeCount,
                "Every sub-cluster should stay reachable in the focus list with its full-store count.");
            TestHarness.Assert(vm.FocusedSphereKey is null, "Overview should have no focused sphere.");

            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            WaitUntil(() => vm.ScopeLoadedNodeCount == 3, "Leaf scope should load the Word bucket nodes on demand.");
            TestHarness.Assert(!vm.IsSphereFirstOverview, "Leaf focus should reveal nodes instead of hiding them behind spheres.");
            TestHarness.AssertEqual(3, vm.VisibleNodes.Count, "Leaf focus should reveal all scoped bucket nodes.");
            TestHarness.AssertEqual("Word:trusted", vm.FocusedSphereKey, "Leaf focus should mark its bucket as the focused sphere.");
            TestHarness.Assert(vm.ScopeStatusText.Contains("Showing 3 of 3 nodes", StringComparison.Ordinal),
                "Leaf status should report Showing N of M from scope totals.");

            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Sentence:untrusted");
            TestHarness.Assert(vm.IsSphereFirstOverview, "A primary bucket with sub-clusters should keep nodes hidden.");
            TestHarness.AssertEqual(0, vm.VisibleNodes.Count, "Primary sphere focus with sub-clusters should hide nodes.");
            TestHarness.AssertEqual("Sentence:untrusted", vm.FocusedSphereKey, "Primary focus should mark its bucket sphere focused.");
            TestHarness.Assert(vm.ClusterFocusStatus.Contains("sub-cluster sphere", StringComparison.Ordinal),
                "Primary focus status should describe the sub-cluster sphere level.");

            vm.SelectedClusterFocus = sentenceSubCluster;
            WaitUntil(() => vm.ScopeLoadedNodeCount == 2, "Sub-cluster leaf scope should load its members on demand.");
            TestHarness.AssertEqual(2, vm.VisibleNodes.Count, "Sub-cluster leaf focus should reveal only its members.");
            TestHarness.Assert(vm.VisibleNodes.All(node => node.ClusterKey == "gcide:initial:c"),
                "Sub-cluster scope should not leak sibling buckets.");
            TestHarness.AssertEqual(sentenceSubCluster.Key, vm.FocusedSphereKey,
                "Sub-cluster focus should mark the sub-cluster sphere focused.");

            vm.ReturnToOverviewCommand.Execute(null);
            TestHarness.Assert(vm.IsSphereFirstOverview, "Returning to overview should restore sphere-first hiding.");
            TestHarness.AssertEqual(0, vm.VisibleNodes.Count, "Overview restore should hide scoped nodes again.");
            TestHarness.Assert(vm.FocusedSphereKey is null, "Overview restore should clear the focused sphere.");
        }

        private static void SphereFirstLeafCeilingLoadMoreTest()
        {
            var engine = new MockCoreEngineService();
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            for (int i = 0; i < 150; i++)
            {
                engine.MockSnapshotNodes.Add(SphereNode(Guid.NewGuid(), $"ceiling-{i}", "Word:trusted"));
            }

            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.LeafNodeCeiling = 100;
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");

            WaitUntil(() => vm.ScopeLoadedNodeCount == 100, "The leaf ceiling should bound the first scope page to 100 nodes.");
            TestHarness.AssertEqual(100, vm.VisibleNodes.Count, "The ceiling page should reveal exactly the ceiling count.");
            TestHarness.AssertEqual(150, vm.ScopeTotalNodeCount, "Scope totals should report the whole leaf size.");
            TestHarness.Assert(vm.IsScopeTruncated, "A ceiling-truncated leaf should report truncation.");
            TestHarness.Assert(vm.ScopeStatusText.Contains("Showing 100 of 150 nodes", StringComparison.Ordinal),
                "Truncated leaf status should report Showing N of M.");
            TestHarness.Assert(vm.LoadMoreLeafCommand.CanExecute(null), "Load more should be enabled while the leaf is truncated.");

            vm.LoadMoreLeafCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(150, vm.ScopeLoadedNodeCount, "Load more should append the next scope page.");
            TestHarness.AssertEqual(150, vm.VisibleNodes.Count, "All leaf nodes should be visible after loading the remainder.");
            TestHarness.Assert(!vm.IsScopeTruncated, "A fully loaded leaf should no longer report truncation.");
            TestHarness.Assert(vm.ScopeStatusText.Contains("Showing 150 of 150 nodes", StringComparison.Ordinal),
                "Completed leaf status should report the full Showing count.");
        }

        private static void SphereFirstSubClusterSphereCapTest()
        {
            var engine = new MockCoreEngineService();
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            for (int i = 0; i < 5; i++)
            {
                engine.MockSnapshotNodes.Add(SphereNode(Guid.NewGuid(), $"big-{i}", "Word:trusted", "zz-big"));
            }
            for (int cluster = 0; cluster < 64; cluster++)
            {
                engine.MockSnapshotNodes.Add(SphereNode(
                    Guid.NewGuid(), $"single-{cluster}", "Word:trusted", $"c{cluster:D2}"));
            }
            engine.MockSnapshotNodes.Add(SphereNode(Guid.NewGuid(), "sentence-outside", "Sentence:untrusted"));

            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();

            TestHarness.AssertEqual(0, vm.VisibleSubClusterSpheres.Count,
                "The root category level should not render any sub-cluster spheres.");
            TestHarness.AssertEqual(65, vm.AvailableClusterFocus.Count(option => option.IsSubCluster),
                "Every sub-cluster should remain in the focus list even beyond the render cap.");
            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            TestHarness.AssertEqual(64, vm.VisibleSubClusterSpheres.Count,
                "A focused category should render at most the 64-sphere cap of child sub-clusters.");
            TestHarness.AssertEqual("zz-big", vm.VisibleSubClusterSpheres[0].ClusterKey,
                "Cap slots should fill by node count descending before key order.");
            TestHarness.Assert(vm.VisibleSubClusterSpheres.Any(sphere => sphere.ClusterKey == "c62"),
                "Singleton sub-clusters should fill remaining slots by ascending key.");
            TestHarness.Assert(!vm.VisibleSubClusterSpheres.Any(sphere =>
                    sphere.ClusterKey is "c63" or "c64"),
                "Sub-clusters past the cap should not render as spheres.");
            TestHarness.Assert(vm.SubClusterSphereStatus.Contains("Showing 64 of 65 sub-cluster spheres", StringComparison.Ordinal),
                "Cap status should report rendered versus total sub-cluster spheres.");
        }

        private static void SphereFirstScopedNeighborRevealTest()
        {
            var engine = new MockCoreEngineService();
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            Guid anchorId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
            engine.MockSnapshotNodes.Add(SphereNode(anchorId, "scoped-anchor", "Word:trusted"));
            var neighborIds = new List<Guid>();
            for (int i = 0; i < 40; i++)
            {
                Guid neighborId = Guid.Parse($"bbbbbbbb-bbbb-bbbb-bbbb-{i:D12}");
                neighborIds.Add(neighborId);
                engine.MockSnapshotNodes.Add(SphereNode(neighborId, $"remote-{i:D2}", "Sentence:untrusted"));
                engine.MockSnapshotLinks.Add(new VisualizerLinkDto(
                    anchorId, neighborId, "Related", (i + 1) / 40.0, Guid.NewGuid(),
                    "scoped-anchor", $"remote-{i:D2}", $"scoped-cross:{i:D2}", "Reasoning"));
            }

            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            WaitUntil(() => vm.ScopeLoadedNodeCount == 1, "Scoped leaf should load only the anchor bucket node.");
            TestHarness.AssertEqual(1, vm.VisibleNodes.Count, "Scoped leaf should start with only its own nodes visible.");

            vm.Inspector.SelectedNode = vm.VisibleNodes.Single(node => node.Id == anchorId);
            WaitUntil(() => vm.VisibleNodes.Count == 33,
                () => $"Inspecting a scoped node should fetch its bounded neighbor hop on demand (visible={vm.VisibleNodes.Count}, status={vm.CrossClusterRevealStatus}).");
            TestHarness.AssertEqual(32, vm.VisibleLinks.Count,
                "Scoped neighbor reveal should add only the bounded incident links.");
            TestHarness.Assert(neighborIds.Skip(8).All(id => vm.VisibleNodes.Any(node => node.Id == id)) &&
                               neighborIds.Take(8).All(id => vm.VisibleNodes.All(node => node.Id != id)),
                "Scoped neighbor fetch should keep the highest-confidence candidates deterministically.");
            TestHarness.Assert(vm.CrossClusterRevealStatus.StartsWith("Hop 1:", StringComparison.Ordinal),
                "Scoped neighbor reveal should report the fetched hop.");
        }

        private static void SphereFirstHierarchyDrillDownTest()
        {
            var engine = new MockCoreEngineService();
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            for (int index = 0; index < 120; index++)
            {
                Guid nodeId = Guid.NewGuid();
                engine.MockSnapshotNodes.Add(
                    SphereNode(nodeId, $"cluster-a-{index}", "Word:trusted", "cluster-a") with
                    {
                        X = 250.0, Y = 250.0, Z = 250.0
                    });
            }
            engine.MockSnapshotNodes.Add(
                SphereNode(Guid.NewGuid(), "cluster-b-1", "Word:trusted", "cluster-b") with
                {
                    X = 250.0, Y = 250.0, Z = 250.0
                });
            engine.MockSnapshotNodes.Add(
                SphereNode(Guid.NewGuid(), "sentence-leaf", "Sentence:untrusted") with
                {
                    X = 250.0, Y = 250.0, Z = 250.0
                });

            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.LeafNodeCeiling = 1;
            vm.RefreshSnapshotCommand.ExecuteOrThrow();

            VisualizerLayoutBucketDto wordBucket = vm.Layout!.Buckets.Single(bucket => bucket.Key == "Word:trusted");
            VisualizerLayoutBucketDto sentenceBucket = vm.Layout.Buckets.Single(bucket => bucket.Key == "Sentence:untrusted");
            TestHarness.Assert(vm.IsHierarchyScene, "Mode 0 should use the hierarchical sphere-first scene.");
            TestHarness.Assert(vm.ShowPrimarySpheres, "The root level should render primary category shells.");
            TestHarness.Assert(vm.ShowClusterArms, "The root level should render axial arms to the centre.");
            TestHarness.AssertEqual(0, vm.VisibleSubClusterSpheres.Count, "Sub-category spheres must stay hidden at the root level.");
            TestHarness.AssertEqual(0, vm.VisibleNodes.Count, "Nodes must stay hidden at the root level.");
            TestHarness.AssertEqual(2, vm.MacroHubBadges.Count, "The root should label every populated category shell.");
            TestHarness.AssertEqual(2, vm.VisiblePrimaryBuckets.Count, "Only populated primary category buckets should render at the root.");
            TestHarness.Assert(!vm.CanGoBack, "Back should be unavailable at the root level.");

            int rootFrame = vm.FrameAllRequestId;
            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            VisualizerSubClusterSphereDto sphereA = vm.VisibleSubClusterSpheres.Single(sphere => sphere.ClusterKey == "cluster-a");
            VisualizerSubClusterSphereDto sphereB = vm.VisibleSubClusterSpheres.Single(sphere => sphere.ClusterKey == "cluster-b");
            TestHarness.Assert(vm.FrameAllRequestId > rootFrame, "Entering a category should reframe the selected contents.");
            TestHarness.Assert(!vm.ShowPrimarySpheres && !vm.ShowClusterArms,
                "Entering a category should hide every root shell and axial arm.");
            TestHarness.AssertEqual(0, vm.VisibleNodes.Count, "A category with sub-categories should hide nodes until a leaf is opened.");
            TestHarness.AssertEqual(2, vm.VisibleSubClusterSpheres.Count, "A focused category should show only its direct sub-category spheres.");
            TestHarness.Assert(vm.VisibleSubClusterSpheres.All(sphere => sphere.ParentBucketKey == "Word:trusted"),
                "Sibling categories and their sub-clusters must be hidden.");
            TestHarness.AssertEqual("cluster-a", vm.VisibleSubClusterSpheres[0].ClusterKey,
                "Sub-category spheres should be ordered by full node count descending.");
            foreach (VisualizerSubClusterSphereDto sphere in vm.VisibleSubClusterSpheres)
            {
                double distance = Math.Sqrt(
                    Math.Pow(sphere.CenterX - wordBucket.CenterX, 2) +
                    Math.Pow(sphere.CenterY - wordBucket.CenterY, 2) +
                    Math.Pow(sphere.CenterZ - wordBucket.CenterZ, 2));
                TestHarness.Assert(distance + sphere.Radius <= wordBucket.Radius + 0.001,
                    "Sub-category spheres should remain inside the selected category volume around its centre.");
            }
            TestHarness.Assert(vm.CanGoBack, "Back should be enabled after entering a category.");

            int categoryFrame = vm.FrameAllRequestId;
            double markerX = sphereA.CenterX;
            double markerY = sphereA.CenterY;
            double markerZ = sphereA.CenterZ;
            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == sphereA.FocusKey);
            WaitUntil(() => vm.ScopeLoadedNodeCount == 100, "Sub-category leaf should load its first scoped page.");
            VisualizerNodeDto firstLeafNode = vm.VisibleNodes[0];
            TestHarness.Assert(vm.FrameAllRequestId > categoryFrame,
                "Opening a leaf should frame it only after its scoped nodes are available.");
            TestHarness.Assert(!vm.ShowPrimarySpheres && !vm.ShowClusterArms,
                "A leaf level must not render parent shells or axial arms.");
            TestHarness.AssertEqual(0, vm.VisibleSubClusterSpheres.Count,
                "Selecting a sub-category should hide its shell and every sibling sub-category sphere.");
            TestHarness.Assert(firstLeafNode.ClusterKey == "cluster-a",
                "Only the selected sub-category's members should be visible.");
            double localDistance = Math.Sqrt(
                Math.Pow(firstLeafNode.X - markerX, 2) +
                Math.Pow(firstLeafNode.Y - markerY, 2) +
                Math.Pow(firstLeafNode.Z - markerZ, 2));
            TestHarness.Assert(localDistance < 30.0,
                "Leaf nodes should be expanded around the selected sphere centre instead of using parent-bucket coordinates.");
            TestHarness.Assert(firstLeafNode.X != 250.0 || firstLeafNode.Y != 250.0 || firstLeafNode.Z != 250.0,
                "Leaf display coordinates must replace the persisted parent-bucket positions.");

            vm.LoadMoreLeafCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(120, vm.VisibleNodes.Count, "Load more should append the remaining leaf page.");
            VisualizerNodeDto firstAfterPaging = vm.VisibleNodes.Single(node => node.Id == firstLeafNode.Id);
            TestHarness.AssertEqual(firstLeafNode.X, firstAfterPaging.X,
                "Loading another page must not move already-visible leaf nodes.");
            TestHarness.AssertEqual(firstLeafNode.Y, firstAfterPaging.Y, "Paged leaf positions should remain stable on Y.");
            TestHarness.AssertEqual(firstLeafNode.Z, firstAfterPaging.Z, "Paged leaf positions should remain stable on Z.");

            vm.GoBackCommand.Execute(null);
            TestHarness.AssertEqual(0, vm.VisibleNodes.Count, "Back from a sub-category leaf should hide its nodes.");
            TestHarness.AssertEqual(2, vm.VisibleSubClusterSpheres.Count,
                "Back from a sub-category leaf should restore all sibling sub-category spheres.");
            vm.GoBackCommand.Execute(null);
            TestHarness.Assert(vm.ShowPrimarySpheres && vm.ShowClusterArms,
                "Back from a category should restore root category shells and axial arms.");
            TestHarness.AssertEqual(0, vm.VisibleSubClusterSpheres.Count,
                "Back at the root should remove all sub-category spheres.");
            TestHarness.Assert(!vm.CanGoBack, "Back should disable again at the root.");

            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Sentence:untrusted");
            WaitUntil(() => vm.ScopeLoadedNodeCount == 1, "A leaf category without sub-clusters should load its nodes directly.");
            VisualizerNodeDto directLeaf = vm.VisibleNodes.Single();
            TestHarness.Assert(!vm.ShowPrimarySpheres && vm.VisibleSubClusterSpheres.Count == 0,
                "A leaf category should hide every shell while its nodes are shown.");
            TestHarness.Assert(Math.Sqrt(
                    Math.Pow(directLeaf.X - sentenceBucket.CenterX, 2) +
                    Math.Pow(directLeaf.Y - sentenceBucket.CenterY, 2) +
                    Math.Pow(directLeaf.Z - sentenceBucket.CenterZ, 2)) < 12.0,
                "Direct leaf nodes should expand around the category centre.");

            int beforeModeFrame = vm.FrameAllRequestId;
            vm.ViewMode = vm.AvailableViewModes.Single(mode => mode.StartsWith("Mode 2", StringComparison.Ordinal));
            TestHarness.Assert(vm.SelectedClusterFocus.IsOverview, "Changing view mode should clear the drill-down stack.");
            TestHarness.Assert(vm.FrameAllRequestId > beforeModeFrame, "Changing view mode should frame the new mode's full scene.");
            TestHarness.Assert(!vm.IsHierarchyScene && !vm.ShowSceneClusterSpheres,
                "Tensor mode must not render stale hierarchy spheres.");
            TestHarness.Assert(!vm.ShowPrimarySpheres && !vm.ShowClusterArms,
                "Tensor mode must not render root shells or arms.");
        }

        private static void SphereFirstStaleScopeCancellationTest()
        {
            var engine = new MockCoreEngineService();
            engine.MockSnapshotNodes.Clear();
            engine.MockSnapshotLinks.Clear();
            engine.MockSnapshotNodes.Add(SphereNode(Guid.NewGuid(), "stale-leaf", "Word:trusted"));
            bool observedCancellation = false;
            engine.OnGetVisualizerScope = async (_, cancellationToken) =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    observedCancellation = true;
                    throw;
                }
                return new VisualizerScopeDto(
                    Array.Empty<VisualizerNodeDto>(), Array.Empty<VisualizerLinkDto>(), 0, 0, false, "Word:trusted", null);
            };

            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            vm.SelectedClusterFocus = vm.AvailableClusterFocus.Single(option => option.Key == "Word:trusted");
            vm.ReturnToOverviewCommand.Execute(null);

            WaitUntil(() => observedCancellation, "Changing focus should cancel the stale scope load token.");
            TestHarness.Assert(vm.IsSphereFirstOverview, "Returning to overview should restore sphere-first hiding after cancellation.");
            TestHarness.AssertEqual(0, vm.ScopeLoadedNodeCount, "A cancelled stale scope should not apply its page.");
            TestHarness.AssertEqual(0, vm.VisibleNodes.Count, "Overview after cancellation should show no scoped nodes.");
        }
    }
}
