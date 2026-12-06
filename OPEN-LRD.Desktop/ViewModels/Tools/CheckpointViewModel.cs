using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.ViewModels.Tools
{
    /// <summary>
    /// ViewModel for managing Format v4 binary checkpoints, disk-paged stores, merge/replace imports, and 16-partition diagnostics.
    /// </summary>
    public class CheckpointViewModel : ObservableObject
    {
        private readonly ICoreEngineService engineService;
        private readonly IDialogService dialogService;
        private readonly IDispatcherService dispatcherService;

        private string checkpointDirectory = string.Empty;
        private bool replaceExisting = true;
        private bool incomingLayoutWins;
        private string storageMode = "In-Memory Mutable";
        private string diagnosticsSummary = "No active disk store attached.";
        private string operationStatus = "Ready.";
        private double operationProgressPercent;
        private bool isBusy;

        /// <summary>Action invoked when a report line is logged.</summary>
        public Action<string>? OnLogOutput { get; set; }

        /// <summary>Gets per-partition diagnostic rows for the attached store.</summary>
        public ObservableCollection<PartitionDiagnosticRowDto> Partitions { get; } = new();

        /// <summary>Gets or sets the checkpoint storage directory path.</summary>
        public string CheckpointDirectory
        {
            get => checkpointDirectory;
            set
            {
                if (SetProperty(ref checkpointDirectory, value))
                {
                    NotifyCommandsChanged();
                }
            }
        }

        /// <summary>Gets or sets whether checkpoint import replaces existing core state (true) or merges into it (false).</summary>
        public bool ReplaceExisting
        {
            get => replaceExisting;
            set => SetProperty(ref replaceExisting, value);
        }

        /// <summary>Gets or sets whether incoming layout/link-cost records take precedence over base records on merge.</summary>
        public bool IncomingLayoutWins
        {
            get => incomingLayoutWins;
            set => SetProperty(ref incomingLayoutWins, value);
        }

        /// <summary>Gets the active storage mode string.</summary>
        public string StorageMode
        {
            get => storageMode;
            private set => SetProperty(ref storageMode, value);
        }

        /// <summary>Gets the diagnostic summary of the attached disk store.</summary>
        public string DiagnosticsSummary
        {
            get => diagnosticsSummary;
            private set => SetProperty(ref diagnosticsSummary, value);
        }

        /// <summary>Gets the current checkpoint/store operation status line.</summary>
        public string OperationStatus
        {
            get => operationStatus;
            private set => SetProperty(ref operationStatus, value);
        }

        /// <summary>Gets the current operation percentage.</summary>
        public double OperationProgressPercent
        {
            get => operationProgressPercent;
            private set => SetProperty(ref operationProgressPercent, value);
        }

        /// <summary>Gets whether a checkpoint or store operation is actively executing.</summary>
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value))
                {
                    NotifyCommandsChanged();
                }
            }
        }

        /// <summary>Gets the command to browse for a checkpoint directory.</summary>
        public RelayCommand BrowseDirectoryCommand { get; }

        /// <summary>Gets the command to stream trusted dictionaries to a Format v4 binary checkpoint directory.</summary>
        public AsyncRelayCommand StreamCheckpointsCommand { get; }

        /// <summary>Gets the command to import (Replace or Merge) a checkpoint directory.</summary>
        public AsyncRelayCommand ImportCheckpointCommand { get; }

        /// <summary>Gets the command to open a partitioned binary store in paged read-only mode.</summary>
        public AsyncRelayCommand OpenDiskStoreCommand { get; }

        /// <summary>Gets the command to materialize paged records into mutable in-memory dictionaries.</summary>
        public AsyncRelayCommand MaterializeCommand { get; }

        /// <summary>Gets the command to flush trusted records to the attached disk store.</summary>
        public AsyncRelayCommand FlushCommand { get; }

        /// <summary>Gets the command to compact the attached disk store.</summary>
        public AsyncRelayCommand CompactCommand { get; }

        /// <summary>Gets the command to validate checksums and manifests of the attached disk store.</summary>
        public AsyncRelayCommand ValidateCommand { get; }

        /// <summary>Gets the command to upgrade a legacy v1 checkpoint store.</summary>
        public AsyncRelayCommand UpgradeLegacyCommand { get; }

        /// <summary>Gets the command to refresh disk store cache hit/miss and partition diagnostics.</summary>
        public AsyncRelayCommand RefreshDiagnosticsCommand { get; }

        /// <summary>Creates a new instance of <see cref="CheckpointViewModel"/>.</summary>
        public CheckpointViewModel(
            ICoreEngineService engineService,
            IDialogService dialogService,
            IDispatcherService dispatcherService)
        {
            this.engineService = engineService ?? throw new ArgumentNullException(nameof(engineService));
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            this.dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));

            BrowseDirectoryCommand = new RelayCommand(BrowseDirectory, () => !IsBusy);
            StreamCheckpointsCommand = new AsyncRelayCommand(StreamCheckpointsAsync, () => !string.IsNullOrWhiteSpace(CheckpointDirectory) && !IsBusy);
            ImportCheckpointCommand = new AsyncRelayCommand(ImportCheckpointAsync, () => !string.IsNullOrWhiteSpace(CheckpointDirectory) && !IsBusy);
            OpenDiskStoreCommand = new AsyncRelayCommand(OpenDiskStoreAsync, () => !string.IsNullOrWhiteSpace(CheckpointDirectory) && !IsBusy);
            MaterializeCommand = new AsyncRelayCommand(MaterializeStoreAsync, () => !IsBusy);
            FlushCommand = new AsyncRelayCommand(ct => RunStoreActionAsync(
                (token, progress) => engineService.FlushDiskStoreAsync(token, progress),
                "Flushing trusted state...", "Flushed trusted state to attached disk store.", ct), () => !IsBusy);
            CompactCommand = new AsyncRelayCommand(ct => RunStoreActionAsync(
                (token, progress) => engineService.CompactDiskStoreAsync(token, progress),
                "Compacting disk store...", "Compacted attached disk store.", ct), () => !IsBusy);
            ValidateCommand = new AsyncRelayCommand(ct => RunStoreActionAsync(
                (token, progress) => engineService.ValidateDiskStoreAsync(token, progress),
                "Validating disk store...", "Validated disk store checksums and manifest.", ct), () => !IsBusy);
            UpgradeLegacyCommand = new AsyncRelayCommand(ct => RunStoreActionAsync(
                (token, progress) => engineService.UpgradeLegacyStoreAsync(token, progress),
                "Upgrading legacy v1 store...", "Upgraded legacy v1 store.", ct), () => !IsBusy);
            RefreshDiagnosticsCommand = new AsyncRelayCommand(RefreshDiagnosticsAsync, () => !IsBusy);

            StorageMode = engineService.StorageMode;
        }

        private void NotifyCommandsChanged()
        {
            BrowseDirectoryCommand?.RaiseCanExecuteChanged();
            StreamCheckpointsCommand?.RaiseCanExecuteChanged();
            ImportCheckpointCommand?.RaiseCanExecuteChanged();
            OpenDiskStoreCommand?.RaiseCanExecuteChanged();
            MaterializeCommand?.RaiseCanExecuteChanged();
            FlushCommand?.RaiseCanExecuteChanged();
            CompactCommand?.RaiseCanExecuteChanged();
            ValidateCommand?.RaiseCanExecuteChanged();
            UpgradeLegacyCommand?.RaiseCanExecuteChanged();
            RefreshDiagnosticsCommand?.RaiseCanExecuteChanged();
        }

        private void BrowseDirectory()
        {
            string? folder = dialogService.OpenFolderDialog("Select Checkpoint Store Directory");
            if (!string.IsNullOrWhiteSpace(folder))
            {
                CheckpointDirectory = folder;
            }
        }

        private async Task StreamCheckpointsAsync(CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(CheckpointDirectory))
            {
                dialogService.ShowError("Specify a destination directory first.");
                return;
            }

            bool confirmed = dialogService.ShowConfirmation(
                $"Export the current checkpoint to '{CheckpointDirectory}'?\n\n" +
                "The target must be new or empty. A non-empty folder is rejected and left untouched.",
                "Confirm Checkpoint Export");
            if (!confirmed)
            {
                return;
            }

            IsBusy = true;
            StartOperation("Exporting v4 checkpoint...");
            try
            {
                await engineService.StreamCheckpointsAsync(CheckpointDirectory, cancellationToken, CreateStoreProgress());
                await RefreshDiagnosticsAsync(cancellationToken);
                CompleteOperation($"Exported checkpoint to '{CheckpointDirectory}'.");
                OnLogOutput?.Invoke($"Streamed v4 binary checkpoint to '{CheckpointDirectory}'.");
                dialogService.ShowMessage($"Checkpoints streamed to '{CheckpointDirectory}'.");
            }
            catch (Exception ex)
            {
                FailOperation($"Error streaming checkpoints: {ex.Message}");
                dialogService.ShowError($"Error streaming checkpoints: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task ImportCheckpointAsync(CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(CheckpointDirectory) || !Directory.Exists(CheckpointDirectory))
            {
                dialogService.ShowError("The specified checkpoint directory does not exist.");
                return;
            }

            IsBusy = true;
            StartOperation(ReplaceExisting ? "Importing checkpoint (replace)..." : "Importing checkpoint (merge)...");
            try
            {
                string modeLabel = ReplaceExisting ? "Replaced core from" : "Merged into core from";
                await engineService.ImportCheckpointAsync(CheckpointDirectory, ReplaceExisting, IncomingLayoutWins,
                    cancellationToken, CreateStoreProgress());
                await RefreshDiagnosticsAsync(cancellationToken);
                CompleteOperation($"{modeLabel} checkpoint '{CheckpointDirectory}'.");
                OnLogOutput?.Invoke($"{modeLabel} checkpoint '{CheckpointDirectory}'. Warnings: {engineService.StoreWarnings.Count}");
            }
            catch (Exception ex)
            {
                FailOperation($"Error importing checkpoint: {ex.Message}");
                dialogService.ShowError($"Error importing checkpoint: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task OpenDiskStoreAsync(CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(CheckpointDirectory) || !Directory.Exists(CheckpointDirectory))
            {
                dialogService.ShowError("The specified checkpoint directory does not exist.");
                return;
            }

            IsBusy = true;
            StartOperation("Opening disk-paged store...");
            try
            {
                await engineService.OpenDiskStoreAsync(CheckpointDirectory, cancellationToken, CreateStoreProgress());
                await RefreshDiagnosticsAsync(cancellationToken);
                CompleteOperation($"Opened disk-paged store from '{CheckpointDirectory}'.");
                OnLogOutput?.Invoke($"Opened disk-paged read-only store from '{CheckpointDirectory}'.");
            }
            catch (Exception ex)
            {
                FailOperation($"Error opening disk store: {ex.Message}");
                dialogService.ShowError($"Error opening disk store: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task MaterializeStoreAsync(CancellationToken cancellationToken)
        {
            IsBusy = true;
            StartOperation("Estimating materialize...");
            try
            {
                DiskStoreMaterializeEstimateDto estimate =
                    await engineService.GetMaterializeEstimateAsync(cancellationToken);
                string sizeText = FormatBytes(estimate.EstimatedProcessPeakBytes);
                string budgetText = estimate.MemoryLimitBytes > 0 ? FormatBytes(estimate.MemoryLimitBytes) : "unbounded";
                if (!estimate.FitsBudget)
                {
                    FailOperation("Materialize blocked: estimated peak exceeds the safe memory budget.");
                    dialogService.ShowError(
                        $"Materializing this store is estimated to need {sizeText} of process memory, " +
                        $"which exceeds the {budgetText} safe budget.\n\n" +
                        "Close WSL or other memory-heavy applications, or keep the store disk-paged.");
                    OnLogOutput?.Invoke("Materialize blocked by the memory budget.");
                    return;
                }

                const long confirmationThreshold = 2L * 1024 * 1024 * 1024;
                if (estimate.EstimatedProcessPeakBytes >= confirmationThreshold &&
                    !dialogService.ShowConfirmation(
                        $"Materializing this store is estimated to use up to {sizeText} of process memory " +
                        $"(safe budget {budgetText}).\n\n" +
                        "The operation can be canceled from the store toolbar. Continue?",
                        "Materialize Store"))
                {
                    FailOperation("Materialize canceled before loading.");
                    return;
                }

                StartOperation("Materializing paged store...");
                InlineProgress<DiskStoreMaterializeProgressDto> progress = new(update =>
                {
                    dispatcherService.Invoke(() =>
                    {
                        if (IsBusy && update.TotalRecords > 0 && !string.IsNullOrEmpty(update.Phase))
                        {
                            OperationStatus = $"{update.Phase}: {update.CompletedRecords:N0}/{update.TotalRecords:N0}";
                        }
                    });
                });
                await engineService.MaterializeDiskStoreAsync(cancellationToken, progress, CreateStoreProgress());
                await RefreshDiagnosticsAsync(cancellationToken);
                CompleteOperation("Materialized paged disk store into mutable memory.");
                OnLogOutput?.Invoke("Materialized paged disk store into mutable memory.");
            }
            catch (OperationCanceledException)
            {
                FailOperation("Materialize canceled. Store remains disk-paged read-only.");
                OnLogOutput?.Invoke("Materialize canceled; paged store retained.");
                await RefreshDiagnosticsAsync(CancellationToken.None);
            }
            catch (InsufficientMemoryException exception)
            {
                FailOperation("Materialize stopped: insufficient memory.");
                dialogService.ShowError(exception.Message);
                OnLogOutput?.Invoke($"Materialize stopped: {exception.Message}");
                await RefreshDiagnosticsAsync(CancellationToken.None);
            }
            catch (Exception exception)
            {
                FailOperation($"Store operation failed: {exception.Message}");
                dialogService.ShowError($"Store operation failed: {exception.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task RunStoreActionAsync(Func<CancellationToken, IProgress<StoreOperationProgressDto>?, Task> action,
            string operationLabel, string logSuccess, CancellationToken cancellationToken)
        {
            IsBusy = true;
            StartOperation(operationLabel);
            try
            {
                await action(cancellationToken, CreateStoreProgress());
                await RefreshDiagnosticsAsync(cancellationToken);
                CompleteOperation(logSuccess);
                OnLogOutput?.Invoke(logSuccess);
            }
            catch (OperationCanceledException)
            {
                FailOperation("Store operation canceled.");
                OnLogOutput?.Invoke("Store operation canceled.");
                await RefreshDiagnosticsAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                FailOperation($"Store operation failed: {ex.Message}");
                dialogService.ShowError($"Store operation failed: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }

        private static string FormatBytes(long bytes)
        {
            const double Kb = 1024.0;
            const double Mb = Kb * 1024.0;
            const double Gb = Mb * 1024.0;
            if (bytes >= Gb) return $"{bytes / Gb:F1} GB";
            if (bytes >= Mb) return $"{bytes / Mb:F1} MB";
            if (bytes >= Kb) return $"{bytes / Kb:F1} KB";
            return $"{bytes} bytes";
        }

        private void StartOperation(string status)
        {
            OperationStatus = status;
            OperationProgressPercent = 0;
        }

        private void CompleteOperation(string status)
        {
            OperationStatus = status;
            OperationProgressPercent = 100;
        }

        private void FailOperation(string status)
        {
            OperationStatus = status;
        }

        private IProgress<StoreOperationProgressDto> CreateStoreProgress()
        {
            return new InlineProgress<StoreOperationProgressDto>(update =>
            {
                dispatcherService.Invoke(() =>
                {
                    if (!IsBusy) return;
                    if (update.Percent < OperationProgressPercent) return;
                    OperationProgressPercent = Math.Clamp(update.Percent, 0, 100);
                    if (!string.IsNullOrWhiteSpace(update.Stage)) OperationStatus = update.Stage;
                });
            });
        }

        private async Task RefreshDiagnosticsAsync(CancellationToken cancellationToken)
        {
            try
            {
                var diag = await engineService.GetDiagnosticsAsync(cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    StorageMode = diag.StorageMode;
                    DiagnosticsSummary = $"Mode: {diag.StorageMode} | Format v{diag.FormatVersion} | Partitions: {diag.PartitionCount} | Records: {diag.TotalRecords:N0} | Hits: {diag.CacheHits:N0} | Misses: {diag.CacheMisses:N0}"
                        + (diag.LastError is not null ? $" | Error: {diag.LastError}" : string.Empty);

                    Partitions.Clear();
                    if (diag.Partitions is not null)
                    {
                        foreach (var row in diag.Partitions)
                        {
                            Partitions.Add(row);
                        }
                    }
                });
            }
            catch
            {
                DiagnosticsSummary = "Diagnostics unavailable.";
            }
        }

        private sealed class InlineProgress<T> : IProgress<T>
        {
            private readonly Action<T> report;

            internal InlineProgress(Action<T> report) => this.report = report;

            public void Report(T value) => report(value);
        }
    }
}
