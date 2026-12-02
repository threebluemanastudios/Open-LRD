namespace OPEN_LRD.Desktop.Services
{
    /// <summary>
    /// Provides user interaction dialogs such as message boxes and file/folder choosers.
    /// </summary>
    public interface IDialogService
    {
        /// <summary>Displays an informational message dialog.</summary>
        void ShowMessage(string message, string title = "Information");

        /// <summary>Displays an error message dialog.</summary>
        void ShowError(string message, string title = "Error");

        /// <summary>Displays a confirmation dialog with Yes/No choices.</summary>
        bool ShowConfirmation(string message, string title = "Confirmation");

        /// <summary>Opens a file picker dialog and returns the selected path, or null if cancelled.</summary>
        string? OpenFileDialog(string filter, string defaultExt = "");

        /// <summary>Opens a file save dialog and returns the target path, or null if cancelled.</summary>
        string? SaveFileDialog(string filter, string defaultExt = "");

        /// <summary>Opens a directory/folder picker dialog and returns the selected directory path, or null if cancelled.</summary>
        string? OpenFolderDialog(string title = "Select Folder");
    }
}
