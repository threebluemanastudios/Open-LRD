using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;
using OPEN_LRD.Desktop.Tests.Mocks;
using OPEN_LRD.Desktop.ViewModels.Tools;
using OPEN_LRD.Desktop.ViewModels.Visualizer;
using OPEN_LRD.Desktop.ViewModels.Workbench;
using OPEN_LRD.Desktop.Views;
using OPEN_LRD.Desktop.Views.Controls;
using OPEN_LRD.PhysicsSim;
using OPEN_LRD.PhysicsSim.Output;

namespace OPEN_LRD.Desktop.Tests
{
    internal static class WindowLifecycleTests
    {
        internal static void RunAll()
        {
            TestHarness.Run("WPF Windows render macro hub badges and inter-cluster beams, pick spheres, and animate focus on STA thread", StaWindowAnd3DSceneVerificationTest);
            TestHarness.Run("Graph lattice viewer window renders snapshot sprites and picks nodes on STA thread", StaGraphLatticeViewerWindowTest);
            TestHarness.Run("WPF hierarchy scene shows one level, frames its centre, and picks sub-categories and leaf nodes", StaHierarchySceneRenderingAndPickingTest);
        }

        private static void StaGraphLatticeViewerWindowTest()
        {
            Exception? caught = null;
            int renderedNodes = 0;
            int renderedEdges = 0;
            int pickedNode = -1;
            int expectedNode = -1;
            string tempDirectory = Path.Combine(Path.GetTempPath(), "openlrd-gl-win-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDirectory);
            string replayPath = Path.Combine(tempDirectory, "replay.snapshots.bin");
            try
            {
                GraphLatticeSystem system = new GraphLatticeSystem(GraphLatticeTopology.Chain(4), 2, new LinearWaveLaw(0.5),
                    new StaticCostLaw(1.0), new GraphLatticeOptions { CMin = 0.1, CMax = 10.0 });
                system.SetNodeState(0, new VecN(0.6, 0.1));
                system.SetNodeState(1, new VecN(0.2, 0.3));
                system.SetNodeState(2, new VecN(-0.1, 0.2));
                system.SetNodeState(3, new VecN(-0.4, -0.1));
                List<GraphLatticeSnapshot> snapshots = new List<GraphLatticeSnapshot> { system.CreateSnapshot(3) };
                system.Step(0.05);
                snapshots.Add(system.CreateSnapshot(3));
                GraphLatticeSnapshotFile.Write(replayPath, snapshots);

                var thread = new Thread(() =>
                {
                    try
                    {
                        if (Application.Current is null)
                        {
                            _ = new App();
                        }
                        var vm = new GraphLatticeViewerViewModel(new MockDialogService());
                        if (!vm.TryLoadReplay(replayPath)) throw new InvalidOperationException("Replay failed to load.");
                        var window = new GraphLatticeViewerWindow(vm);
                        window.Show();
                        PumpDispatcher();
                        var control = FindDescendant<GraphLatticeViewportControl>(window)
                            ?? throw new InvalidOperationException("GraphLatticeViewerWindow did not contain GraphLatticeViewportControl.");
                        if (control.SelectNodeCommand is null) throw new InvalidOperationException("SelectNodeCommand was not bound.");
                        var visual = new DrawingVisual();
                        using (DrawingContext drawingContext = visual.RenderOpen())
                        {
                            control.RenderForTest(drawingContext);
                        }
                        renderedNodes = control.LastRenderedNodeCount;
                        renderedEdges = control.LastRenderedEdgeCount;
                        for (int node = 0; node < 4; node++)
                        {
                            Point? point = control.GetProjectedNodePointForTest(node);
                            if (point is null) continue;
                            expectedNode = node;
                            pickedNode = control.PickNodeForTest(point.Value);
                            break;
                        }
                        window.Close();
                        vm.Dispose();
                        PumpDispatcher();
                    }
                    catch (Exception ex)
                    {
                        caught = ex;
                    }
                });
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                thread.Join();
            }
            finally
            {
                if (Directory.Exists(tempDirectory)) Directory.Delete(tempDirectory, recursive: true);
            }
            if (caught is not null)
            {
                throw new InvalidOperationException($"STA graph-lattice viewer verification threw: {caught.Message}", caught);
            }
            TestHarness.Assert(renderedNodes == 4, $"Viewport should render all 4 active nodes (actual: {renderedNodes}).");
            TestHarness.Assert(renderedEdges > 0, $"Viewport should render top-flux edge filaments (actual: {renderedEdges}).");
            TestHarness.Assert(pickedNode == expectedNode, $"Picking a projected node should return that node (expected {expectedNode}, got {pickedNode}).");
        }

        private static void StaWindowAnd3DSceneVerificationTest()
        {
            Exception? caught = null;
            int batchCount = 0;
            int sliderCount = 0;
            bool hasClusterNodeBudgetSlider = false;
            bool hasLeafNodeCeilingSlider = false;
            bool hasWeightThresholdSlider = false;
            bool hasTopKNeighborsSlider = false;
            bool primaryLayoutSphereFocused = false;
            bool persistedSubClusterSphereFocused = false;
            int renderedSubClusterSphereCount = 0;
            bool focusStartedCameraTransition = false;
            bool cameraTransitionMovedContinuously = false;
            bool cameraTransitionReachedTarget = false;
            bool cameraResetRemainedImmediate = false;
            int macroHubBadgeDrawCount = 0;
            int renderedAggregatedBeamCount = 0;
            int renderedMacroLandmarkCount = 0;
            int defaultOverlayBatchCount = -1;
            int enabledOverlayBatchCount = 0;
            bool hasLiveReasoningTab = false;
            bool hasLiveReasoningStartButton = false;
            bool hasLiveReasoningSampleButton = false;

            var thread = new Thread(() =>
            {
                try
                {
                    if (Application.Current is null)
                    {
                        _ = new App();
                    }

                    var engine = new MockCoreEngineService { IsInitialized = true };
                    var dialog = new MockDialogService();
                    var dispatcher = new ImmediateDispatcherService();
                    var nav = new WpfNavigationService();

                    VisualizerWindow? createdVisWindow = null;
                    VisualizerViewModel? createdVisViewModel = null;

                    nav.ToolsWindowFactory = () => new ToolsWindow(new ToolsViewModel(engine, dialog, dispatcher));
                    nav.WorkbenchWindowFactory = () => new NlpWorkbenchWindow(new NlpWorkbenchViewModel(engine, dialog, dispatcher));
                    nav.VisualizerWindowFactory = () =>
                    {
                        engine.MockSnapshotNodes[0] = engine.MockSnapshotNodes[0] with
                        {
                            X = -5.0, Y = 0.0, Z = 0.0, LayoutBucketKey = "Word:trusted"
                        };
                        engine.MockSnapshotNodes[1] = engine.MockSnapshotNodes[1] with
                        {
                            X = 5.0, Y = 0.0, Z = 0.0, LayoutBucketKey = "Sentence:untrusted"
                        };
                        engine.OnBuildGraphSnapshot = (_, _, _) => Task.FromResult(new VisualizerSnapshotDto(
                            engine.MockSnapshotNodes.ToArray(),
                            engine.MockSnapshotLinks.ToArray(),
                            engine.MockSnapshotNodes.Count,
                            engine.MockSnapshotLinks.Count,
                            1,
                            new VisualizerLayoutDto(
                                new[]
                                {
                                    new VisualizerLayoutBucketDto("Word:trusted", "Word", true, -5.0, 0.0, 0.0, 2.0),
                                    new VisualizerLayoutBucketDto("Sentence:untrusted", "Sentence", false, -1.0, 0.0, 0.0, 2.0)
                                },
                                0.0, 0.0, 0.0)));
                        var visVm = new VisualizerViewModel(engine, dialog, dispatcher, nav);
                        // Legacy snapshot-mode window assertions (default overlay hidden, node batches).
                        visVm.ShowClusterSpheres = false;
                        visVm.RefreshSnapshotCommand.ExecuteOrThrow();
                        createdVisViewModel = visVm;
                        createdVisWindow = new VisualizerWindow(visVm);
                        return createdVisWindow;
                    };

                    nav.OpenToolsWindow();
                    PumpDispatcher();
                    nav.CloseWindow("TOOLS");

                    nav.OpenWorkbenchWindow();
                    PumpDispatcher();
                    nav.CloseWindow("WORKBENCH");

                    nav.OpenVisualizerWindow();
                    PumpDispatcher();

                    if (createdVisWindow is not null)
                    {
                        var host = FindDescendant<Graph3DControl>(createdVisWindow);
                        if (host is null)
                        {
                            throw new InvalidOperationException("VisualizerWindow did not contain Graph3DControl.");
                        }
                        host.AdvanceCameraTransitionForTest(1.0);
                        batchCount = host.ActiveGeometryBatchCount;
                        defaultOverlayBatchCount = host.ActiveLayoutOverlayBatchCount;
                        host.LayoutSource = new VisualizerLayoutDto(
                            new[] { new VisualizerLayoutBucketDto("Word:trusted", "Word", true, 0.0, 0.0, 0.0, 2.0) },
                            0.0, 0.0, 0.0);
                        host.ShowLayoutOverlay = true;
                        PumpDispatcher();
                        enabledOverlayBatchCount = host.ActiveLayoutOverlayBatchCount;
                        host.PerformPickForTest(new Point(host.ActualWidth * 0.5, host.ActualHeight * 0.5));
                        primaryLayoutSphereFocused = createdVisViewModel?.SelectedClusterFocus.Key == "Word:trusted";
                        focusStartedCameraTransition = host.IsCameraTransitionActiveForTest;
                        Point3D cameraStart = host.CameraPositionForTest;
                        host.AdvanceCameraTransitionForTest(0.2);
                        Point3D cameraMidpoint = host.CameraPositionForTest;
                        Point3D frameTarget = host.CameraTransitionTargetForTest;
                        cameraTransitionMovedContinuously = host.IsCameraTransitionActiveForTest &&
                            Distance(cameraStart, cameraMidpoint) > 0.01 && Distance(cameraMidpoint, frameTarget) > 0.01;
                        host.AdvanceCameraTransitionForTest(1.0);
                        cameraTransitionReachedTarget = !host.IsCameraTransitionActiveForTest &&
                            Distance(host.CameraPositionForTest, frameTarget) < 0.001;

                        host.SelectedNode = engine.MockSnapshotNodes[0];
                        host.CenterOnSelection();
                        bool centerStartedTransition = host.IsCameraTransitionActiveForTest;
                        host.ResetCameraPose();
                        cameraResetRemainedImmediate = centerStartedTransition && !host.IsCameraTransitionActiveForTest &&
                            Distance(host.CameraPositionForTest, host.CameraTransitionTargetForTest) < 0.001;

                        createdVisViewModel!.ReturnToOverviewCommand.Execute(null);
                        host.AdvanceCameraTransitionForTest(1.0);
                        host.LayoutSource = createdVisViewModel.Layout;
                        PumpDispatcher();
                        renderedAggregatedBeamCount = host.ActiveAggregatedInterClusterBeamCount;
                        renderedMacroLandmarkCount = host.ActiveMacroLandmarkCount;
                        var badgeVisual = new DrawingVisual();
                        using (DrawingContext badgeDrawingContext = badgeVisual.RenderOpen())
                        {
                            macroHubBadgeDrawCount = host.RenderMacroHubBadgesForTest(badgeDrawingContext);
                        }

                        string? pickedSubClusterFocusKey = null;
                        host.FocusClusterCommand = new RelayCommand<string>(key => pickedSubClusterFocusKey = key, _ => true);
                        host.LayoutSource = new VisualizerLayoutDto(
                            new[] { new VisualizerLayoutBucketDto("Word:trusted", "Word", true, 20.0, 0.0, 0.0, 6.0) },
                            0.0, 0.0, 0.0);
                        const string subClusterFocusKey = "subcluster:Word:trusted:a12:subword:c";
                        host.LayoutSource = new VisualizerLayoutDto(
                            new[]
                            {
                                new VisualizerLayoutBucketDto("Word:trusted", "Word", true, 20.0, 0.0, 0.0, 6.0),
                                new VisualizerLayoutBucketDto("Sentence:untrusted", "Sentence", false, -20.0, 0.0, 0.0, 6.0)
                            },
                            0.0, 0.0, 0.0);
                        host.SubClusterSpheresSource = new[]
                        {
                            new VisualizerSubClusterSphereDto(
                                subClusterFocusKey, "Word:trusted", "a12:subword:c", 2_501,
                                0.0, 0.0, 0.0, 4.0, 0)
                        };
                        PumpDispatcher();
                        renderedSubClusterSphereCount = host.ActiveSubClusterSphereCount;
                        if (!host.TryProjectSubClusterSphereForTest(subClusterFocusKey, out Point subClusterSphereScreenPoint))
                        {
                            throw new InvalidOperationException("The persisted sub-cluster sphere should project into the viewport.");
                        }
                        host.PerformPickForTest(subClusterSphereScreenPoint);
                        persistedSubClusterSphereFocused = pickedSubClusterFocusKey == subClusterFocusKey;
                        host.ShowLayoutOverlay = false;
                        PumpDispatcher();

                        // Switch TabControl to View Settings tab so its template & visual tree also instantiate
                        var tabCtrl = FindDescendant<TabControl>(createdVisWindow);
                        if (tabCtrl is not null && tabCtrl.Items.Count > 1)
                        {
                            tabCtrl.SelectedIndex = 1;
                            PumpDispatcher();
                        }

                        var sliders = new HashSet<Slider>();
                        CollectLogicalDescendants(createdVisWindow, sliders);
                        sliderCount = sliders.Count;
                        hasClusterNodeBudgetSlider = sliders.Any(slider => slider.Minimum == 500 && slider.Maximum == 15000);
                        hasLeafNodeCeilingSlider = sliders.Any(slider => slider.Minimum == 1000 && slider.Maximum == 100000);
                        hasWeightThresholdSlider = sliders.Any(slider => slider.Minimum == 0.0 && slider.Maximum == 1.0);
                        hasTopKNeighborsSlider = sliders.Any(slider => slider.Minimum == 1 && slider.Maximum == 32);

                        if (tabCtrl is not null && tabCtrl.Items.Count > 2)
                        {
                            tabCtrl.SelectedIndex = 2;
                            PumpDispatcher();
                            hasLiveReasoningTab = tabCtrl.Items.OfType<TabItem>().Any(item =>
                                string.Equals(item.Header as string, "Live Reasoning", StringComparison.Ordinal));
                            var buttons = new HashSet<Button>();
                            CollectLogicalDescendants(createdVisWindow, buttons);
                            hasLiveReasoningStartButton = buttons.Any(button =>
                                string.Equals(button.Content as string, "Start / Reset Live Session", StringComparison.Ordinal));
                            hasLiveReasoningSampleButton = buttons.Any(button =>
                                string.Equals(button.Content as string, "Sample & Step", StringComparison.Ordinal));
                        }
                    }

                    nav.CloseWindow("VISUALIZER");
                }
                catch (Exception ex)
                {
                    caught = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (caught is not null)
            {
                throw new InvalidOperationException($"STA window verification threw: {caught.Message}", caught);
            }

            TestHarness.Assert(batchCount > 0, $"Graph3DControl should build 3D geometry batches for visible nodes and links (actual: {batchCount}).");
            TestHarness.AssertEqual(7, sliderCount, "VisualizerWindow should expose MovementSpeed, RotationSpeed, MeshScale, MinWeightThreshold, TopKNeighbors, ClusterNodeBudget, and LeafNodeCeiling sliders.");
            TestHarness.Assert(hasClusterNodeBudgetSlider, "ClusterNodeBudget should use the planned range [500, 15,000].");
            TestHarness.Assert(hasLeafNodeCeilingSlider, "LeafNodeCeiling should use the sphere-first range [1,000, 100,000].");
            TestHarness.Assert(hasWeightThresholdSlider, "MinWeightThreshold should use the planned range [0, 1].");
            TestHarness.Assert(hasTopKNeighborsSlider, "TopKNeighbors should use the planned range [1, 32].");
            TestHarness.Assert(hasLiveReasoningTab, "VisualizerWindow should expose the Live Reasoning tab.");
            TestHarness.Assert(hasLiveReasoningStartButton, "Live Reasoning tab should expose Start / Reset Live Session.");
            TestHarness.Assert(hasLiveReasoningSampleButton, "Live Reasoning tab should expose Sample & Step.");
            TestHarness.Assert(primaryLayoutSphereFocused,
                "Picking the visible primary layout sphere should invoke the cluster-focus ViewModel command.");
            TestHarness.AssertEqual(1, renderedSubClusterSphereCount,
                "Graph3DControl should render the persisted sub-cluster sphere from its overlay source.");
            TestHarness.Assert(persistedSubClusterSphereFocused,
                "Ray-picking a persisted sub-cluster sphere should pass its bounded-focus key to the focus command.");
            TestHarness.Assert(focusStartedCameraTransition,
                "Selecting a primary sphere should start a smooth frame-to-focus camera transition.");
            TestHarness.Assert(cameraTransitionMovedContinuously,
                "Camera position should interpolate during the focus transition rather than teleport.");
            TestHarness.Assert(cameraTransitionReachedTarget,
                "The smooth focus transition should finish at its deterministic target pose.");
            TestHarness.Assert(cameraResetRemainedImmediate,
                "The explicit reset-camera action should still immediately cancel a transition and reset the pose.");
            TestHarness.AssertEqual(2, macroHubBadgeDrawCount,
                "The 2D macro overlay should render bounded bucket title/count badges.");
            TestHarness.AssertEqual(1, renderedAggregatedBeamCount,
                "The 3D macro overlay should draw one aggregated beam between the two connected buckets.");
            TestHarness.AssertEqual(2, renderedMacroLandmarkCount,
                "The 3D macro overlay should emphasize the top-weighted loaded snapshot nodes.");
            TestHarness.AssertEqual(0, defaultOverlayBatchCount, "Virtual layout overlay must be hidden by default.");
            TestHarness.Assert(enabledOverlayBatchCount > 0, "Opting in should build virtual spoke and sphere wireframe batches.");
            TestHarness.Assert(Graph3DControl.GetRelationColor("Synonym") != Graph3DControl.GetRelationColor("Antonym"),
                "Distinct relation types should use distinct link colors.");
        }

        private static void StaHierarchySceneRenderingAndPickingTest()
        {
            Exception? caught = null;
            int rootPrimaryCount = 0;
            int rootSubClusterCount = 0;
            bool categoryPrimaryHidden = false;
            bool categorySubClusterFocused = false;
            bool categoryCentered = false;
            int categorySubClusterCount = 0;
            bool leafNodePicked = false;
            bool leafShellIgnored = false;

            var thread = new Thread(() =>
            {
                try
                {
                    if (Application.Current is null)
                    {
                        _ = new App();
                    }

                    const string focusKey = "subcluster:Word:trusted:cluster-a";
                    var host = new Graph3DControl
                    {
                        Width = 900,
                        Height = 650,
                        HierarchyScene = true,
                        ShowClusterSpheres = true,
                        ShowPrimarySpheres = true,
                        ShowClusterArms = true,
                        ShowSphereLabels = true,
                        ShowLabels = true
                    };
                    host.LayoutSource = new VisualizerLayoutDto(
                        new[] { new VisualizerLayoutBucketDto("Word:trusted", "Word", true, 20.0, 0.0, 0.0, 6.0) },
                        0.0, 0.0, 0.0);
                    var window = new Window { Content = host, Width = 900, Height = 650 };
                    window.Show();
                    PumpDispatcher();
                    host.FrameAll();
                    host.AdvanceCameraTransitionForTest(1.0);
                    rootPrimaryCount = host.ActivePrimarySphereCount;
                    rootSubClusterCount = host.ActiveSubClusterSphereCount;

                    string? pickedFocusKey = null;
                    host.FocusClusterCommand = new RelayCommand<string>(key => pickedFocusKey = key, _ => true);
                    host.ShowPrimarySpheres = false;
                    host.ShowClusterArms = false;
                    host.SubClusterSpheresSource = new[]
                    {
                        new VisualizerSubClusterSphereDto(
                            focusKey, "Word:trusted", "cluster-a", 2, 20.0, 0.0, 0.0, 2.0, 0)
                    };
                    PumpDispatcher();
                    host.FrameAll();
                    host.AdvanceCameraTransitionForTest(1.0);
                    categoryPrimaryHidden = host.ActivePrimarySphereCount == 0;
                    categorySubClusterCount = host.ActiveSubClusterSphereCount;
                    if (host.TryProjectSubClusterSphereForTest(focusKey, out Point subScreenPoint))
                    {
                        categoryCentered = Math.Abs(subScreenPoint.X - host.ActualWidth * 0.5) < 2.0 &&
                                           Math.Abs(subScreenPoint.Y - host.ActualHeight * 0.5) < 2.0;
                        host.PerformPickForTest(subScreenPoint);
                        categorySubClusterFocused = pickedFocusKey == focusKey;
                    }

                    Guid nodeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
                    Guid? pickedNodeId = null;
                    host.SelectNodeCommand = new RelayCommand<VisualizerNodeDto>(node => pickedNodeId = node?.Id);
                    host.SubClusterSpheresSource = Array.Empty<VisualizerSubClusterSphereDto>();
                    host.NodesSource = new[]
                    {
                        new VisualizerNodeDto(
                            nodeId, "leaf-node", "Word", 20.0, 0.0, 0.0, 1.0, 0.8,
                            80, 120, 180, Guid.NewGuid(), true, "None", 0.8,
                            "Hierarchy leaf", LayoutBucketKey: "Word:trusted", ClusterKey: "cluster-a")
                    };
                    PumpDispatcher();
                    host.FrameAll();
                    host.AdvanceCameraTransitionForTest(1.0);
                    pickedFocusKey = null;
                    host.PerformPickForTest(new Point(host.ActualWidth * 0.5, host.ActualHeight * 0.5));
                    leafNodePicked = pickedNodeId == nodeId;
                    leafShellIgnored = pickedFocusKey is null;

                    window.Close();
                    PumpDispatcher();
                }
                catch (Exception ex)
                {
                    caught = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (caught is not null)
            {
                throw new InvalidOperationException($"STA hierarchy scene verification threw: {caught.Message}", caught);
            }
            TestHarness.AssertEqual(1, rootPrimaryCount, "Root level should render exactly one primary category shell.");
            TestHarness.AssertEqual(0, rootSubClusterCount, "Root level should not render sub-category shells.");
            TestHarness.Assert(categoryPrimaryHidden, "Category level should hide every primary category shell.");
            TestHarness.AssertEqual(1, categorySubClusterCount, "Category level should render only the selected category's child spheres.");
            TestHarness.Assert(categoryCentered, "Framing a category level should centre the selected content.");
            TestHarness.Assert(categorySubClusterFocused, "Picking a visible sub-category sphere should focus that sphere's key.");
            TestHarness.Assert(leafNodePicked, "A leaf node inside the former sub-category sphere should be directly pickable.");
            TestHarness.Assert(leafShellIgnored, "An expanded category shell must not remain pickable in leaf mode.");
        }

        private static double Distance(Point3D left, Point3D right)
        {
            double x = left.X - right.X;
            double y = left.Y - right.Y;
            double z = left.Z - right.Z;
            return Math.Sqrt(x * x + y * y + z * z);
        }

        private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match) return match;
                var nested = FindDescendant<T>(child);
                if (nested is not null) return nested;
            }
            return null;
        }

        private static void CollectLogicalDescendants<T>(DependencyObject root, HashSet<T> set) where T : DependencyObject
        {
            foreach (object? child in LogicalTreeHelper.GetChildren(root))
            {
                if (child is T match) set.Add(match);
                if (child is DependencyObject depChild)
                {
                    CollectLogicalDescendants(depChild, set);
                }
            }
        }

        private static void PumpDispatcher()
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                new Action(() => frame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
    }
}
