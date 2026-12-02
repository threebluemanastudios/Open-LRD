using System;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.ViewModels.Tools
{
    /// <summary>
    /// ViewModel for direct multiline text staging into the knowledge graph.
    /// </summary>
    public class DirectIngestionViewModel : ObservableObject
    {
        private readonly ICoreEngineService engineService;
        private readonly IDialogService dialogService;
        private readonly IDispatcherService dispatcherService;
        private readonly TopicSelectionViewModel topicSelection;

        private string inputText = string.Empty;
        private bool isDryRun;
        private string statusMessage = "Ready (up to 1,000 characters).";
        private bool isBusy;

        /// <summary>Action invoked when a report line is logged.</summary>
        public Action<string>? OnLogOutput { get; set; }

        /// <summary>Gets or sets the raw text input to ingest.</summary>
        public string InputText
        {
            get => inputText;
            set
            {
                if (SetProperty(ref inputText, value))
                {
                    OnPropertyChanged(nameof(CharacterCountText));
                    IngestDirectCommand.RaiseCanExecuteChanged();
                    ClearTextCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets character count indicator.</summary>
        public string CharacterCountText => $"{InputText?.Length ?? 0} / 1,000 chars";

        /// <summary>Gets or sets whether this direct text run is a dry run.</summary>
        public bool IsDryRun
        {
            get => isDryRun;
            set => SetProperty(ref isDryRun, value);
        }

        /// <summary>Gets the current status report for direct text ingestion.</summary>
        public string StatusMessage
        {
            get => statusMessage;
            private set => SetProperty(ref statusMessage, value);
        }

        /// <summary>Gets whether direct text ingestion is actively executing.</summary>
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value))
                {
                    IngestDirectCommand.RaiseCanExecuteChanged();
                    ClearTextCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the command to ingest or preview direct text.</summary>
        public AsyncRelayCommand IngestDirectCommand { get; }

        /// <summary>Gets the command to clear the direct text input.</summary>
        public RelayCommand ClearTextCommand { get; }

        /// <summary>Creates a new instance of <see cref="DirectIngestionViewModel"/>.</summary>
        public DirectIngestionViewModel(
            ICoreEngineService engineService,
            IDialogService dialogService,
            IDispatcherService dispatcherService,
            TopicSelectionViewModel topicSelection)
        {
            this.engineService = engineService ?? throw new ArgumentNullException(nameof(engineService));
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            this.dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));
            this.topicSelection = topicSelection ?? throw new ArgumentNullException(nameof(topicSelection));

            IngestDirectCommand = new AsyncRelayCommand(IngestDirectAsync, () => !string.IsNullOrWhiteSpace(InputText) && !IsBusy);
            ClearTextCommand = new RelayCommand(() => { InputText = string.Empty; StatusMessage = "Cleared."; }, () => !string.IsNullOrEmpty(InputText) && !IsBusy);
        }

        private async Task IngestDirectAsync(CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(InputText))
            {
                StatusMessage = "Enter some text first.";
                return;
            }

            if (InputText.Length > 1000)
            {
                StatusMessage = "Direct text exceeds the 1,000 characters limit.";
                return;
            }

            if (!topicSelection.ValidateTopic())
            {
                StatusMessage = $"Direct text failed: {topicSelection.ValidationError}";
                return;
            }

            IsBusy = true;
            StatusMessage = "Processing text sentences...";

            try
            {
                var result = await engineService.IngestDirectTextAsync(
                    InputText,
                    topicSelection.ResolvedTopicId,
                    IsDryRun,
                    cancellationToken);

                await dispatcherService.InvokeAsync(() =>
                {
                    if (IsDryRun)
                    {
                        StatusMessage = $"Dry run: {result.SentenceCount} sentence(s) previewed.";
                        OnLogOutput?.Invoke($"Direct text dry run.\nSentences: {result.SentenceCount}\nIngested: 0");
                    }
                    else
                    {
                        StatusMessage = $"{result.SentenceCount} sentence(s): {result.IngestedCount} ingested.";
                        OnLogOutput?.Invoke($"Direct text ingested.\nSentences: {result.SentenceCount}\nIngested: {result.IngestedCount}\nConversation: {result.ConversationId}\nProvenance target: {result.SourceId?.ToString() ?? "(none)"}");
                    }
                });
            }
            catch (Exception ex)
            {
                StatusMessage = $"Direct text error: {ex.Message}";
                dialogService.ShowError($"Error processing direct text: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
