using System;
using OPEN_LRD.Desktop.Tests.Mocks;
using OPEN_LRD.Desktop.ViewModels;

namespace OPEN_LRD.Desktop.Tests
{
    public static class MainViewModelTests
    {
        public static void RunAll()
        {
            TestHarness.Run("MainViewModel initial state enables OutputGate by default and disables tools", InitialStateTest);
            TestHarness.Run("MainViewModel launch verifies OutputGate by default and updates telemetry", LaunchCoreWithOutputGateTest);
            TestHarness.Run("MainViewModel launch supports un-gated fallback when toggle is unchecked", LaunchCoreFallbackTest);
            TestHarness.Run("MainViewModel navigation commands invoke navigation service", NavigationCommandsTest);
            TestHarness.Run("MainViewModel reset cancels when unconfirmed", ResetUnconfirmedTest);
            TestHarness.Run("MainViewModel reset clears state when confirmed", ResetConfirmedTest);
            TestHarness.Run("MainViewModel handles initialization failures", LaunchFailureTest);
        }

        private static void InitialStateTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = false, OutputGateLoaded = false, StorageMode = "Uninitialized" };
            var nav = new MockNavigationService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new MainViewModel(engine, nav, dialog, dispatcher);

            TestHarness.Assert(!vm.IsInitialized, "IsInitialized should be false initially.");
            TestHarness.Assert(vm.EnableOutputGate, "EnableOutputGate should default to true.");
            TestHarness.AssertEqual("Not Loaded", vm.OutputGateStatus, "OutputGateStatus should be Not Loaded initially.");
            TestHarness.AssertEqual("Uninitialized", vm.StorageMode, "StorageMode should be Uninitialized initially.");
            TestHarness.Assert(vm.LaunchCoreCommand.CanExecute(null), "LaunchCoreCommand should be executable.");
            TestHarness.Assert(!vm.ResetCoreCommand.CanExecute(null), "ResetCoreCommand should be disabled.");
            TestHarness.Assert(!vm.OpenToolsCommand.CanExecute(null), "OpenToolsCommand should be disabled.");
            TestHarness.Assert(!vm.OpenVisualizerCommand.CanExecute(null), "OpenVisualizerCommand should be disabled.");
            TestHarness.Assert(!vm.OpenGraphLatticeViewerCommand.CanExecute(null), "OpenGraphLatticeViewerCommand should be disabled.");
            TestHarness.Assert(!vm.OpenWorkbenchCommand.CanExecute(null), "OpenWorkbenchCommand should be disabled.");
        }

        private static void LaunchCoreWithOutputGateTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = false };
            var nav = new MockNavigationService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new MainViewModel(engine, nav, dialog, dispatcher);

            vm.LaunchCoreCommand.ExecuteAsync().GetAwaiter().GetResult();

            TestHarness.Assert(engine.LastEnableOutputGateArg, "Launch should pass enableOutputGate = true by default.");
            TestHarness.Assert(vm.IsInitialized, "IsInitialized should be true after launch.");
            TestHarness.AssertEqual("Core Running", vm.StatusMessage, "StatusMessage should be 'Core Running'.");
            TestHarness.AssertEqual("Active (Verified)", vm.OutputGateStatus, "OutputGateStatus should be Active (Verified).");
            TestHarness.AssertEqual("In-Memory Mutable", vm.StorageMode, "StorageMode should be In-Memory Mutable.");
            TestHarness.Assert(!vm.LaunchCoreCommand.CanExecute(null), "LaunchCoreCommand should be disabled once initialized.");
            TestHarness.Assert(vm.ResetCoreCommand.CanExecute(null), "ResetCoreCommand should be enabled once initialized.");
            TestHarness.Assert(vm.OpenToolsCommand.CanExecute(null), "OpenToolsCommand should be enabled.");
            TestHarness.Assert(vm.OpenVisualizerCommand.CanExecute(null), "OpenVisualizerCommand should be enabled.");
            TestHarness.Assert(vm.OpenGraphLatticeViewerCommand.CanExecute(null), "OpenGraphLatticeViewerCommand should be enabled.");
            TestHarness.Assert(vm.OpenWorkbenchCommand.CanExecute(null), "OpenWorkbenchCommand should be enabled.");
        }

        private static void LaunchCoreFallbackTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = false, OutputGateLoaded = false };
            var nav = new MockNavigationService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new MainViewModel(engine, nav, dialog, dispatcher);
            vm.EnableOutputGate = false;

            vm.LaunchCoreCommand.ExecuteAsync().GetAwaiter().GetResult();

            TestHarness.Assert(!engine.LastEnableOutputGateArg, "Launch should pass enableOutputGate = false when unchecked.");
            TestHarness.Assert(vm.IsInitialized, "Core should initialize in fallback mode.");
            TestHarness.AssertEqual("Fallback (Un-gated)", vm.OutputGateStatus, "OutputGateStatus should report Fallback (Un-gated).");
        }

        private static void NavigationCommandsTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true };
            var nav = new MockNavigationService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new MainViewModel(engine, nav, dialog, dispatcher);

            vm.OpenToolsCommand.Execute(null);
            vm.OpenVisualizerCommand.Execute(null);
            vm.OpenGraphLatticeViewerCommand.Execute(null);
            vm.OpenWorkbenchCommand.Execute(null);

            TestHarness.AssertEqual(1, nav.ToolsOpenedCount, "OpenToolsCommand should invoke OpenToolsWindow.");
            TestHarness.AssertEqual(1, nav.VisualizerOpenedCount, "OpenVisualizerCommand should invoke OpenVisualizerWindow.");
            TestHarness.AssertEqual(1, nav.GraphLatticeViewerOpenedCount, "OpenGraphLatticeViewerCommand should invoke OpenGraphLatticeViewerWindow.");
            TestHarness.AssertEqual(1, nav.WorkbenchOpenedCount, "OpenWorkbenchCommand should invoke OpenWorkbenchWindow.");
        }

        private static void ResetUnconfirmedTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true };
            var nav = new MockNavigationService();
            var dialog = new MockDialogService { ConfirmationResult = false };
            var dispatcher = new ImmediateDispatcherService();

            var vm = new MainViewModel(engine, nav, dialog, dispatcher);

            vm.ResetCoreCommand.ExecuteAsync().GetAwaiter().GetResult();

            TestHarness.Assert(engine.IsInitialized, "Engine should remain initialized if confirmation cancelled.");
            TestHarness.Assert(vm.IsInitialized, "ViewModel should remain initialized.");
        }

        private static void ResetConfirmedTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true };
            var nav = new MockNavigationService();
            var dialog = new MockDialogService { ConfirmationResult = true };
            var dispatcher = new ImmediateDispatcherService();

            var vm = new MainViewModel(engine, nav, dialog, dispatcher);

            vm.ResetCoreCommand.ExecuteAsync().GetAwaiter().GetResult();

            TestHarness.Assert(!engine.IsInitialized, "Engine should be reset.");
            TestHarness.Assert(!vm.IsInitialized, "ViewModel should reflect uninitialized state.");
            TestHarness.AssertEqual("Not Loaded", vm.OutputGateStatus, "OutputGateStatus should reset to Not Loaded.");
            TestHarness.Assert(vm.LaunchCoreCommand.CanExecute(null), "LaunchCoreCommand should be re-enabled.");
            TestHarness.Assert(!vm.OpenToolsCommand.CanExecute(null), "OpenToolsCommand should be disabled.");
        }

        private static void LaunchFailureTest()
        {
            var engine = new MockCoreEngineService
            {
                IsInitialized = false,
                OutputGateLoaded = false,
                OnInitializeCore = (_, _) => throw new InvalidOperationException("SHA-256 mismatch")
            };
            var nav = new MockNavigationService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new MainViewModel(engine, nav, dialog, dispatcher);

            vm.LaunchCoreCommand.ExecuteAsync().GetAwaiter().GetResult();

            TestHarness.Assert(!vm.IsInitialized, "IsInitialized should remain false on failure.");
            TestHarness.Assert(vm.StatusMessage.Contains("Initialization Failed"), "Status message should report failure.");
            TestHarness.AssertEqual(1, dialog.Errors.Count, "Error dialog should have been shown.");
            TestHarness.Assert(vm.LaunchCoreCommand.CanExecute(null), "LaunchCoreCommand should remain enabled for retry.");
        }
    }
}
