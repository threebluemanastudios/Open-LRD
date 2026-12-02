using System;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Tests.Mocks;
using OPEN_LRD.Desktop.ViewModels.Visualizer;

namespace OPEN_LRD.Desktop.Tests
{
    public static class VisualizerViewModelTests
    {
        public static void RunAll()
        {
            TestHarness.Run("VisualizerViewModel loads snapshot and populates collections", LoadSnapshotTest);
            TestHarness.Run("VisualizerViewModel filters nodes by search text, kind, and trust", VisibilityFilterTest);
            TestHarness.Run("VisualizerViewModel parameter search finds Nodes by ID, TargetID, Label, Kind, and TrustState", NodeParameterSearchTest);
            TestHarness.Run("VisualizerViewModel parameter search finds Links by AssertionID, Relation, Label, Origin, and Author", LinkParameterSearchTest);
            TestHarness.Run("VisualizerViewModel parameter search provides explicit feedback when Node or Link is not found", ParameterSearchNotFoundFeedbackTest);
            TestHarness.Run("VisualizerViewModel View Settings manages MovementSpeed, RotationSpeed, and MeshScale sliders", ViewSettingsSlidersTest);
            TestHarness.Run("VisualizerViewModel searches by Class and resets the opt-in layout overlay", ClassSearchAndLayoutOverlayTest);
            TestHarness.Run("VisualizerViewModel gates visual-only staged containment links", StagedContainmentLinksTest);
        }

        private static void LoadSnapshotTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new VisualizerViewModel(engine, dialog, dispatcher);

            TestHarness.AssertEqual(0, vm.VisibleNodes.Count, "Initially 0 visible nodes.");

            vm.RefreshSnapshotCommand.ExecuteAsync().GetAwaiter().GetResult();

            TestHarness.AssertEqual(2, vm.VisibleNodes.Count, "Snapshot should populate 2 nodes.");
            TestHarness.AssertEqual(1, vm.VisibleLinks.Count, "Snapshot should populate 1 link.");
            TestHarness.AssertEqual(2, vm.TotalGraphNodes, "TotalGraphNodes should be 2.");
            TestHarness.AssertNotNull(vm.Layout, "Snapshot should expose virtual layout geometry.");
            TestHarness.AssertEqual("Word:trusted", vm.VisibleNodes[0].LayoutBucketKey, "Nodes should retain their layout bucket assignment.");
        }

        private static void VisibilityFilterTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new VisualizerViewModel(engine, dialog, dispatcher);
            vm.RefreshSnapshotCommand.ExecuteAsync().GetAwaiter().GetResult();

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

        private static void NodeParameterSearchTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new VisualizerViewModel(engine, dialog, dispatcher);
            vm.RefreshSnapshotCommand.ExecuteAsync().GetAwaiter().GetResult();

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

            var vm = new VisualizerViewModel(engine, dialog, dispatcher);
            vm.RefreshSnapshotCommand.ExecuteAsync().GetAwaiter().GetResult();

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

            var vm = new VisualizerViewModel(engine, dialog, dispatcher);
            vm.RefreshSnapshotCommand.ExecuteAsync().GetAwaiter().GetResult();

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
            var vm = new VisualizerViewModel(
                new MockCoreEngineService(),
                new MockDialogService(),
                new ImmediateDispatcherService());
            vm.RefreshSnapshotCommand.ExecuteAsync().GetAwaiter().GetResult();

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

            var vm = new VisualizerViewModel(
                engine,
                new MockDialogService(),
                new ImmediateDispatcherService());

            TestHarness.Assert(!vm.ShowStagedContainmentLinks, "Staged containment links should default to off.");
            vm.RefreshSnapshotCommand.ExecuteAsync().GetAwaiter().GetResult();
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

            var vm = new VisualizerViewModel(engine, dialog, dispatcher);

            vm.MovementSpeed = 2.5;
            vm.RotationSpeed = 1.8;
            vm.MeshScale = 3.2;
            TestHarness.AssertEqual(2.5, vm.MovementSpeed, "MovementSpeed should update.");
            TestHarness.AssertEqual(1.8, vm.RotationSpeed, "RotationSpeed should update.");
            TestHarness.AssertEqual(3.2, vm.MeshScale, "MeshScale should update.");

            // Clamp check
            vm.MeshScale = 99.0;
            TestHarness.AssertEqual(5.0, vm.MeshScale, "MeshScale should clamp to 5.0.");
            vm.MovementSpeed = -2.0;
            TestHarness.AssertEqual(0.1, vm.MovementSpeed, "MovementSpeed should clamp to 0.1.");

            vm.ResetViewSettingsCommand.Execute(null);
            TestHarness.AssertEqual(1.0, vm.MovementSpeed, "Reset should restore MovementSpeed = 1.0.");
            TestHarness.AssertEqual(1.0, vm.RotationSpeed, "Reset should restore RotationSpeed = 1.0.");
            TestHarness.AssertEqual(1.0, vm.MeshScale, "Reset should restore MeshScale = 1.0.");
        }
    }
}
