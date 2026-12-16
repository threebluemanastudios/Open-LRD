using System;
using System.Windows;
using System.Windows.Threading;
using OPEN_LRD.Desktop.ViewModels.Visualizer;

namespace OPEN_LRD.Desktop.Views
{
    /// <summary>
    /// Interaction logic for GraphLatticeViewerWindow.xaml following strict MVVM (pure view layout and playback
    /// timer plumbing; all playback state and scientific logic live in the view model).
    /// </summary>
    public partial class GraphLatticeViewerWindow : Window
    {
        private readonly DispatcherTimer playbackTimer;

        /// <summary>Creates the graph-lattice viewer window.</summary>
        public GraphLatticeViewerWindow()
        {
            InitializeComponent();
            playbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            playbackTimer.Tick += OnPlaybackTimerTick;
            Loaded += (_, _) => playbackTimer.Start();
            Closed += (_, _) => playbackTimer.Stop();
        }

        /// <summary>Creates the graph-lattice viewer window bound to the specified view model.</summary>
        /// <param name="viewModel">Viewer view model.</param>
        public GraphLatticeViewerWindow(GraphLatticeViewerViewModel viewModel)
            : this()
        {
            DataContext = viewModel;
        }

        private void OnPlaybackTimerTick(object? sender, EventArgs e)
        {
            if (DataContext is GraphLatticeViewerViewModel viewModel)
            {
                playbackTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / Math.Max(1.0, viewModel.FramesPerSecond));
                viewModel.AdvancePlaybackFrame();
            }
        }
    }
}
