using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Reasoning;

namespace OPEN_LRD.Desktop.ViewModels.Workbench
{
    /// <summary>
    /// ViewModel for Tab 3 (strictly RcDecoder-only): .a12 WeightFile + .lora management,
    /// multi-turn Reasoning Cache (I_R / I_S) execution with live token &amp; turn streaming, and StageRcAnswer.
    /// </summary>
    public class RcReasoningViewModel : ObservableObject, IDisposable
    {
        private readonly ICoreEngineService engineService;
        private readonly IDialogService dialogService;
        private readonly IDispatcherService dispatcherService;
        private readonly SessionHistoryViewModel sessionHistory;
        private readonly Action engineStateChangedHandler;

        private string modelFilePath = string.Empty;
        private string loraFilePath = string.Empty;
        private string modelStatus = "No .a12 model loaded";
        private string problemPrompt = "What is 17 * 23? Think step by step.";
        private string maxTurnsText = "2";
        private string reasoningLimitText = "128";
        private string summaryLimitText = "64";
        private string seedText = "1";
        private string selectedPromptTemplateId = "paper";
        private bool autoStageAnswer;
        private bool autoSyncVocabularyToGraphOnLoad;
        private bool groundWithCoreKnowledge;
        private bool includeUntrustedStagedText;
        private bool enableKnowledgeTools;
        private bool enableTrustTools;
        private bool enableStageTools;
        private bool enableCodingTools;
        private bool enableCodingWrites;
        private bool enableScratchpadTool;
        private string codingWorkspacePath = string.Empty;
        private Guid? lastSessionId;
        private string lastExtractedAnswer = string.Empty;
        private string statusMessage = "Load a converted .a12 weight file (weights & BPE vocab stay in flat SIMD buffers; stage \\boxed{} answers to add graph nodes).";
        private double operationProgressPercent;
        private string operationStatus = "Idle";
        private bool isOperationProgressVisible;
        private bool isBusy;

        /// <summary>Callback invoked as live tokens stream so DetailedAnswer updates in real time.</summary>
        public Action<string, string>? OnStreamProgress { get; set; }

        /// <summary>Callback invoked when an RC run finishes or triggers OutputGate.</summary>
        public Action<QueryAnswerResultDto>? OnRcCompleted { get; set; }

        /// <summary>Gets or sets the .a12 weight file path.</summary>
        public string ModelFilePath
        {
            get => modelFilePath;
            set
            {
                if (SetProperty(ref modelFilePath, value))
                {
                    LoadModelCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets or sets the optional .lora adapter file path.</summary>
        public string LoraFilePath
        {
            get => loraFilePath;
            set
            {
                if (SetProperty(ref loraFilePath, value))
                {
                    AttachLoraCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets human-readable status of the loaded model and adapter.</summary>
        public string ModelStatus
        {
            get => modelStatus;
            private set => SetProperty(ref modelStatus, value);
        }

        /// <summary>Gets or sets the math/reasoning problem prompt for RcDecoder.</summary>
        public string ProblemPrompt
        {
            get => problemPrompt;
            set
            {
                if (SetProperty(ref problemPrompt, value))
                {
                    RunRcCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets or sets MaxTurns.</summary>
        public string MaxTurnsText
        {
            get => maxTurnsText;
            set => SetProperty(ref maxTurnsText, value);
        }

        /// <summary>Gets or sets ReasoningTokenLimit (H_R).</summary>
        public string ReasoningLimitText
        {
            get => reasoningLimitText;
            set => SetProperty(ref reasoningLimitText, value);
        }

        /// <summary>Gets or sets SummaryTokenLimit (H_S).</summary>
        public string SummaryLimitText
        {
            get => summaryLimitText;
            set => SetProperty(ref summaryLimitText, value);
        }

        /// <summary>Gets or sets RNG seed.</summary>
        public string SeedText
        {
            get => seedText;
            set => SetProperty(ref seedText, value);
        }

        /// <summary>Gets the selectable prompt templates, in registry order.</summary>
        public IReadOnlyList<PromptTemplateChoiceDto> PromptTemplateChoices { get; } =
            PromptTemplates.All.Select(entry => new PromptTemplateChoiceDto(
                entry.Id,
                DescribeTemplate(entry),
                entry.Category)).ToArray();

        private static string DescribeTemplate(PromptTemplateEntry entry) => entry.Id switch
        {
            "paper" => "Word Problem (Default)",
            "word" => "Word Problem (No Tools)",
            "math" => "Math Problem (Symbolic Tools)",
            "physics" => "Physics Problem (Simulation Tools)",
            "chat" => "Chat (Free-form)",
            _ => char.ToUpperInvariant(entry.Category[0]) + entry.Category[1..]
        };

        /// <summary>Gets or sets the selected prompt-template id recorded in the RC run options.</summary>
        public string SelectedPromptTemplateId
        {
            get => selectedPromptTemplateId;
            set => SetProperty(ref selectedPromptTemplateId, value);
        }

        /// <summary>Gets or sets whether a final \boxed{} answer is automatically staged into Core.</summary>
        public bool AutoStageAnswer
        {
            get => autoStageAnswer;
            set => SetProperty(ref autoStageAnswer, value);
        }

        /// <summary>Gets or sets whether loading a model also imports its vocabulary into the mutable graph for this Workbench session.</summary>
        public bool AutoSyncVocabularyToGraphOnLoad
        {
            get => autoSyncVocabularyToGraphOnLoad;
            set => SetProperty(ref autoSyncVocabularyToGraphOnLoad, value);
        }

        /// <summary>Gets or sets whether trusted core context is retrieved before the run.</summary>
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

        /// <summary>Gets or sets whether allowlisted knowledge, math, and simulation tools are available mid-run.</summary>
        public bool EnableKnowledgeTools
        {
            get => enableKnowledgeTools;
            set => SetProperty(ref enableKnowledgeTools, value);
        }

        /// <summary>Gets or sets whether consensus-backed dictionary trust tools are available mid-run.</summary>
        public bool EnableTrustTools
        {
            get => enableTrustTools;
            set => SetProperty(ref enableTrustTools, value);
        }

        /// <summary>Gets or sets whether staged dictionary add/edit tools are available mid-run.</summary>
        public bool EnableStageTools
        {
            get => enableStageTools;
            set => SetProperty(ref enableStageTools, value);
        }

        /// <summary>Gets or sets whether read-only coding workspace tools are available mid-run.</summary>
        public bool EnableCodingTools
        {
            get => enableCodingTools;
            set => SetProperty(ref enableCodingTools, value);
        }

        /// <summary>Gets or sets the operator-selected coding workspace root.</summary>
        public string CodingWorkspacePath
        {
            get => codingWorkspacePath;
            set => SetProperty(ref codingWorkspacePath, value);
        }

        /// <summary>Gets or sets whether approved coding writes are available mid-run.</summary>
        public bool EnableCodingWrites
        {
            get => enableCodingWrites;
            set => SetProperty(ref enableCodingWrites, value);
        }

        /// <summary>Gets or sets whether the per-run RC scratchpad tool is available mid-run.</summary>
        public bool EnableScratchpadTool
        {
            get => enableScratchpadTool;
            set => SetProperty(ref enableScratchpadTool, value);
        }

        /// <summary>Gets the status message for RC operations.</summary>
        public string StatusMessage
        {
            get => statusMessage;
            private set => SetProperty(ref statusMessage, value);
        }

        /// <summary>Gets the current model-load or vocabulary-sync percentage.</summary>
        public double OperationProgressPercent
        {
            get => operationProgressPercent;
            private set => SetProperty(ref operationProgressPercent, Math.Clamp(value, 0, 100));
        }

        /// <summary>Gets the current model-load or vocabulary-sync stage label.</summary>
        public string OperationStatus
        {
            get => operationStatus;
            private set => SetProperty(ref operationStatus, value);
        }

        /// <summary>Gets whether the determinate model-load/vocabulary-sync progress bar should be visible.</summary>
        public bool IsOperationProgressVisible
        {
            get => isOperationProgressVisible;
            private set => SetProperty(ref isOperationProgressVisible, value);
        }

        /// <summary>Gets whether a model load or RC run is active.</summary>
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value))
                {
                    NotifyCommands();
                }
            }
        }

        /// <summary>Gets command to browse for an .a12 file.</summary>
        public RelayCommand BrowseModelCommand { get; }

        /// <summary>Gets command to load the .a12 model file.</summary>
        public AsyncRelayCommand LoadModelCommand { get; }

        /// <summary>Gets command to import the loaded model vocabulary and BPE merges into the trusted graph.</summary>
        public AsyncRelayCommand ImportVocabularyCommand { get; }

        /// <summary>Gets command to unload the .a12 model file.</summary>
        public RelayCommand UnloadModelCommand { get; }

        /// <summary>Gets command to browse for a .lora file.</summary>
        public RelayCommand BrowseLoraCommand { get; }

        /// <summary>Gets command to select the read-only coding workspace root.</summary>
        public RelayCommand BrowseCodingWorkspaceCommand { get; }

        /// <summary>Gets command to attach the .lora adapter.</summary>
        public AsyncRelayCommand AttachLoraCommand { get; }

        /// <summary>Gets command to detach any attached .lora adapter.</summary>
        public RelayCommand DetachLoraCommand { get; }

        /// <summary>Gets command to run multi-turn RcDecoder inference (with CancelCommand).</summary>
        public AsyncRelayCommand RunRcCommand { get; }

        /// <summary>Gets command to manually stage the last extracted answer via StageRcAnswer.</summary>
        public AsyncRelayCommand StageLastAnswerCommand { get; }

        /// <summary>Creates a new <see cref="RcReasoningViewModel"/>.</summary>
        public RcReasoningViewModel(
            ICoreEngineService engineService,
            IDialogService dialogService,
            IDispatcherService dispatcherService,
            SessionHistoryViewModel sessionHistory)
        {
            this.engineService = engineService ?? throw new ArgumentNullException(nameof(engineService));
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            this.dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));
            this.sessionHistory = sessionHistory ?? throw new ArgumentNullException(nameof(sessionHistory));

            BrowseModelCommand = new RelayCommand(() =>
            {
                string? p = dialogService.OpenFileDialog("A1.2 Weight Files (*.a12)|*.a12|All files (*.*)|*.*", ".a12");
                if (!string.IsNullOrEmpty(p)) ModelFilePath = p;
            }, () => !IsBusy);

            LoadModelCommand = new AsyncRelayCommand(LoadModelAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(ModelFilePath));
            ImportVocabularyCommand = new AsyncRelayCommand(
                ImportVocabularyAsync,
                () => !IsBusy && engineService.IsModelLoaded && engineService.IsMutableStorage);
            UnloadModelCommand = new RelayCommand(UnloadModel, () => !IsBusy && engineService.IsModelLoaded &&
                !engineService.HasActiveLiveReasoningSession);

            BrowseLoraCommand = new RelayCommand(() =>
            {
                string? p = dialogService.OpenFileDialog("LoRA Adapter Files (*.lora)|*.lora|All files (*.*)|*.*", ".lora");
                if (!string.IsNullOrEmpty(p)) LoraFilePath = p;
            }, () => !IsBusy);

            BrowseCodingWorkspaceCommand = new RelayCommand(() =>
            {
                string? p = dialogService.OpenFolderDialog("Select read-only coding workspace");
                if (!string.IsNullOrEmpty(p)) CodingWorkspacePath = p;
            }, () => !IsBusy);

            AttachLoraCommand = new AsyncRelayCommand(AttachLoraAsync, () => !IsBusy && engineService.IsModelLoaded &&
                !engineService.HasActiveLiveReasoningSession && !string.IsNullOrWhiteSpace(LoraFilePath));
            DetachLoraCommand = new RelayCommand(DetachLora, () => !IsBusy && engineService.IsModelLoaded &&
                !engineService.HasActiveLiveReasoningSession);

            RunRcCommand = new AsyncRelayCommand(RunRcAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(ProblemPrompt));
            StageLastAnswerCommand = new AsyncRelayCommand(StageLastAnswerAsync, () => !IsBusy && lastSessionId.HasValue && !string.IsNullOrWhiteSpace(lastExtractedAnswer));

            ModelStatus = engineService.LoadedModelSummary;
            engineStateChangedHandler = () =>
            {
                dispatcherService.Invoke(() =>
                {
                    ModelStatus = this.engineService.LoadedModelSummary;
                    NotifyCommands();
                });
            };
            this.engineService.StateChanged += engineStateChangedHandler;
        }

        /// <summary>Detaches service event handlers and cancels running work when the Workbench closes.</summary>
        public void Dispose()
        {
            // Cancelling releases the run's hold on the engine gate, so the model can be reused by the next window.
            LoadModelCommand.Cancel();
            ImportVocabularyCommand.Cancel();
            AttachLoraCommand.Cancel();
            RunRcCommand.Cancel();
            StageLastAnswerCommand.Cancel();
            engineService.StateChanged -= engineStateChangedHandler;
            GC.SuppressFinalize(this);
        }

        private void NotifyCommands()
        {
            BrowseModelCommand?.RaiseCanExecuteChanged();
            LoadModelCommand?.RaiseCanExecuteChanged();
            ImportVocabularyCommand?.RaiseCanExecuteChanged();
            UnloadModelCommand?.RaiseCanExecuteChanged();
            BrowseLoraCommand?.RaiseCanExecuteChanged();
            BrowseCodingWorkspaceCommand?.RaiseCanExecuteChanged();
            AttachLoraCommand?.RaiseCanExecuteChanged();
            DetachLoraCommand?.RaiseCanExecuteChanged();
            RunRcCommand?.RaiseCanExecuteChanged();
            StageLastAnswerCommand?.RaiseCanExecuteChanged();
        }

        private async Task LoadModelAsync(CancellationToken cancellationToken)
        {
            IsBusy = true;
            bool expectsAutoSync = AutoSyncVocabularyToGraphOnLoad && engineService.IsMutableStorage;
            StartOperation("Loading .a12 weight file & verifying SHA-256 trailer...");
            try
            {
                double modelEndPercent = expectsAutoSync ? 60 : 100;
                await engineService.LoadModelWeightsAsync(ModelFilePath.Trim(), cancellationToken,
                    CreateModelLoadProgress(modelEndPercent));
                ModelStatus = engineService.LoadedModelSummary;
                if (!AutoSyncVocabularyToGraphOnLoad)
                {
                    CompleteOperation("Model loaded");
                    StatusMessage = $"Loaded {ModelStatus} (weights & BPE vocab reside in inference memory; stage RC answers to add graph nodes).";
                    return;
                }

                if (!engineService.IsMutableStorage)
                {
                    CompleteOperation("Model loaded; vocabulary sync skipped");
                    StatusMessage = $"Loaded {ModelStatus}; vocabulary auto-sync was skipped because the core is not mutable.";
                    return;
                }

                OperationStatus = "Auto-syncing vocabulary and BPE merges...";
                StatusMessage = $"Loaded {ModelStatus}; auto-syncing vocabulary and BPE merges...";
                bool autoSyncActive = true;
                try
                {
                    A12VocabImportResult result = await engineService.ImportLoadedModelVocabularyAsync(
                        CreateVocabularyProgress(() => autoSyncActive, 60, 100), cancellationToken);
                    autoSyncActive = false;
                    CompleteOperation("Model load and vocabulary sync complete");
                    StatusMessage = $"Loaded {ModelStatus}; auto-sync imported {result.TokensAdded:N0} tokens and " +
                                    $"added {result.LinksAdded:N0} merge links ({result.LinksSkipped:N0} reused/skipped).";
                }
                catch (OperationCanceledException)
                {
                    autoSyncActive = false;
                    OperationStatus = "Vocabulary auto-sync cancelled";
                    StatusMessage = $"Loaded {ModelStatus}; vocabulary auto-sync was cancelled and can be rerun safely.";
                }
                catch (Exception ex)
                {
                    autoSyncActive = false;
                    OperationStatus = "Vocabulary auto-sync failed";
                    StatusMessage = $"Loaded {ModelStatus}, but vocabulary auto-sync failed: {ex.Message}";
                    dialogService.ShowError(StatusMessage);
                }
            }
            catch (Exception ex)
            {
                OperationStatus = "Model load failed";
                StatusMessage = $"Model load failed: {ex.Message}";
                dialogService.ShowError(StatusMessage);
            }
            finally
            {
                IsBusy = false;
                IsOperationProgressVisible = false;
            }
        }

        private void UnloadModel()
        {
            engineService.UnloadModelWeights();
            ModelStatus = engineService.LoadedModelSummary;
            StatusMessage = "Model unloaded.";
            NotifyCommands();
        }

        private async Task ImportVocabularyAsync(CancellationToken cancellationToken)
        {
            IsBusy = true;
            StartOperation("Importing loaded .a12 vocabulary and BPE merges...");
            StatusMessage = "Importing loaded .a12 vocabulary and BPE merges into the trusted graph...";
            bool activeOperation = true;
            try
            {
                A12VocabImportResult result = await engineService.ImportLoadedModelVocabularyAsync(
                    CreateVocabularyProgress(() => activeOperation, 0, 100), cancellationToken);
                activeOperation = false;
                CompleteOperation("Vocabulary import complete");
                await dispatcherService.InvokeAsync(() =>
                {
                    StatusMessage = $"Vocabulary import complete: {result.TokenCount:N0} tokens " +
                                    $"({result.TokensAdded:N0} added, {result.TokensReused:N0} reused), " +
                                    $"{result.MergeCount:N0} merges ({result.LinksAdded:N0} links added, " +
                                    $"{result.LinksSkipped:N0} skipped).";
                });
            }
            catch (OperationCanceledException)
            {
                activeOperation = false;
                OperationStatus = "Vocabulary import cancelled";
                StatusMessage = "Vocabulary import cancelled; completed graph additions remain and a rerun is safe.";
                throw;
            }
            catch (Exception ex)
            {
                activeOperation = false;
                OperationStatus = "Vocabulary import failed";
                StatusMessage = $"Vocabulary import failed: {ex.Message}";
                dialogService.ShowError(StatusMessage);
            }
            finally
            {
                IsBusy = false;
                IsOperationProgressVisible = false;
            }
        }

        private IProgress<A12VocabImportProgress> CreateVocabularyProgress(Func<bool>? isActive = null,
            double startPercent = 0, double endPercent = 100)
        {
            return new Progress<A12VocabImportProgress>(report =>
            {
                dispatcherService.Invoke(() =>
                {
                    if (isActive is null || isActive())
                    {
                        string total = report.Total > 0 ? $"/{report.Total:N0}" : string.Empty;
                        OperationStatus = $"Importing {report.Phase}: {report.Completed:N0}{total}...";
                        double percent = ProgressPhaseMapping.Scale(
                            ProgressPhaseMapping.A12VocabImportPercent(report.Phase, report.Completed, report.Total),
                            startPercent, endPercent);
                        if (percent > OperationProgressPercent)
                            OperationProgressPercent = percent;
                    }
                });
            });
        }

        private IProgress<A12ModelLoadProgressDto> CreateModelLoadProgress(double endPercent)
        {
            return new Progress<A12ModelLoadProgressDto>(report =>
            {
                dispatcherService.Invoke(() =>
                {
                    if (!IsOperationProgressVisible) return;
                    OperationStatus = report.Stage;
                    double percent = ProgressPhaseMapping.Scale(report.Percent, 0, endPercent);
                    if (percent > OperationProgressPercent)
                        OperationProgressPercent = percent;
                });
            });
        }

        private void StartOperation(string status)
        {
            OperationProgressPercent = 0;
            OperationStatus = status;
            IsOperationProgressVisible = true;
        }

        private void CompleteOperation(string status)
        {
            OperationProgressPercent = 100;
            OperationStatus = status;
        }

        private async Task AttachLoraAsync(CancellationToken cancellationToken)
        {
            IsBusy = true;
            try
            {
                await engineService.AttachLoraAdapterAsync(LoraFilePath.Trim(), cancellationToken);
                ModelStatus = engineService.LoadedModelSummary;
                StatusMessage = "Attached LoRA adapter (sequential Forward active).";
            }
            catch (Exception ex)
            {
                StatusMessage = $"LoRA attach failed: {ex.Message}";
                dialogService.ShowError(StatusMessage);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void DetachLora()
        {
            engineService.DetachLoraAdapter();
            ModelStatus = engineService.LoadedModelSummary;
            StatusMessage = "Detached LoRA adapter (batched prefill re-enabled).";
        }

        private async Task RunRcAsync(CancellationToken cancellationToken)
        {
            string trimmedProblem = ProblemPrompt?.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(trimmedProblem))
            {
                StatusMessage = "Enter a non-empty problem prompt first.";
                return;
            }
            if (!int.TryParse(MaxTurnsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxTurns) || maxTurns < 1)
            {
                StatusMessage = "Max Turns must be >= 1.";
                return;
            }
            if (!int.TryParse(ReasoningLimitText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hR) || hR < 1)
            {
                StatusMessage = "Reasoning Token Limit must be >= 1.";
                return;
            }
            if (!int.TryParse(SummaryLimitText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hS) || hS < 1)
            {
                StatusMessage = "Summary Token Limit must be >= 1.";
                return;
            }
            if (!ulong.TryParse(SeedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong seed))
            {
                StatusMessage = "Seed must be a non-negative integer.";
                return;
            }
            if (EnableCodingTools && (string.IsNullOrWhiteSpace(CodingWorkspacePath) || !Directory.Exists(CodingWorkspacePath.Trim())))
            {
                StatusMessage = "Coding tools require an existing workspace folder. Pick one before running.";
                return;
            }
            if (EnableCodingWrites && !EnableCodingTools)
            {
                StatusMessage = "Coding writes require read-only coding tools to be enabled first.";
                return;
            }

            IsBusy = true;
            StatusMessage = "Starting RcDecoder loop...";

            await dispatcherService.InvokeAsync(() =>
            {
                sessionHistory.Clear();
                sessionHistory.AddTurn(new TurnDisplayRow(0, "Problem", trimmedProblem, DateTime.UtcNow));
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
                var opts = new RcRunOptionsDto(maxTurns, hR, hS, 0.7, 0.8, seed, AutoStageAnswer,
                    GroundWithCoreKnowledge, IncludeUntrustedStagedText, EnableKnowledgeTools, SelectedPromptTemplateId,
                    EnableTrustTools, EnableStageTools, StopSequences: null, EnableCodingTools, CodingWorkspacePath.Trim(),
                    EnableScratchpadTool, EnableCodingWrites);
                var result = await engineService.RunRcInferenceAsync(trimmedProblem, opts, progress, cancellationToken);
                activeRun = false;
                await dispatcherService.InvokeAsync(() =>
                {
                    lastSessionId = result.SessionId;
                    lastExtractedAnswer = (!result.IsBlocked && !result.AnswerText.StartsWith('(')) ? result.AnswerText : string.Empty;
                    sessionHistory.ActiveConversationId = result.SessionId;

                    sessionHistory.Clear();
                    sessionHistory.AddTurns(result.Turns);

                    StatusMessage = result.IsBlocked
                        ? $"RC blocked by OutputGate: {result.BlockReason}"
                        : $"RC Session {result.SessionId}: completed {result.Turns.Count - 1} turn(s)."
                          + (result.StopReason == "repetition" ? " Stopped early on repetition in a turn." : string.Empty)
                          + (result.StagedAnswerSentenceId.HasValue ? $" Staged sentence {result.StagedAnswerSentenceId}." : string.Empty);

                    OnRcCompleted?.Invoke(result);
                });
            }
            catch (OperationCanceledException)
            {
                activeRun = false;
                StatusMessage = "RC inference cancelled.";
                throw;
            }
            catch (Exception ex)
            {
                activeRun = false;
                StatusMessage = $"RC inference failed: {ex.Message}";
                dialogService.ShowError(StatusMessage);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task StageLastAnswerAsync(CancellationToken cancellationToken)
        {
            if (!lastSessionId.HasValue || string.IsNullOrWhiteSpace(lastExtractedAnswer)) return;

            IsBusy = true;
            try
            {
                Guid sentId = await engineService.StageRcAnswerAsync(lastSessionId.Value, lastExtractedAnswer.Trim(), cancellationToken);
                StatusMessage = $"Staged answer as untrusted SentenceBox {sentId} (Untrusted node count updated).";
            }
            catch (Exception ex)
            {
                StatusMessage = $"StageRcAnswer failed: {ex.Message}";
                dialogService.ShowError(StatusMessage);
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
