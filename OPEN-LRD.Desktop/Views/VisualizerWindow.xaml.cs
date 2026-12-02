using System.Windows;
using OPEN_LRD.Desktop.ViewModels.Visualizer;

namespace OPEN_LRD.Desktop.Views
{
    /// <summary>
    /// Interaction logic for VisualizerWindow.xaml following strict MVVM (pure view layout).
    /// </summary>
    public partial class VisualizerWindow : Window
    {
        /// <summary>Creates the 3D visualizer window.</summary>
        public VisualizerWindow()
        {
            InitializeComponent();
        }

        /// <summary>Creates the 3D visualizer window bound to the specified view model.</summary>
        public VisualizerWindow(VisualizerViewModel viewModel)
            : this()
        {
            DataContext = viewModel;
        }
    }
}
