using System.Windows;
using OPEN_LRD.Desktop.ViewModels;

namespace OPEN_LRD.Desktop.Views
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml following strict MVVM (pure view layout).
    /// </summary>
    public partial class MainWindow : Window
    {
        /// <summary>
        /// Creates the main window and initializes view components.
        /// </summary>
        public MainWindow()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Creates the main window bound to the specified <see cref="MainViewModel"/>.
        /// </summary>
        /// <param name="viewModel">The view model.</param>
        public MainWindow(MainViewModel viewModel)
            : this()
        {
            DataContext = viewModel;
        }
    }
}
