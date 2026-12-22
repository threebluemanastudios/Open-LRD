using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;
using OPEN_LRD.Reasoning;

namespace OPEN_LRD.Desktop.ViewModels.Workbench
{
    /// <summary>
    /// ViewModel for Tab 4: Direct Single-Turn general prompts using the loaded .a12 model
    /// with batched prefill, OutputGate token checking, and live token streaming (without I_R/I_S RC templates).
    /// </summary>
    public class DirectPromptViewModel : ObservableObject, IDisposable
    {
        private readonly ICoreEngineService engineService;
        private readonly IDialogService dialogService;
        private readonly IDispatcherService dispatcherService;
        private readonly SessionHistoryViewModel sessionHistory;
        private readonly Action engineStateChangedHandler;

        private string promptText = "Hello! Briefly introduce yourself.";
        private string maxTokensText = "128";
        private string temperatureText = "0.7";
        private string topPText = "0.8";
        private string seedText = "1";
        private bool useChatTemplate = true;
        private string selectedPromptTemplateId = "chat";
        private bool stopAtUrls;
        private bool groundWithCoreKnowledge;
        private bool includeUntrustedStagedText;
        private string modelStatus = "No .a12 model loaded";
        private string statusMessage = "Uses the .a12 model loaded in Tab 3 for single-turn prompts without the RC math template.";
        private bool isBusy;

        /// <summary>Callback invoked as live tokens stream into DetailedAnswer.</summary>
        public Action<string, string>? OnStreamProgress { get; set; }

        /// <summary>Callback invoked when Direct Single-Turn generation completes or is blocked.</summary>
        public Action<QueryAnswerResultDto>? OnCompleted { get; set; }

        /// <summary>Gets or sets the general prompt text (trimmed before execution).</summary>
        public string PromptText
        {
            get => promptText;
            set
            {
                if (SetProperty(ref promptText, value))
                {
                    SendPromptCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets or sets maximum completion tokens to generate.</summary>
        public string MaxTokensText
        {
            get => maxTokensText;
            set => SetProperty(ref maxTokensText, value);
        }

        /// <summary>Gets or sets sampling temperature.</summary>
        public string TemperatureText
        {
            get => temperatureText;
            set => SetProperty(ref temperatureText, value);
        }

        /// <summary>Gets or sets nucleus sampling top-p.</summary>
        public string TopPText
        {
            get => topPText;
            set => SetProperty(ref topPText, value);
        }

        /// <summary>Gets or sets deterministic PRNG seed.</summary>
        public string SeedText
        {
            get => seedText;
            set => SetProperty(ref seedText, value);
        }

        /// <summary>Gets the Chat/Code direct-prompt template choices.</summary>
        public IReadOnlyList<PromptTemplateChoiceDto> PromptTemplateChoices { get; } =
            PromptTemplates.All
                .Where(entry => entry.Id is "chat" or "code")
                .Select(entry => new PromptTemplateChoiceDto(entry.Id, DescribeTemplate(entry), entry.Category))
                .ToArray();

        private static string DescribeTemplate(PromptTemplateEntry entry) => entry.Id switch
        {
            "code" => "Code (One Python Block)",
            _ => "Chat (Free-form)",
        };

        /// <summary>Gets or sets the selected direct-prompt template id (chat or code).</summary>
        public string SelectedPromptTemplateId
        {
            get => selectedPromptTemplateId;
            set
            {
                if (!SetProperty(ref selectedPromptTemplateId, value)) return;
                if (string.Equals(value, PromptTemplates.Code.Id, StringComparison.Ordinal))
                {
                    TemperatureText = "0.15";
                    TopPText = "0.9";
                    MaxTokensText = "500";
                    UseChatTemplate = true;
                }
            }
        }

        /// <summary>Gets or sets whether optional URL stop sequences are enabled for Code mode.</summary>
        public bool StopAtUrls
        {
            get => stopAtUrls;
            set => SetProperty(ref stopAtUrls, value);
        }

        /// <summary>Gets or sets whether to wrap input with the tokenizer's chat template (Phi or ChatML) when supported.</summary>
        public bool UseChatTemplate
        {
            get => useChatTemplate;
            set => SetProperty(ref useChatTemplate, value);
        }

        /// <summary>Gets or sets whether trusted core context is retrieved before generation.</summary>
        public bool GroundWithCoreKnowledge
        {
            get => groundWithCoreKnowledge;
            set => SetProperty(ref groundWithCoreKnowledge, value);
        }

        /// <summary>Gets or sets whether explicitly labelled staged text may also be retrieved.</summary>
        public bool IncludeUntrustedStagedText
        {
            get => includeUntrustedStagedText;
            set => SetProperty(ref includeUntrustedStagedText, value);
        }

        /// <summary>Gets shared loaded .a12 model summary.</summary>
        public string ModelStatus
        {
            get => modelStatus;
            private set => SetProperty(ref modelStatus, value);
        }

        /// <summary>Gets live status line for Direct Single-Turn runs.</summary>
        public string StatusMessage
        {
            get => statusMessage;
            private set => SetProperty(ref statusMessage, value);
        }

        /// <summary>Gets whether generation is actively running.</summary>
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value))
                {
                    SendPromptCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets command to run Direct Single-Turn generation (with CancelCommand).</summary>
        public AsyncRelayCommand SendPromptCommand { get; }

        /// <summary>Creates a new <see cref="DirectPromptViewModel"/>.</summary>
        public DirectPromptViewModel(
            ICoreEngineService engineService,
            IDialogService dialogService,
            IDispatcherService dispatcherService,
            SessionHistoryViewModel sessionHistory)
        {
            this.engineService = engineService ?? throw new ArgumentNullException(nameof(engineService));
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            this.dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));
            this.sessionHistory = sessionHistory ?? throw new ArgumentNullException(nameof(sessionHistory));

            SendPromptCommand = new AsyncRelayCommand(SendPromptAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(PromptText));

            ModelStatus = engineService.LoadedModelSummary;
            engineStateChangedHandler = () =>
            {
                dispatcherService.Invoke(() =>
                {
                    ModelStatus = this.engineService.LoadedModelSummary;
                    SendPromptCommand.RaiseCanExecuteChanged();
                });
            };
            this.engineService.StateChanged += engineStateChangedHandler;
        }

        /// <summary>Detaches service event handlers and cancels running generation when the Workbench closes.</summary>
        public void Dispose()
        {
            // Cancelling releases the run's hold on the engine gate, so the model can be reused by the next window.
            SendPromptCommand.Cancel();
            engineService.StateChanged -= engineStateChangedHandler;
            GC.SuppressFinalize(this);
        }

        private IReadOnlyList<string> BuildStopSequences()
        {
            if (!string.Equals(SelectedPromptTemplateId, PromptTemplates.Code.Id, StringComparison.Ordinal))
                return Array.Empty<string>();
            var sequences = new List<string>(PromptTemplates.CodeStopSequences);
            if (StopAtUrls) sequences.AddRange(PromptTemplates.UrlStopSequences);
            return sequences;
        }

        private async Task SendPromptAsync(CancellationToken cancellationToken)
        {
            string trimmed = PromptText?.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(trimmed))
            {
                StatusMessage = "Enter a non-empty prompt first.";
                return;
            }
            if (!int.TryParse(MaxTokensText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxTok) || maxTok < 1)
            {
                StatusMessage = "Max Tokens must be >= 1.";
                return;
            }
            if (!double.TryParse(TemperatureText, NumberStyles.Float, CultureInfo.InvariantCulture, out double temp) || !double.IsFinite(temp) || temp <= 0.0)
            {
                StatusMessage = "Temperature must be > 0.";
                return;
            }
            if (!double.TryParse(TopPText, NumberStyles.Float, CultureInfo.InvariantCulture, out double topP) || !double.IsFinite(topP) || topP <= 0.0 || topP > 1.0)
            {
                StatusMessage = "Top-P must be in (0, 1].";
                return;
            }
            if (!ulong.TryParse(SeedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong seed))
            {
                StatusMessage = "Seed must be a non-negative integer.";
                return;
            }

            IsBusy = true;
            StatusMessage = "Prefilling prompt...";

            await dispatcherService.InvokeAsync(() =>
            {
                sessionHistory.Clear();
                sessionHistory.AddTurn(new TurnDisplayRow(1, "User", trimmed, DateTime.UtcNow));
            });

            bool activeRun = true;
            var progress = new Progress<InferenceStreamUpdateDto>(update =>
            {
                dispatcherService.Invoke(() =>
                {
                    if (!activeRun) return;
                    StatusMessage = update.StatusLine;
                    OnStreamProgress?.Invoke(update.StatusLine, update.LiveTranscript);

                    if (update.CompletedTurn is { } doneTurn)
                    {
                        sessionHistory.AddTurn(doneTurn);
                    }
                });
            });

            try
            {
                var opts = new DirectPromptOptionsDto(maxTok, temp, topP, seed, UseChatTemplate,
                    GroundWithCoreKnowledge, IncludeUntrustedStagedText, SelectedPromptTemplateId, BuildStopSequences());
                var result = await engineService.RunDirectPromptAsync(trimmed, opts, progress, cancellationToken);
                activeRun = false;
                await dispatcherService.InvokeAsync(() =>
                {
                    sessionHistory.Clear();
                    sessionHistory.AddTurns(result.Turns);

                    StatusMessage = result.IsBlocked
                        ? $"Blocked by OutputGate: {result.BlockReason}"
                        : result.StopReason == "repetition"
                            ? "Direct response stopped: repetition detected."
                            : result.StopReason == "stop-sequence"
                                ? "Direct response stopped: stop sequence reached."
                                : "Direct response complete.";

                    OnCompleted?.Invoke(result);
                });
            }
            catch (OperationCanceledException)
            {
                activeRun = false;
                StatusMessage = "Direct prompt cancelled.";
                throw;
            }
            catch (Exception ex)
            {
                activeRun = false;
                StatusMessage = $"Direct prompt failed: {ex.Message}";
                dialogService.ShowError(StatusMessage);
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
