using System.Windows;
using OPEN_LRD.Desktop.ViewModels.Workbench;

namespace OPEN_LRD.Desktop.Views
{
    /// <summary>
    /// Interaction logic for NlpWorkbenchWindow.xaml following strict MVVM (pure view layout).
    /// </summary>
    public partial class NlpWorkbenchWindow : Window
    {
        /// <summary>Creates the NLP workbench window.</summary>
        public NlpWorkbenchWindow()
        {
            InitializeComponent();
        }

        /// <summary>Creates the NLP workbench window bound to the specified view model.</summary>
        public NlpWorkbenchWindow(NlpWorkbenchViewModel viewModel)
            : this()
        {
            DataContext = viewModel;
        }
    }
}
