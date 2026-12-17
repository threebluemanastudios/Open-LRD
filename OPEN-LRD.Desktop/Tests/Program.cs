using System;
using OPEN_LRD.Desktop.Tests.MvvmTests;

namespace OPEN_LRD.Desktop.Tests
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            TestHarness.Reset();

            Console.WriteLine("================================================");
            Console.WriteLine(" OPEN-LRD.Desktop MVVM, Core & UI Test Runner   ");
            Console.WriteLine("================================================");

            // Step 1: MVVM Primitives & Attached Behaviors
            ObservableObjectTests.RunAll();
            RelayCommandTests.RunAll();
            AsyncRelayCommandTests.RunAll();
            EventToCommandTests.RunAll();

            // Step 2: Module 1 - Launcher & OutputGate
            MainViewModelTests.RunAll();

            // Step 3: Module 2 - Tools, Provenance, Ingestion & v4 Checkpoints
            ToolsViewModelTests.RunAll();

            // Step 4: Module 3 - Graph/LinkLearning, Expressions/Skills & RcDecoder Workbench
            WorkbenchViewModelTests.RunAll();
            DirectPromptFormatterTests.RunAll();

            // Step 5: Module 4 - 3D Visualizer, Node/Link Parameter Search & 3-Slider View Settings
            VisualizerViewModelTests.RunAll();
            LiveReasoningVisualizerTests.RunAll();
            GraphLatticeViewerViewModelTests.RunAll();

            // Step 6: Real CoreEngineService <-> LRD_Core Integration
            CoreEngineServiceIntegrationTests.RunAll();

            // Step 7: STA Window & 3D Viewport Lifecycle
            WindowLifecycleTests.RunAll();

            Console.WriteLine("------------------------------------------------");
            Console.WriteLine($"Results: {TestHarness.Passed} passed, {TestHarness.Failed} failed.");
            Console.WriteLine("================================================");

            return TestHarness.Failed == 0 ? 0 : 1;
        }
    }
}
