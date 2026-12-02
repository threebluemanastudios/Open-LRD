using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.ViewModels.Workbench
{
    /// <summary>
    /// ViewModel for Capability 1: Graph node exploration, semantic assertion creation, and LinkLearning Yen path search &amp; feedback.
    /// </summary>
    public class GraphExplorerViewModel : ObservableObject
    {
        private readonly ICoreEngineService engineService;
        private readonly IDialogService dialogService;
        private readonly IDispatcherService dispatcherService;
        private readonly CandidateRankingViewModel candidateRanking;

        private string searchQuery = string.Empty;
        private string targetKindFilter = "All";
        private bool includeUntrusted = true;
        private NodeSummaryDto? selectedNode;
        private string sourceNodeIdText = string.Empty;
        private string targetNodeIdText = string.Empty;
        private string selectedRelationType = "Implies";
        private string linkConfidenceText = "0.9";
        private string linkLabel = string.Empty;
        private string maxHopsText = "6";
        private string costWeightText = "1.0";
        private string observedOutcomeText = "1.0";
        private string learningRateText = "0.2";
        private string statusMessage = "Search nodes or enter Source & Target GUIDs for LinkLearning path search.";
        private bool isBusy;

        /// <summary>Callback invoked when path/feedback outputs update the top summary banner.</summary>
        public Action<string, string>? OnSummaryProduced { get; set; }

        /// <summary>Gets matched graph nodes.</summary>
        public ObservableCollection<NodeSummaryDto> MatchedNodes { get; } = new();

        /// <summary>Gets available node target kinds.</summary>
        public ObservableCollection<string> AvailableTargetKinds { get; } = new()
        {
            "All", "Symbol", "Word", "Sentence", "Sense", "Usage", "Group", "Source", "Function"
        };

        /// <summary>Gets available semantic relation types.</summary>
        public ObservableCollection<string> AvailableRelationTypes { get; } = new()
        {
            "Implies", "Causes", "IsA", "PartOf", "Synonym", "Antonym", "EvaluatesWithFunction", "Custom"
        };

        /// <summary>Gets or sets the node search query.</summary>
        public string SearchQuery
        {
            get => searchQuery;
            set => SetProperty(ref searchQuery, value);
        }

        /// <summary>Gets or sets the target kind filter.</summary>
        public string TargetKindFilter
        {
            get => targetKindFilter;
            set => SetProperty(ref targetKindFilter, value);
        }

        /// <summary>Gets or sets whether untrusted staged nodes are included in search results.</summary>
        public bool IncludeUntrusted
        {
            get => includeUntrusted;
            set => SetProperty(ref includeUntrusted, value);
        }

        /// <summary>Gets or sets the currently selected node in the search grid.</summary>
        public NodeSummaryDto? SelectedNode
        {
            get => selectedNode;
            set
            {
                if (SetProperty(ref selectedNode, value))
                {
                    UseSelectedAsSourceCommand.RaiseCanExecuteChanged();
                    UseSelectedAsTargetCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets or sets the Source Node GUID string.</summary>
        public string SourceNodeIdText
        {
            get => sourceNodeIdText;
            set
            {
                if (SetProperty(ref sourceNodeIdText, value))
                {
                    NotifyEndpointCommands();
                }
            }
        }

        /// <summary>Gets or sets the Target Node GUID string.</summary>
        public string TargetNodeIdText
        {
            get => targetNodeIdText;
            set
            {
                if (SetProperty(ref targetNodeIdText, value))
                {
                    NotifyEndpointCommands();
                }
            }
        }

        /// <summary>Gets or sets the relation type for creating a new semantic link.</summary>
        public string SelectedRelationType
        {
            get => selectedRelationType;
            set => SetProperty(ref selectedRelationType, value);
        }

        /// <summary>Gets or sets the confidence [0, 1] for creating a new semantic link.</summary>
        public string LinkConfidenceText
        {
            get => linkConfidenceText;
            set => SetProperty(ref linkConfidenceText, value);
        }

        /// <summary>Gets or sets the optional label for a new semantic link.</summary>
        public string LinkLabel
        {
            get => linkLabel;
            set => SetProperty(ref linkLabel, value);
        }

        /// <summary>Gets or sets MaxHops for LinkLearning path search.</summary>
        public string MaxHopsText
        {
            get => maxHopsText;
            set => SetProperty(ref maxHopsText, value);
        }

        /// <summary>Gets or sets CostWeight (lambda) for LinkLearning path search.</summary>
        public string CostWeightText
        {
            get => costWeightText;
            set => SetProperty(ref costWeightText, value);
        }

        /// <summary>Gets or sets ObservedOutcome in [0, 1] for LinkLearning feedback.</summary>
        public string ObservedOutcomeText
        {
            get => observedOutcomeText;
            set => SetProperty(ref observedOutcomeText, value);
        }

        /// <summary>Gets or sets LearningRate for LinkLearning feedback.</summary>
        public string LearningRateText
        {
            get => learningRateText;
            set => SetProperty(ref learningRateText, value);
        }

        /// <summary>Gets the status line for Graph Explorer operations.</summary>
        public string StatusMessage
        {
            get => statusMessage;
            private set => SetProperty(ref statusMessage, value);
        }

        /// <summary>Gets whether an operation is running.</summary>
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value))
                {
                    SearchNodesCommand.RaiseCanExecuteChanged();
                    NotifyEndpointCommands();
                }
            }
        }

        /// <summary>Gets command to search graph nodes.</summary>
        public AsyncRelayCommand SearchNodesCommand { get; }

        /// <summary>Gets command to copy selected node ID into SourceNodeIdText.</summary>
        public RelayCommand UseSelectedAsSourceCommand { get; }

        /// <summary>Gets command to copy selected node ID into TargetNodeIdText.</summary>
        public RelayCommand UseSelectedAsTargetCommand { get; }

        /// <summary>Gets command to assert a new reasoning/semantic link between Source and Target.</summary>
        public AsyncRelayCommand AddLinkCommand { get; }

        /// <summary>Gets command to run Yen's FindBestLinkPath between Source and Target.</summary>
        public AsyncRelayCommand FindPathsCommand { get; }

        /// <summary>Gets command to apply logit-space outcome feedback between Source and Target.</summary>
        public AsyncRelayCommand ApplyFeedbackCommand { get; }

        /// <summary>Creates a new <see cref="GraphExplorerViewModel"/>.</summary>
        public GraphExplorerViewModel(
            ICoreEngineService engineService,
            IDialogService dialogService,
            IDispatcherService dispatcherService,
            CandidateRankingViewModel candidateRanking)
        {
            this.engineService = engineService ?? throw new ArgumentNullException(nameof(engineService));
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            this.dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));
            this.candidateRanking = candidateRanking ?? throw new ArgumentNullException(nameof(candidateRanking));

            SearchNodesCommand = new AsyncRelayCommand(SearchNodesAsync, () => !IsBusy);
            UseSelectedAsSourceCommand = new RelayCommand(() =>
            {
                if (SelectedNode is not null) SourceNodeIdText = SelectedNode.NodeId.ToString();
            }, () => SelectedNode is not null);

            UseSelectedAsTargetCommand = new RelayCommand(() =>
            {
                if (SelectedNode is not null) TargetNodeIdText = SelectedNode.NodeId.ToString();
            }, () => SelectedNode is not null);

            AddLinkCommand = new AsyncRelayCommand(AddLinkAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(SourceNodeIdText) && !string.IsNullOrWhiteSpace(TargetNodeIdText));
            FindPathsCommand = new AsyncRelayCommand(FindPathsAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(SourceNodeIdText) && !string.IsNullOrWhiteSpace(TargetNodeIdText));
            ApplyFeedbackCommand = new AsyncRelayCommand(ApplyFeedbackAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(SourceNodeIdText) && !string.IsNullOrWhiteSpace(TargetNodeIdText));
        }

        private void NotifyEndpointCommands()
        {
            AddLinkCommand?.RaiseCanExecuteChanged();
            FindPathsCommand?.RaiseCanExecuteChanged();
            ApplyFeedbackCommand?.RaiseCanExecuteChanged();
        }

        private async Task SearchNodesAsync(CancellationToken cancellationToken)
        {
            IsBusy = true;
            try
            {
                var found = await engineService.SearchNodesAsync(SearchQuery, TargetKindFilter, IncludeUntrusted, 200, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    MatchedNodes.Clear();
                    foreach (var n in found) MatchedNodes.Add(n);
                    SelectedNode = MatchedNodes.Count > 0 ? MatchedNodes[0] : null;
                    StatusMessage = $"Found {MatchedNodes.Count} node(s).";
                });
            }
            catch (Exception ex)
            {
                StatusMessage = $"Node search failed: {ex.Message}";
                dialogService.ShowError(StatusMessage);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private bool TryParseEndpoints(out Guid sourceId, out Guid targetId)
        {
            targetId = Guid.Empty;
            if (!Guid.TryParse(SourceNodeIdText?.Trim(), out sourceId) || sourceId == Guid.Empty)
            {
                StatusMessage = "Source Node ID must be a valid non-empty GUID.";
                return false;
            }
            if (!Guid.TryParse(TargetNodeIdText?.Trim(), out targetId) || targetId == Guid.Empty)
            {
                StatusMessage = "Target Node ID must be a valid non-empty GUID.";
                return false;
            }
            return true;
        }

        private bool TryParseLinkLearningOptions(out LinkLearningParamsDto options)
        {
            options = new LinkLearningParamsDto();
            if (!int.TryParse(MaxHopsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hops) || hops < 1)
            {
                StatusMessage = "Max Hops must be a positive integer.";
                return false;
            }
            if (!double.TryParse(CostWeightText, NumberStyles.Float, CultureInfo.InvariantCulture, out double lambda) || !double.IsFinite(lambda) || lambda < 0.0)
            {
                StatusMessage = "Cost Weight (lambda) must be a finite non-negative number.";
                return false;
            }
            options = new LinkLearningParamsDto(CostWeight: lambda, MaxHops: hops);
            return true;
        }

        private async Task AddLinkAsync(CancellationToken cancellationToken)
        {
            if (!TryParseEndpoints(out Guid src, out Guid dst)) return;
            if (!double.TryParse(LinkConfidenceText, NumberStyles.Float, CultureInfo.InvariantCulture, out double conf) || !double.IsFinite(conf) || conf < 0.0 || conf > 1.0)
            {
                StatusMessage = "Link confidence must be in [0.0, 1.0].";
                return;
            }

            IsBusy = true;
            try
            {
                Guid aid = await engineService.AddSemanticLinkAsync(
                    src,
                    dst,
                    SelectedRelationType,
                    conf,
                    string.IsNullOrWhiteSpace(LinkLabel) ? null : LinkLabel.Trim(),
                    asReasoningLink: true,
                    cancellationToken);

                StatusMessage = $"Added '{SelectedRelationType}' assertion {aid} (w={conf:F2}).";
                OnSummaryProduced?.Invoke($"Added {SelectedRelationType} link", StatusMessage);
            }
            catch (Exception ex)
            {
                StatusMessage = $"Add link failed: {ex.Message}";
                dialogService.ShowError(StatusMessage);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task FindPathsAsync(CancellationToken cancellationToken)
        {
            if (!TryParseEndpoints(out Guid src, out Guid dst)) return;
            if (!TryParseLinkLearningOptions(out var opts)) return;

            IsBusy = true;
            try
            {
                var outcome = await engineService.FindBestPathsAsync(src, dst, opts, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    candidateRanking.SetCandidates(outcome.Paths);
                    StatusMessage = outcome.Summary;
                    OnSummaryProduced?.Invoke(
                        outcome.Found ? $"Best Path Score: {outcome.BestScore:F4}" : "No Path Found",
                        outcome.Summary);
                });
            }
            catch (Exception ex)
            {
                StatusMessage = $"Path search failed: {ex.Message}";
                dialogService.ShowError(StatusMessage);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task ApplyFeedbackAsync(CancellationToken cancellationToken)
        {
            if (!TryParseEndpoints(out Guid src, out Guid dst)) return;
            if (!TryParseLinkLearningOptions(out var opts)) return;
            if (!double.TryParse(ObservedOutcomeText, NumberStyles.Float, CultureInfo.InvariantCulture, out double y) || !double.IsFinite(y) || y < 0.0 || y > 1.0)
            {
                StatusMessage = "Observed Outcome must be in [0.0, 1.0].";
                return;
            }
            if (!double.TryParse(LearningRateText, NumberStyles.Float, CultureInfo.InvariantCulture, out double lr) || !double.IsFinite(lr) || lr < 0.0)
            {
                StatusMessage = "Learning Rate must be non-negative.";
                return;
            }

            IsBusy = true;
            try
            {
                var fb = await engineService.ApplyLinkFeedbackAsync(src, dst, y, lr, opts, cancellationToken);
                StatusMessage = fb.Summary;
                OnSummaryProduced?.Invoke(
                    fb.Applied ? $"Loss: {fb.PriorLoss:F4} -> {fb.PredictedLossAfter:F4}" : "Feedback Not Applied",
                    fb.Summary);
            }
            catch (Exception ex)
            {
                StatusMessage = $"Feedback failed: {ex.Message}";
                dialogService.ShowError(StatusMessage);
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
