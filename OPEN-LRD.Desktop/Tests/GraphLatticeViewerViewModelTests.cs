using System;
using System.Collections.Generic;
using System.IO;
using OPEN_LRD.Desktop.Tests.Mocks;
using OPEN_LRD.Desktop.ViewModels.Visualizer;
using OPEN_LRD.PhysicsSim;
using OPEN_LRD.PhysicsSim.Headless;
using OPEN_LRD.PhysicsSim.Output;

namespace OPEN_LRD.Desktop.Tests
{
    public static class GraphLatticeViewerViewModelTests
    {
        public static void RunAll()
        {
            TestHarness.Run("GraphLatticeViewerViewModel loads replay, scrubs, plays, and probes nodes", LoadScrubPlayProbeTest);
            TestHarness.Run("GraphLatticeViewerViewModel switches embeddings and clamps view settings", EmbeddingAndSettingsTest);
            TestHarness.Run("GraphLatticeViewerViewModel reports replay load failures without throwing", LoadFailureTest);
            TestHarness.Run("GraphLatticeViewerViewModel shows per-frame emergence overlay from sidecar files", EmergenceOverlayTest);
        }

        private static string WriteReplay(out int frameCount)
        {
            string dir = Path.Combine(Path.GetTempPath(), "openlrd-gl-view-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            GraphLatticeSystem system = new GraphLatticeSystem(GraphLatticeTopology.Chain(4), 2, new LinearWaveLaw(0.5),
                new StaticCostLaw(1.2), new GraphLatticeOptions { CMin = 0.1, CMax = 10.0 });
            system.SetNodeState(0, new VecN(0.6, 0.1));
            system.SetNodeState(1, new VecN(0.2, 0.3));
            system.SetNodeState(2, new VecN(-0.1, 0.2));
            system.SetNodeState(3, new VecN(-0.4, -0.1));
            List<GraphLatticeSnapshot> snapshots = new List<GraphLatticeSnapshot> { system.CreateSnapshot(7) };
            for (int i = 0; i < 3; i++)
            {
                system.Step(0.05);
                snapshots.Add(system.CreateSnapshot(7));
            }
            string path = Path.Combine(dir, "replay.snapshots.bin");
            GraphLatticeSnapshotFile.Write(path, snapshots);
            frameCount = snapshots.Count;
            return path;
        }

        private static void LoadScrubPlayProbeTest()
        {
            string path = WriteReplay(out int frameCount);
            try
            {
                MockDialogService dialog = new MockDialogService { OpenFileDialogResult = path };
                GraphLatticeViewerViewModel vm = new GraphLatticeViewerViewModel(dialog);
                TestHarness.Assert(!vm.HasSnapshots, "No snapshots before load.");
                TestHarness.Assert(!vm.PlayPauseCommand.CanExecute(null), "Playback disabled before load.");
                TestHarness.AssertEqual(0, vm.SnapshotCount, "Initial snapshot count zero.");
                TestHarness.AssertNull(vm.CurrentSnapshot, "No current snapshot initially.");
                TestHarness.AssertNull(vm.Embedding, "No embedding initially.");

                vm.OpenReplayCommand.Execute(null);
                TestHarness.Assert(vm.HasSnapshots, "Snapshots load through the open command.");
                TestHarness.AssertEqual(frameCount, vm.SnapshotCount, "All replay frames loaded.");
                TestHarness.AssertNotNull(vm.CurrentSnapshot, "First snapshot selected.");
                TestHarness.AssertEqual(0L, vm.CurrentSnapshot!.Tick, "First snapshot at tick 0.");
                TestHarness.AssertNotNull(vm.Embedding, "Embedding created for first snapshot.");
                TestHarness.AssertEqual(0, vm.CurrentIndex, "Current index starts at zero.");
                TestHarness.Assert(vm.PlayPauseCommand.CanExecute(null), "Playback enabled after load.");
                TestHarness.Assert(vm.FrameStatusText.Contains("Frame 1 / 4", StringComparison.Ordinal), "Frame status text updated.");
                TestHarness.Assert(vm.StatusMessage.Contains("Loaded", StringComparison.Ordinal), "Load status message.");

                vm.StepForwardCommand.Execute(null);
                TestHarness.AssertEqual(1, vm.CurrentIndex, "Step forward increments index.");
                TestHarness.AssertEqual(1L, vm.CurrentSnapshot!.Tick, "Step forward updates snapshot.");
                vm.StepBackwardCommand.Execute(null);
                TestHarness.AssertEqual(0, vm.CurrentIndex, "Step backward decrements index.");
                vm.ScrubPosition = 2.0;
                TestHarness.AssertEqual(2, vm.CurrentIndex, "Scrub position selects frame.");
                TestHarness.AssertEqual(2L, vm.CurrentSnapshot!.Tick, "Scrub updates current snapshot.");
                vm.LastFrameCommand.Execute(null);
                TestHarness.AssertEqual(frameCount - 1, vm.CurrentIndex, "Last frame command.");
                vm.FirstFrameCommand.Execute(null);
                TestHarness.AssertEqual(0, vm.CurrentIndex, "First frame command.");
                vm.PlayPauseCommand.Execute(null);
                TestHarness.Assert(vm.IsPlaying && vm.PlayPauseLabel == "Pause", "Play toggles playback state.");
                vm.AdvancePlaybackFrame();
                TestHarness.AssertEqual(1, vm.CurrentIndex, "Playback advances one frame.");
                vm.ScrubPosition = frameCount - 1;
                vm.AdvancePlaybackFrame();
                TestHarness.AssertEqual(0, vm.CurrentIndex, "Playback wraps at the end.");
                vm.PlayPauseCommand.Execute(null);
                TestHarness.Assert(!vm.IsPlaying && vm.PlayPauseLabel == "Play", "Pause toggles playback off.");
                int before = vm.CurrentIndex;
                vm.AdvancePlaybackFrame();
                TestHarness.AssertEqual(before, vm.CurrentIndex, "Paused playback does not advance.");

                vm.SelectNodeCommand.Execute(1);
                TestHarness.AssertEqual(1, vm.SelectedNodeIndex, "Node probe selects index.");
                TestHarness.Assert(vm.SelectedNodeDetails.Contains("Node 1", StringComparison.Ordinal) &&
                    vm.SelectedNodeDetails.Contains("Saturation S", StringComparison.Ordinal) &&
                    vm.SelectedNodeDetails.Contains("Dominant component", StringComparison.Ordinal) &&
                    vm.SelectedNodeDetails.Contains("Vector = [", StringComparison.Ordinal) &&
                    vm.SelectedNodeDetails.Contains("edge #", StringComparison.Ordinal) &&
                    vm.SelectedNodeDetails.Contains("cost ", StringComparison.Ordinal) &&
                    vm.SelectedNodeDetails.Contains("flux [", StringComparison.Ordinal),
                    "Node probe text includes vector, saturation, dominant component, and incident edge costs/flux.");
                vm.SelectNodeCommand.Execute(99);
                TestHarness.AssertEqual(-1, vm.SelectedNodeIndex, "Invalid node clears probe selection.");
                TestHarness.Assert(vm.SelectedNodeDetails.Contains("No node selected", StringComparison.Ordinal), "Cleared probe text.");
                vm.Dispose();
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
            }
        }

        private static void EmbeddingAndSettingsTest()
        {
            string path = WriteReplay(out _);
            try
            {
                GraphLatticeViewerViewModel vm = new GraphLatticeViewerViewModel(new MockDialogService());
                TestHarness.Assert(vm.TryLoadReplay(path), "Replay loads directly.");
                TestHarness.AssertEqual(1, vm.EmbeddingModeOptions.Count - 1, "Two embedding modes available.");
                TestHarness.AssertEqual(GraphLatticeEmbeddingMode.Fixed, vm.Embedding!.Mode, "Default embedding is fixed.");
                GraphLatticeCostEmbedding initial = vm.Embedding;
                vm.SelectedEmbeddingMode = "Routing-cost springs";
                TestHarness.AssertEqual(GraphLatticeEmbeddingMode.RoutingCostSprings, vm.Embedding!.Mode, "Embedding mode switches.");
                TestHarness.Assert(!ReferenceEquals(initial, vm.Embedding), "Mode switch rebuilds embedding.");
                vm.StepForwardCommand.Execute(null);
                TestHarness.Assert(vm.Embedding.UpdateCount > 0, "Spring embedding warm-updates on frame advance.");
                vm.ResetEmbeddingCommand.Execute(null);
                TestHarness.Assert(vm.StatusMessage.Contains("Embedding reset", StringComparison.Ordinal), "Reset embedding status.");

                vm.FramesPerSecond = 100;
                TestHarness.AssertEqual(60.0, vm.FramesPerSecond, "Playback rate clamps to 60.");
                vm.FramesPerSecond = 0;
                TestHarness.AssertEqual(1.0, vm.FramesPerSecond, "Playback rate clamps to 1.");
                vm.MinSaturation = 2.0;
                TestHarness.AssertEqual(1.0, vm.MinSaturation, "S_min clamps to 1.");
                vm.MinSaturation = -1.0;
                TestHarness.AssertEqual(0.0, vm.MinSaturation, "S_min clamps to 0.");
                vm.TopFluxFraction = 3.0;
                TestHarness.AssertEqual(1.0, vm.TopFluxFraction, "Top flux fraction clamps to 1.");
                vm.TopFluxFraction = -2.0;
                TestHarness.AssertEqual(0.0, vm.TopFluxFraction, "Top flux fraction clamps to 0.");

                vm.SelectedEmbeddingMode = "Fixed projection";
                TestHarness.AssertEqual(GraphLatticeEmbeddingMode.Fixed, vm.Embedding!.Mode, "Mode switches back to fixed.");

                TestHarness.AssertEqual(2, vm.ComponentFilters.Count, "Component filters match snapshot dimension.");
                TestHarness.AssertEqual(3UL, vm.ComponentMask, "Initial component mask enables both components.");
                vm.SoloComponentCommand.Execute(1);
                TestHarness.AssertEqual(2UL, vm.ComponentMask, "Solo component 1 leaves only bit 1 enabled.");
                TestHarness.Assert(!vm.ComponentFilters[0].IsEnabled && vm.ComponentFilters[1].IsEnabled, "Solo toggles component checkboxes.");
                vm.ComponentFilters[0].IsEnabled = true;
                TestHarness.AssertEqual(3UL, vm.ComponentMask, "Re-enabling a component updates the mask.");
                vm.ComponentFilters[1].IsEnabled = false;
                TestHarness.AssertEqual(1UL, vm.ComponentMask, "Muting a component clears its mask bit.");
                vm.ShowAllComponentsCommand.Execute(null);
                TestHarness.AssertEqual(3UL, vm.ComponentMask, "Show all restores every component bit.");
                vm.IsSliceView2D = true;
                TestHarness.Assert(vm.IsSliceView2D, "2D slice view toggle.");
                vm.ActiveNodeBudget = 50000;
                TestHarness.AssertEqual(50000, vm.ActiveNodeBudget, "Active node budget accepts value in range.");
                vm.ActiveNodeBudget = 0;
                TestHarness.AssertEqual(1, vm.ActiveNodeBudget, "Active node budget clamps to lower bound.");
                vm.ActiveNodeBudget = 200000;
                TestHarness.AssertEqual(100000, vm.ActiveNodeBudget, "Active node budget clamps to upper bound.");
                vm.Dispose();
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
            }
        }

        private static void EmergenceOverlayTest()
        {
            string path = WriteReplay(out int frameCount);
            try
            {
                string runBase = path.Substring(0, path.Length - ".snapshots.bin".Length);
                List<string> traceColumns = new List<string>
                {
                    "step", "time", "orderParameter", "totalAbsoluteLoad", "activeFraction", "clusterCount",
                    "largestClusterFraction", "centroidX", "centroidY", "centroidZ", "frontSpeed", "frontWidth",
                };
                List<double[]> traceRows = new List<double[]>();
                for (int i = 0; i < frameCount; i++)
                    traceRows.Add(new double[] { i, i * 0.05, 0.1 * i, 1.0 + i, 0.5, 2 + i, 0.25, 0, 0, 0, 0.01 * i, 0.5 });
                SimResultFile.WriteCsv(runBase + ".emergence.csv", new SimResultTable(traceColumns, traceRows));
                File.WriteAllText(runBase + ".meta.json",
                    "{\"module\":\"graphlattice\",\"emergence\":{\"classification\":\"cyclic\",\"traceFile\":\"replay.emergence.csv\"}}");

                GraphLatticeViewerViewModel vm = new GraphLatticeViewerViewModel(new MockDialogService());
                TestHarness.Assert(vm.TryLoadReplay(path), "Replay with sidecars loads.");
                TestHarness.AssertEqual("cyclic", vm.EmergenceClassification, "Classification read from metadata sidecar.");
                TestHarness.Assert(vm.EmergenceStatusText.Contains("emergence: cyclic", StringComparison.Ordinal),
                    "Overlay shows classification: " + vm.EmergenceStatusText);
                TestHarness.Assert(vm.EmergenceStatusText.Contains("clusters 2", StringComparison.Ordinal),
                    "Overlay shows the frame's cluster count: " + vm.EmergenceStatusText);
                vm.ScrubPosition = frameCount - 1;
                TestHarness.Assert(vm.EmergenceStatusText.Contains("clusters " + (2 + frameCount - 1), StringComparison.Ordinal),
                    "Overlay follows the current frame: " + vm.EmergenceStatusText);
                vm.Dispose();

                // Without sidecar files the overlay stays empty and loading still succeeds.
                string plain = WriteReplay(out _);
                try
                {
                    GraphLatticeViewerViewModel vm2 = new GraphLatticeViewerViewModel(new MockDialogService());
                    TestHarness.Assert(vm2.TryLoadReplay(plain), "Replay without sidecars loads.");
                    TestHarness.AssertEqual(string.Empty, vm2.EmergenceClassification, "No classification without sidecar.");
                    TestHarness.AssertEqual(string.Empty, vm2.EmergenceStatusText, "No overlay text without trace.");
                    vm2.Dispose();
                }
                finally
                {
                    Directory.Delete(Path.GetDirectoryName(plain)!, recursive: true);
                }
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
            }
        }

        private static void LoadFailureTest()
        {
            string dir = Path.Combine(Path.GetTempPath(), "openlrd-gl-view-bad-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string badPath = Path.Combine(dir, "bad.snapshots.bin");
                File.WriteAllBytes(badPath, new byte[] { 1, 2, 3, 4 });
                MockDialogService dialog = new MockDialogService();
                GraphLatticeViewerViewModel vm = new GraphLatticeViewerViewModel(dialog);
                TestHarness.Assert(!vm.TryLoadReplay(badPath), "Corrupt replay returns false.");
                TestHarness.AssertEqual(1, dialog.Errors.Count, "Load error shown through dialog service.");
                TestHarness.Assert(vm.StatusMessage.Contains("load failed", StringComparison.OrdinalIgnoreCase), "Failure status message.");
                TestHarness.Assert(!vm.HasSnapshots, "Failed load leaves viewer empty.");
                TestHarness.AssertEqual(-1, vm.CurrentIndex, "Failed load leaves index at its unloaded default.");
                vm.Dispose();
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
