namespace OPEN_LRD.Desktop.Services
{
    /// <summary>
    /// Manages top-level application window navigation and activation.
    /// </summary>
    public interface INavigationService
    {
        /// <summary>Opens or restores the Tools window.</summary>
        void OpenToolsWindow();

        /// <summary>Opens or restores the NLP &amp; Reasoning Workbench window.</summary>
        void OpenWorkbenchWindow();

        /// <summary>Opens or restores the 3D Graph Visualizer window.</summary>
        void OpenVisualizerWindow();

        /// <summary>Closes the window identified by key.</summary>
        void CloseWindow(string windowKey);
    }
}
