using System;
using System.IO;
using System.Windows;
using OPEN_LRD.Desktop.Services;
using OPEN_LRD.Desktop.ViewModels;
using OPEN_LRD.Desktop.Views;
using OPEN_LRD.PhysicsSim.Headless;

namespace OPEN_LRD.Desktop
{
    /// <summary>
    /// Application entry point and dependency bootstrapper for OPEN-LRD.Desktop.
    /// </summary>
    public partial class App : Application
    {
        /// <summary>
        /// Creates the application instance and loads XAML resources.
        /// </summary>
        public App()
        {
            // The 3D visualizer hosts a WPF Viewport3D. On this hybrid-GPU machine the hardware WPF
            // composition path has triggered Windows bugcheck 0x10E (VIDEO_MEMORY_MANAGEMENT_INTERNAL,
            // DdiMapCpuHostAperture failure). Keep WPF on the software renderer for process stability;
            // the visualizer's scenes are batched and remain usable without GPU composition.
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

            Mvvm.CommandRequeryHook.Subscribe = handler => System.Windows.Input.CommandManager.RequerySuggested += handler;
            Mvvm.CommandRequeryHook.Unsubscribe = handler => System.Windows.Input.CommandManager.RequerySuggested -= handler;
            Mvvm.CommandRequeryHook.Invalidate = System.Windows.Input.CommandManager.InvalidateRequerySuggested;

            InitializeComponent();

            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                if (args.ExceptionObject is OutOfMemoryException)
                {
                    StoreOperationLogger.Write("fatal: unhandled OutOfMemoryException");
                    return;
                }
                string msg = args.ExceptionObject?.ToString() ?? "Unknown domain error";
                try { File.WriteAllText("crash.log", msg); } catch { }
                StoreOperationLogger.Write($"fatal: {msg}");
                MessageBox.Show(msg, "Application Error", MessageBoxButton.OK, MessageBoxImage.Error);
            };

            DispatcherUnhandledException += (s, args) =>
            {
                if (args.Exception is OutOfMemoryException)
                {
                    StoreOperationLogger.Write("fatal: unhandled dispatcher OutOfMemoryException");
                    args.Handled = true;
                    return;
                }
                string msg = args.Exception?.ToString() ?? "Unknown dispatcher error";
                try { File.WriteAllText("crash.log", msg); } catch { }
                StoreOperationLogger.Write($"dispatcher: {msg}");
                MessageBox.Show(msg, "UI Dispatcher Error", MessageBoxButton.OK, MessageBoxImage.Error);
                args.Handled = true;
            };
        }

        /// <summary>
        /// Handles application startup and boots the MVVM service container.
        /// </summary>
        /// <param name="e">Startup event arguments.</param>
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            if (SimEntry.IsSimMode(e.Args))
            {
                Shutdown(SimEntry.Run(e.Args, AppContext.BaseDirectory, Console.Out, Console.Error));
                return;
            }

            var engineService = new CoreEngineService();
            var dialogService = new WpfDialogService();
            var dispatcherService = new WpfDispatcherService();
            var navigationService = new WpfNavigationService();

            navigationService.ToolsWindowFactory = () =>
            {
                var toolsVm = new ViewModels.Tools.ToolsViewModel(engineService, dialogService, dispatcherService);
                return new ToolsWindow(toolsVm);
            };

            navigationService.WorkbenchWindowFactory = () =>
            {
                var workbenchVm = new ViewModels.Workbench.NlpWorkbenchViewModel(engineService, dialogService, dispatcherService);
                return new NlpWorkbenchWindow(workbenchVm);
            };

            navigationService.VisualizerWindowFactory = () =>
            {
                var visualizerVm = new ViewModels.Visualizer.VisualizerViewModel(engineService, dialogService, dispatcherService, navigationService);
                return new VisualizerWindow(visualizerVm);
            };

            navigationService.GraphLatticeViewerWindowFactory = () =>
            {
                var latticeViewerVm = new ViewModels.Visualizer.GraphLatticeViewerViewModel(dialogService);
                return new GraphLatticeViewerWindow(latticeViewerVm);
            };

            var mainViewModel = new MainViewModel(
                engineService,
                navigationService,
                dialogService,
                dispatcherService);

            var mainWindow = new Views.MainWindow
            {
                DataContext = mainViewModel
            };
            MainWindow = mainWindow;
            mainWindow.Show();
        }
    }
}
