using System.Collections.Generic;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.Tests.Mocks
{
    public class MockNavigationService : INavigationService
    {
        public int ToolsOpenedCount { get; private set; }
        public int WorkbenchOpenedCount { get; private set; }
        public int VisualizerOpenedCount { get; private set; }
        public int GraphLatticeViewerOpenedCount { get; private set; }
        public List<string> ClosedWindows { get; } = new();

        public void OpenToolsWindow()
        {
            ToolsOpenedCount++;
        }

        public void OpenWorkbenchWindow()
        {
            WorkbenchOpenedCount++;
        }

        public void OpenVisualizerWindow()
        {
            VisualizerOpenedCount++;
        }

        public void OpenGraphLatticeViewerWindow()
        {
            GraphLatticeViewerOpenedCount++;
        }

        public void CloseWindow(string windowKey)
        {
            ClosedWindows.Add(windowKey);
        }
    }
}
