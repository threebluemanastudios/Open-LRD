using System.Windows;
using OPEN_LRD.Desktop.ViewModels.Tools;

namespace OPEN_LRD.Desktop.Views
{
    /// <summary>
    /// Interaction logic for ToolsWindow.xaml following strict MVVM (pure view layout).
    /// </summary>
    public partial class ToolsWindow : Window
    {
        /// <summary>Creates the tools window.</summary>
        public ToolsWindow()
        {
            InitializeComponent();
        }

        /// <summary>Creates the tools window bound to the specified view model.</summary>
        public ToolsWindow(ToolsViewModel viewModel)
            : this()
        {
            DataContext = viewModel;
        }
    }
}
