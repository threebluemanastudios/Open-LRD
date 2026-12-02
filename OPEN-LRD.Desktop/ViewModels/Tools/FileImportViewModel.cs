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
    /// ViewModel for file ingestion with format detection, chunk progress tracking, and cooperative cancellation.
    /// </summary>
    public class FileImportViewModel : ObservableObject
    {
        private readonly ICoreEngineService engineService;
        private readonly IDialogService dialogService;
        private readonly IDispatcherService dispatcherService;
        private readonly TopicSelectionViewModel topicSelection;

        private string filePath = string.Empty;
        private string sourceIdText = string.Empty;
        private string formatOverride = "Auto-Detect";
        private string detectedFormatText = "(choose a file)";
        private string maxFileMb = "500";
        private string maxChunks = "10000";
        private bool isDryRun;
        private double progressPercent;
        private string statusMessage = "Ready. 0 records.";
        private bool isBusy;

        /// <summary>Action invoked when a report line is logged.</summary>
        public Action<string>? OnLogOutput { get; set; }

        /// <summary>Gets supported file format options.</summary>
        public ObservableCollection<string> AvailableFormats { get; } = new()
        {
            "Auto-Detect",
            "Plain Text",
            "CSV",
            "JSON",
            "XML"
        };

        /// <summary>Gets or sets the selected input file path.</summary>
        public string FilePath
        {
            get => filePath;
            set
            {
                if (SetProperty(ref filePath, value))
                {
                    UpdateDetectedFormat();
                    ImportFileCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets or sets the explicit Source GUID override.</summary>
        public string SourceIdText
        {
            get => sourceIdText;
            set => SetProperty(ref sourceIdText, value);
        }

        /// <summary>Gets or sets the manual format override (Auto-Detect, Plain Text, CSV, JSON, XML).</summary>
        public string FormatOverride
        {
            get => formatOverride;
            set
            {
                if (SetProperty(ref formatOverride, value))
                {
                    UpdateDetectedFormat();
                }
            }
        }

        /// <summary>Gets the human-readable detected format indicator.</summary>
        public string DetectedFormatText
        {
            get => detectedFormatText;
            private set => SetProperty(ref detectedFormatText, value);
        }

        /// <summary>Gets or sets the maximum file size limit in megabytes.</summary>
        public string MaxFileMb
        {
            get => maxFileMb;
            set => SetProperty(ref maxFileMb, value);
        }

        /// <summary>Gets or sets the maximum chunk count limit.</summary>
        public string MaxChunks
        {
            get => maxChunks;
            set => SetProperty(ref maxChunks, value);
        }

        /// <summary>Gets or sets whether this import is a read-only dry run.</summary>
        public bool IsDryRun
        {
            get => isDryRun;
            set => SetProperty(ref isDryRun, value);
        }

        /// <summary>Gets the current progress bar percentage [0, 100].</summary>
        public double ProgressPercent
        {
            get => progressPercent;
            private set => SetProperty(ref progressPercent, value);
        }

        /// <summary>Gets the current status message line.</summary>
        public string StatusMessage
        {
            get => statusMessage;
            private set => SetProperty(ref statusMessage, value);
        }

        /// <summary>Gets whether an import is actively executing.</summary>
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value))
                {
                    ImportFileCommand.RaiseCanExecuteChanged();
                    BrowseFileCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the command to open a file picker dialog.</summary>
        public RelayCommand BrowseFileCommand { get; }

        /// <summary>Gets the command to begin importing the chosen file.</summary>
        public AsyncRelayCommand ImportFileCommand { get; }

        /// <summary>Creates a new instance of <see cref="FileImportViewModel"/>.</summary>
        public FileImportViewModel(
            ICoreEngineService engineService,
            IDialogService dialogService,
            IDispatcherService dispatcherService,
            TopicSelectionViewModel topicSelection)
        {
            this.engineService = engineService ?? throw new ArgumentNullException(nameof(engineService));
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            this.dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));
            this.topicSelection = topicSelection ?? throw new ArgumentNullException(nameof(topicSelection));

            BrowseFileCommand = new RelayCommand(BrowseFile, () => !IsBusy);
            ImportFileCommand = new AsyncRelayCommand(ImportFileAsync, () => !IsBusy);
        }

        private void UpdateDetectedFormat()
        {
            if (string.IsNullOrWhiteSpace(FilePath))
            {
                DetectedFormatText = FormatOverride == "Auto-Detect" ? "(choose a file)" : $"{FormatOverride} (override)";
                return;
            }

            string ext = Path.GetExtension(FilePath).ToLowerInvariant();
            string suggested = ext switch
            {
                ".csv" => "CSV",
                ".json" => "JSON",
                ".xml" => "XML",
                ".txt" or ".md" or ".log" => "Plain Text",
                _ => "Plain Text / Grid"
            };

            DetectedFormatText = FormatOverride == "Auto-Detect" || FormatOverride == suggested
                ? suggested
                : $"{FormatOverride} (override; extension suggests {suggested})";
        }

        private void BrowseFile()
        {
            const string filter = "Supported data files (*.txt;*.md;*.log;*.csv;*.json;*.xml)|*.txt;*.md;*.log;*.csv;*.json;*.xml|All files (*.*)|*.*";
            string? selected = dialogService.OpenFileDialog(filter);
            if (!string.IsNullOrEmpty(selected))
            {
                FilePath = selected;
            }
        }

        private async Task ImportFileAsync(CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(FilePath))
            {
                StatusMessage = "Choose a text file first.";
                return;
            }

            if (!File.Exists(FilePath))
            {
                StatusMessage = "The selected text file no longer exists.";
                return;
            }

            Guid? sourceGuid = null;
            if (!string.IsNullOrWhiteSpace(SourceIdText))
            {
                if (!Guid.TryParse(SourceIdText, out Guid parsedSource) || parsedSource == Guid.Empty)
                {
                    StatusMessage = "Source ID must be a non-empty GUID, or blank.";
                    return;
                }
                sourceGuid = parsedSource;
            }

            if (!topicSelection.ValidateTopic())
            {
                StatusMessage = $"Text import failed: {topicSelection.ValidationError}";
                return;
            }

            if (!long.TryParse(MaxFileMb, out long mb) || mb <= 0)
            {
                StatusMessage = "Max file MB must be a positive whole number.";
                return;
            }

            if (!int.TryParse(MaxChunks, out int chunks) || chunks <= 0)
            {
                StatusMessage = "Max chunks must be a positive whole number.";
                return;
            }

            IsBusy = true;
            ProgressPercent = 0;
            StatusMessage = "Starting import...";

            bool activeOperation = true;
            var progress = new Progress<ImportProgressDto>(report =>
            {
                dispatcherService.Invoke(() =>
                {
                    if (activeOperation)
                    {
                        ProgressPercent = report.PercentComplete;
                        StatusMessage = report.StatusMessage;
                    }
                });
            });

            var options = new ImportOptionsDto(
                MaxFileMegabytes: mb,
                MaxChunks: chunks,
                IsDryRun: IsDryRun,
                SourceId: sourceGuid,
                GroupId: topicSelection.ResolvedGroupId,
                TopicId: topicSelection.ResolvedTopicId,
                FileFormatOverride: FormatOverride == "Auto-Detect" ? null : FormatOverride);

            try
            {
                var result = await engineService.IngestFileTextAsync(FilePath, options, progress, cancellationToken);
                activeOperation = false;
                await dispatcherService.InvokeAsync(() =>
                {
                    ProgressPercent = 100.0;
                    if (IsDryRun)
                    {
                        StatusMessage = $"Dry run: {result.TotalChunks} chunk(s) previewed.";
                        OnLogOutput?.Invoke($"Text import dry run.\nFile: {FilePath}\nFormat: {DetectedFormatText}\nChunks: {result.TotalChunks}\nProcessed: 0");
                    }
                    else
                    {
                        StatusMessage = $"Processed {result.ProcessedChunks} of {result.TotalChunks} chunk(s): {result.Ingested} ingested, {result.Unsupported} unsupported, {result.Failed} failed.";
                        OnLogOutput?.Invoke($"Text import complete.\nFile: {FilePath}\nFormat: {DetectedFormatText}\nChunks: {result.TotalChunks}\nProcessed: {result.ProcessedChunks}\nIngested: {result.Ingested}\nUnsupported: {result.Unsupported}\nFailed: {result.Failed}\nConversation: {result.ConversationId}");
                    }
                });
            }
            catch (OperationCanceledException)
            {
                activeOperation = false;
                StatusMessage = "Import cancelled.";
                OnLogOutput?.Invoke($"The import was cancelled; processed chunks remain.\nFile: {FilePath}");
                throw;
            }
            catch (Exception ex)
            {
                activeOperation = false;
                StatusMessage = $"Text import failed: {ex.Message}";
                dialogService.ShowError($"File import failed: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
