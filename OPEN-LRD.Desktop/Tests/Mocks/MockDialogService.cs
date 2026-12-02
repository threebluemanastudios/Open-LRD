using System.Collections.Generic;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.Tests.Mocks
{
    public class MockDialogService : IDialogService
    {
        public List<string> Messages { get; } = new();
        public List<string> Errors { get; } = new();
        public bool ConfirmationResult { get; set; } = true;
        public string? OpenFileDialogResult { get; set; }
        public string? SaveFileDialogResult { get; set; }
        public string? OpenFolderDialogResult { get; set; }

        public void ShowMessage(string message, string title = "Information")
        {
            Messages.Add(message);
        }

        public void ShowError(string message, string title = "Error")
        {
            Errors.Add(message);
        }

        public bool ShowConfirmation(string message, string title = "Confirmation")
        {
            return ConfirmationResult;
        }

        public string? OpenFileDialog(string filter, string defaultExt = "")
        {
            return OpenFileDialogResult;
        }

        public string? SaveFileDialog(string filter, string defaultExt = "")
        {
            return SaveFileDialogResult;
        }

        public string? OpenFolderDialog(string title = "Select Folder")
        {
            return OpenFolderDialogResult;
        }
    }
}
