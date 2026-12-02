using System;
using System.IO;
using System.Text;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.ViewModels.Tools
{
    /// <summary>
    /// ViewModel for managing the run report and diagnostic status log.
    /// </summary>
    public class StatusLogViewModel : ObservableObject
    {
        private readonly IDialogService dialogService;
        private readonly StringBuilder logBuilder = new();
        private string logText = "Ready.\n";

        /// <summary>Gets the formatted text of the status log.</summary>
        public string LogText
        {
            get => logText;
            private set => SetProperty(ref logText, value);
        }

        /// <summary>Gets the command to clear the log output.</summary>
        public RelayCommand ClearLogCommand { get; }

        /// <summary>Gets the command to export the log output to a file.</summary>
        public RelayCommand ExportLogCommand { get; }

        /// <summary>Creates a new instance of <see cref="StatusLogViewModel"/>.</summary>
        public StatusLogViewModel(IDialogService dialogService)
        {
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));

            ClearLogCommand = new RelayCommand(ClearLog);
            ExportLogCommand = new RelayCommand(ExportLog, () => !string.IsNullOrWhiteSpace(LogText));
        }

        /// <summary>Appends a new line of text to the status log.</summary>
        public void Append(string message)
        {
            logBuilder.AppendLine($"[{DateTime.Now:HH:mm:ss}] {message}");
            LogText = logBuilder.ToString();
            ExportLogCommand.RaiseCanExecuteChanged();
        }

        private void ClearLog()
        {
            logBuilder.Clear();
            LogText = string.Empty;
            ExportLogCommand.RaiseCanExecuteChanged();
        }

        private void ExportLog()
        {
            string? target = dialogService.SaveFileDialog("Text files (*.txt;*.log)|*.txt;*.log|All files (*.*)|*.*", ".log");
            if (!string.IsNullOrEmpty(target))
            {
                try
                {
                    File.WriteAllText(target, LogText);
                    dialogService.ShowMessage($"Log exported to '{target}'.");
                }
                catch (Exception ex)
                {
                    dialogService.ShowError($"Error exporting log: {ex.Message}");
                }
            }
        }
    }
}
