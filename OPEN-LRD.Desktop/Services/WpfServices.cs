using System;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace OPEN_LRD.Desktop.Services
{
    /// <summary>
    /// UI thread marshaler using the application dispatcher.
    /// </summary>
    public class WpfDispatcherService : IDispatcherService
    {
        /// <inheritdoc/>
        public void Invoke(Action action)
        {
            if (Application.Current?.Dispatcher is null || Application.Current.Dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                Application.Current.Dispatcher.Invoke(action);
            }
        }

        /// <inheritdoc/>
        public Task InvokeAsync(Action action)
        {
            if (Application.Current?.Dispatcher is null || Application.Current.Dispatcher.CheckAccess())
            {
                action();
                return Task.CompletedTask;
            }

            return Application.Current.Dispatcher.InvokeAsync(action).Task;
        }

        /// <inheritdoc/>
        public Task<T> InvokeAsync<T>(Func<T> func)
        {
            if (Application.Current?.Dispatcher is null || Application.Current.Dispatcher.CheckAccess())
            {
                return Task.FromResult(func());
            }

            return Application.Current.Dispatcher.InvokeAsync(func).Task;
        }
    }

    /// <summary>
    /// WPF implementation of dialog and file picker services.
    /// </summary>
    public class WpfDialogService : IDialogService
    {
        /// <inheritdoc/>
        public void ShowMessage(string message, string title = "Information")
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <inheritdoc/>
        public void ShowError(string message, string title = "Error")
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }

        /// <inheritdoc/>
        public bool ShowConfirmation(string message, string title = "Confirmation")
        {
            return MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        /// <inheritdoc/>
        public string? OpenFileDialog(string filter, string defaultExt = "")
        {
            var dialog = new OpenFileDialog
            {
                Filter = filter,
                DefaultExt = defaultExt
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        /// <inheritdoc/>
        public string? SaveFileDialog(string filter, string defaultExt = "")
        {
            var dialog = new SaveFileDialog
            {
                Filter = filter,
                DefaultExt = defaultExt
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        /// <inheritdoc/>
        public string? OpenFolderDialog(string title = "Select Folder")
        {
            var dialog = new OpenFolderDialog
            {
                Title = title
            };
            return dialog.ShowDialog() == true ? dialog.FolderName : null;
        }
    }

    /// <summary>
    /// WPF window navigation and lifecycle manager.
    /// </summary>
    public class WpfNavigationService : INavigationService
    {
        private Window? toolsWindow;
        private Window? workbenchWindow;
        private Window? visualizerWindow;

        /// <summary>Factory delegate for creating the Tools window.</summary>
        public Func<Window>? ToolsWindowFactory { get; set; }

        /// <summary>Factory delegate for creating the NLP Workbench window.</summary>
        public Func<Window>? WorkbenchWindowFactory { get; set; }

        /// <summary>Factory delegate for creating the Visualizer window.</summary>
        public Func<Window>? VisualizerWindowFactory { get; set; }

        /// <inheritdoc/>
        public void OpenToolsWindow()
        {
            if (toolsWindow is not null && toolsWindow.IsLoaded)
            {
                if (toolsWindow.WindowState == WindowState.Minimized)
                {
                    toolsWindow.WindowState = WindowState.Normal;
                }
                toolsWindow.Activate();
                return;
            }

            if (ToolsWindowFactory is not null)
            {
                toolsWindow = ToolsWindowFactory();
                if (Application.Current?.MainWindow is not null && Application.Current.MainWindow != toolsWindow && Application.Current.MainWindow.IsLoaded)
                {
                    toolsWindow.Owner = Application.Current.MainWindow;
                }
                toolsWindow.Closed += (_, _) => toolsWindow = null;
                toolsWindow.Show();
            }
        }

        /// <inheritdoc/>
        public void OpenWorkbenchWindow()
        {
            if (workbenchWindow is not null && workbenchWindow.IsLoaded)
            {
                if (workbenchWindow.WindowState == WindowState.Minimized)
                {
                    workbenchWindow.WindowState = WindowState.Normal;
                }
                workbenchWindow.Activate();
                return;
            }

            if (WorkbenchWindowFactory is not null)
            {
                workbenchWindow = WorkbenchWindowFactory();
                if (Application.Current?.MainWindow is not null && Application.Current.MainWindow != workbenchWindow && Application.Current.MainWindow.IsLoaded)
                {
                    workbenchWindow.Owner = Application.Current.MainWindow;
                }
                workbenchWindow.Closed += (_, _) => workbenchWindow = null;
                workbenchWindow.Show();
            }
        }

        /// <inheritdoc/>
        public void OpenVisualizerWindow()
        {
            if (visualizerWindow is not null && visualizerWindow.IsLoaded)
            {
                if (visualizerWindow.WindowState == WindowState.Minimized)
                {
                    visualizerWindow.WindowState = WindowState.Maximized;
                }
                visualizerWindow.Activate();
                return;
            }

            if (VisualizerWindowFactory is not null)
            {
                visualizerWindow = VisualizerWindowFactory();
                if (Application.Current?.MainWindow is not null && Application.Current.MainWindow != visualizerWindow && Application.Current.MainWindow.IsLoaded)
                {
                    visualizerWindow.Owner = Application.Current.MainWindow;
                }
                visualizerWindow.Closed += (_, _) => visualizerWindow = null;
                visualizerWindow.Show();
            }
        }

        /// <inheritdoc/>
        public void CloseWindow(string windowKey)
        {
            switch (windowKey.ToUpperInvariant())
            {
                case "TOOLS":
                    toolsWindow?.Close();
                    toolsWindow = null;
                    break;
                case "WORKBENCH":
                    workbenchWindow?.Close();
                    workbenchWindow = null;
                    break;
                case "VISUALIZER":
                    visualizerWindow?.Close();
                    visualizerWindow = null;
                    break;
            }
        }
    }
}
