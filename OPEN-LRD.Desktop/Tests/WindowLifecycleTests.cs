using System;
using System.Collections.Generic;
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

namespace OPEN_LRD.Desktop.Tests
{
    internal static class WindowLifecycleTests
    {
        internal static void RunAll()
        {
            TestHarness.Run("WPF Windows render macro hub badges and inter-cluster beams, pick spheres, and animate focus on STA thread", StaWindowAnd3DSceneVerificationTest);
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
                        visVm.RefreshSnapshotCommand.ExecuteAsync().GetAwaiter().GetResult();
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
