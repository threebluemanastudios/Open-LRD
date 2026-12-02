using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
            TestHarness.Run("WPF Windows construct, render 3D Graph3DControl meshes, and enforce 3-slider View Settings on STA thread", StaWindowAnd3DSceneVerificationTest);
        }

        private static void StaWindowAnd3DSceneVerificationTest()
        {
            Exception? caught = null;
            int batchCount = 0;
            int sliderCount = 0;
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

                    nav.ToolsWindowFactory = () => new ToolsWindow(new ToolsViewModel(engine, dialog, dispatcher));
                    nav.WorkbenchWindowFactory = () => new NlpWorkbenchWindow(new NlpWorkbenchViewModel(engine, dialog, dispatcher));
                    nav.VisualizerWindowFactory = () =>
                    {
                        var visVm = new VisualizerViewModel(engine, dialog, dispatcher, nav);
                        visVm.RefreshSnapshotCommand.ExecuteAsync().GetAwaiter().GetResult();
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
                        batchCount = host.ActiveGeometryBatchCount;
                        defaultOverlayBatchCount = host.ActiveLayoutOverlayBatchCount;
                        host.ShowLayoutOverlay = true;
                        PumpDispatcher();
                        enabledOverlayBatchCount = host.ActiveLayoutOverlayBatchCount;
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
            TestHarness.AssertEqual(3, sliderCount, "VisualizerWindow must have strictly 3 Sliders (MovementSpeed, RotationSpeed, MeshScale).");
            TestHarness.AssertEqual(0, defaultOverlayBatchCount, "Virtual layout overlay must be hidden by default.");
            TestHarness.Assert(enabledOverlayBatchCount > 0, "Opting in should build virtual spoke and sphere wireframe batches.");
            TestHarness.Assert(Graph3DControl.GetRelationColor("Synonym") != Graph3DControl.GetRelationColor("Antonym"),
                "Distinct relation types should use distinct link colors.");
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
