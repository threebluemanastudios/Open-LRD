using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.ViewModels.Workbench
{
    /// <summary>
    /// Master ViewModel for the Reasoning, Graph &amp; Skills Workbench, combining:
    /// (1) Graph &amp; LinkLearning Explorer, (2) ExpressionParser &amp; MathFunctionDispatcher Skills,
    /// (3) Strict RcDecoder Multi-Turn Reasoning, and (4) Direct Single-Turn General Prompts.
    /// </summary>
    public class NlpWorkbenchViewModel : ObservableObject, IDisposable
    {
        private readonly ICoreEngineService engineService;
        private readonly IDialogService dialogService;
        private readonly IDispatcherService dispatcherService;

        private string queryText = string.Empty;
        private string shortAnswer = string.Empty;
        private string detailedAnswer = string.Empty;
        private bool isBlocked;
        private string? blockReason;
        private bool isBusy;
        private string statusMessage = "Ready.";

        /// <summary>Gets the candidate ranking and evidence path sub-view model.</summary>
        public CandidateRankingViewModel CandidateRanking { get; } = new();

        /// <summary>Gets the session turn history sub-view model.</summary>
        public SessionHistoryViewModel SessionHistory { get; } = new();

        /// <summary>Gets Tab 1: Graph &amp; LinkLearning path-search/feedback explorer.</summary>
        public GraphExplorerViewModel GraphExplorer { get; }

        /// <summary>Gets Tab 2: ExpressionParser &amp; MathFunctionDispatcher skills runner.</summary>
        public SkillsRunnerViewModel SkillsRunner { get; }

        /// <summary>Gets Tab 3: Strict RcDecoder multi-turn reasoning &amp; RcSession runner.</summary>
        public RcReasoningViewModel RcReasoning { get; }

        /// <summary>Gets Tab 4: Direct Single-Turn general prompt runner.</summary>
        public DirectPromptViewModel DirectPrompt { get; }

        /// <summary>Gets or sets the top-level quick query input.</summary>
        public string QueryText
        {
            get => queryText;
            set
            {
                if (SetProperty(ref queryText, value))
                {
                    AskCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the short synthesized answer or active operation result.</summary>
        public string ShortAnswer
        {
            get => shortAnswer;
            private set => SetProperty(ref shortAnswer, value);
        }

        /// <summary>Gets the detailed reasoning trace, live token stream, path summary, or skill output.</summary>
        public string DetailedAnswer
        {
            get => detailedAnswer;
            private set
            {
                if (SetProperty(ref detailedAnswer, value))
                {
                    SaveTraceCommand?.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets whether output was blocked by the safety OutputGate.</summary>
        public bool IsBlocked
        {
            get => isBlocked;
            private set => SetProperty(ref isBlocked, value);
        }

        /// <summary>Gets the reason why output was blocked, if any.</summary>
        public string? BlockReason
        {
            get => blockReason;
            private set => SetProperty(ref blockReason, value);
        }

        /// <summary>Gets whether a top-level query execution is active.</summary>
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value))
                {
                    AskCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the current status report line.</summary>
        public string StatusMessage
        {
            get => statusMessage;
            private set => SetProperty(ref statusMessage, value);
        }

        /// <summary>Gets the command to evaluate the top-level graph query.</summary>
        public AsyncRelayCommand AskCommand { get; }

        /// <summary>Gets the command to clear all answers, candidates, and turn history.</summary>
        public RelayCommand ClearCommand { get; }

        /// <summary>Gets the command to save the detailed trace to a .txt file.</summary>
        public RelayCommand SaveTraceCommand { get; }

        /// <summary>Creates a new instance of <see cref="NlpWorkbenchViewModel"/>.</summary>
        public NlpWorkbenchViewModel(
            ICoreEngineService engineService,
            IDialogService dialogService,
            IDispatcherService dispatcherService)
        {
            this.engineService = engineService ?? throw new ArgumentNullException(nameof(engineService));
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            this.dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));

            GraphExplorer = new GraphExplorerViewModel(engineService, dialogService, dispatcherService, CandidateRanking)
            {
                OnSummaryProduced = (shortAns, detail) =>
                {
                    IsBlocked = false;
                    BlockReason = null;
                    ShortAnswer = shortAns;
                    DetailedAnswer = detail;
                    StatusMessage = detail;
                }
            };

            SkillsRunner = new SkillsRunnerViewModel(engineService, dialogService, dispatcherService)
            {
                OnSummaryProduced = (shortAns, detail) =>
                {
                    IsBlocked = false;
                    BlockReason = null;
                    ShortAnswer = shortAns;
                    DetailedAnswer = detail;
                    StatusMessage = "Skill / Expression evaluated.";
                }
            };

            RcReasoning = new RcReasoningViewModel(engineService, dialogService, dispatcherService, SessionHistory)
            {
                OnStreamProgress = (status, liveTranscript) =>
                {
                    IsBlocked = false;
                    BlockReason = null;
                    ShortAnswer = "[Streaming RC...]";
                    if (!string.IsNullOrEmpty(liveTranscript))
                    {
                        DetailedAnswer = liveTranscript;
                    }
                    StatusMessage = status;
                },
                OnRcCompleted = res =>
                {
                    ShortAnswer = res.AnswerText;
                    DetailedAnswer = res.DetailedText;
                    IsBlocked = res.IsBlocked;
                    BlockReason = res.BlockReason;
                    StatusMessage = res.IsBlocked
                        ? $"Blocked by Output Gate: {res.BlockReason}"
                        : $"RC session completed ({res.Turns.Count - 1} turn(s)).";
                }
            };

            DirectPrompt = new DirectPromptViewModel(engineService, dialogService, dispatcherService, SessionHistory)
            {
                OnStreamProgress = (status, liveTranscript) =>
                {
                    IsBlocked = false;
                    BlockReason = null;
                    ShortAnswer = "[Streaming...]";
                    if (!string.IsNullOrEmpty(liveTranscript))
                    {
                        DetailedAnswer = liveTranscript;
                    }
                    StatusMessage = status;
                },
                OnCompleted = res =>
                {
                    ShortAnswer = res.AnswerText;
                    DetailedAnswer = res.DetailedText;
                    IsBlocked = res.IsBlocked;
                    BlockReason = res.BlockReason;
                    StatusMessage = res.IsBlocked
                        ? $"Blocked by Output Gate: {res.BlockReason}"
                        : "Direct single-turn prompt completed.";
                }
            };

            AskCommand = new AsyncRelayCommand(AskAsync, () => !string.IsNullOrWhiteSpace(QueryText) && !IsBusy);
            ClearCommand = new RelayCommand(ClearAll);
            SaveTraceCommand = new RelayCommand(SaveTrace, () => !string.IsNullOrWhiteSpace(DetailedAnswer));
        }

        /// <summary>Disposes stateful child view models when the Workbench closes.</summary>
        public void Dispose()
        {
            RcReasoning.Dispose();
            DirectPrompt.Dispose();
            GC.SuppressFinalize(this);
        }

        private async Task AskAsync(CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(QueryText))
            {
                return;
            }

            string currentQuery = QueryText.Trim();
            IsBusy = true;
            StatusMessage = "Querying knowledge graph...";

            try
            {
                var result = await engineService.AskAsync(currentQuery, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    ShortAnswer = result.AnswerText;
                    DetailedAnswer = result.DetailedText;
                    IsBlocked = result.IsBlocked;
                    BlockReason = result.BlockReason;

                    CandidateRanking.SetCandidates(result.Candidates);
                    SessionHistory.AddTurns(result.Turns);

                    StatusMessage = result.IsBlocked
                        ? $"Blocked by Output Gate: {result.BlockReason}"
                        : $"Answer received ({result.Candidates.Count} candidate(s) found).";
                });
            }
            catch (Exception ex)
            {
                StatusMessage = $"Query failed: {ex.Message}";
                dialogService.ShowError($"Error executing query: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void ClearAll()
        {
            QueryText = string.Empty;
            ShortAnswer = string.Empty;
            DetailedAnswer = string.Empty;
            IsBlocked = false;
            BlockReason = null;
            StatusMessage = "Cleared.";
            CandidateRanking.Clear();
            SessionHistory.Clear();
        }

        private void SaveTrace()
        {
            string? target = dialogService.SaveFileDialog("Text files (*.txt)|*.txt|All files (*.*)|*.*", ".txt");
            if (string.IsNullOrEmpty(target))
            {
                return;
            }

            try
            {
                File.WriteAllText(target, DetailedAnswer);
                StatusMessage = $"Trace saved to '{target}'.";
                dialogService.ShowMessage($"Trace saved to '{target}'.");
            }
            catch (Exception ex)
            {
                dialogService.ShowError($"Error saving trace: {ex.Message}");
            }
        }
    }
}
