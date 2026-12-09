using System;
using System.Windows;
using OPEN_LRD.Skills;

namespace OPEN_LRD.Desktop.Services
{
    /// <summary>Modal Desktop approval for one coding write. Missing UI or non-UI callers deny.</summary>
    internal sealed class DesktopCodingWriteApproval : ICodingWriteApproval
    {
        public bool Approve(CodingWriteApprovalRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            Application? application = Application.Current;
            if (application is null) return false;
            string diff = request.Diff.Length <= 2_000 ? request.Diff : request.Diff[..2_000];
            string message =
                $"Approve coding {request.Operation}?\n\n" +
                $"Path: {request.RelativePath}\n" +
                $"Before: {(request.BeforeSha256.Length == 0 ? "(new file)" : request.BeforeSha256)}\n" +
                $"After: {request.AfterSha256}\n" +
                $"Bytes: {request.Bytes}\n\n" +
                diff;
            return application.Dispatcher.Invoke(() =>
                MessageBox.Show(
                    message,
                    "OPEN-LRD coding write approval",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning) == MessageBoxResult.Yes);
        }
    }
}
