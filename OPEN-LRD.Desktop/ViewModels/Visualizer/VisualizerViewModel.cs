using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.ViewModels.Visualizer
{
    /// <summary>
    /// Represents a matched Node or Link returned by parameterized inspection search.
    /// </summary>
    public sealed record VisualizerSearchMatchItem(
        bool IsNode,
        string DisplayTitle,
        string DisplaySubtitle,
        VisualizerNodeDto? Node,
        VisualizerLinkDto? Link);

    /// <summary>
    /// Master ViewModel for the interactive 3D Graph Visualizer, supporting parameterized Node &amp; Link search
    /// with explicit not-found feedback, unified Node/Link inspection, and 3-slider View Settings
    /// (Movement Speed, Rotation Speed, and Mesh Scale).
    /// </summary>
    public class VisualizerViewModel : ObservableObject
    {
        private readonly ICoreEngineService engineService;
        private readonly IDialogService dialogService;
        private readonly IDispatcherService dispatcherService;
        private readonly INavigationService? navigationService;

        private readonly List<VisualizerNodeDto> allNodes = new();
        private readonly List<VisualizerLinkDto> allLinks = new();

        private string searchText = string.Empty;
        private string targetKindFilter = "All";
        private double minTrustFilter;
        private int maxNodes = 5000;
        private int maxLinks = 15000;
        private int totalGraphNodes;
        private int untrustedGraphNodes;
        private int totalGraphLinks;

        // Parameterized Node & Link Inspection Search
        private string selectedSearchParameter = "Node: Label";
        private string parameterSearchQuery = string.Empty;
        private VisualizerSearchMatchItem? selectedSearchMatch;
        private string searchFeedbackMessage = string.Empty;
        private bool hasSearchMiss;
        private bool hasSearchFeedback;

        // View Settings: Strictly 3 sliders (Movement Speed, Rotation Speed, Mesh Scale) + camera/label toggles
        private double movementSpeed = 1.0;
        private double rotationSpeed = 1.0;
        private double meshScale = 1.0;
        private bool showLabels = true;
        private bool showLayoutOverlay;
        private bool showStagedContainmentLinks;
        private string labelMode = "Focused";
        private bool invertMouseX = true;
        private bool invertMouseY;
        private bool isHelpOpen;

        // Monotonic camera trigger counters observed by Graph3DControl DependencyProperties
        private int frameAllRequestId;
        private int resetViewRequestId;
        private int centerSelectionRequestId;
        private int snapshotVersion;

        private bool isBusy;
        private string statusMessage = "Ready. Press Refresh Graph to load the 3D presentation snapshot.";
        private VisualizerLayoutDto? layout;

        /// <summary>Gets the collection of nodes currently visible after filtering.</summary>
        public ObservableCollection<VisualizerNodeDto> VisibleNodes { get; } = new();

        /// <summary>Gets the collection of links currently visible after filtering.</summary>
        public ObservableCollection<VisualizerLinkDto> VisibleLinks { get; } = new();

        /// <summary>Gets the virtual spoke and sphere geometry from the latest snapshot.</summary>
        public VisualizerLayoutDto? Layout
        {
            get => layout;
            private set => SetProperty(ref layout, value);
        }

        /// <summary>Gets available target kind filter options.</summary>
        public ObservableCollection<string> AvailableTargetKinds { get; } = new()
        {
            "All", "Word", "Sense", "Sentence", "Symbol", "Source", "Group", "Function", "Usage"
        };

        /// <summary>Gets dropdown parameter types for finding a specific Node or Link for inspection.</summary>
        public ObservableCollection<string> AvailableSearchParameters { get; } = new()
        {
            "Node: Node ID (GUID)",
            "Node: Target ID (GUID)",
            "Node: Label",
            "Node: Target Kind",
            "Node: Trust State (Trusted/Untrusted)",
            "Node: Class",
            "Link: Assertion ID (GUID)",
            "Link: Source Node ID (GUID)",
            "Link: Target Node ID (GUID)",
            "Link: Relation Type",
            "Link: Label",
            "Link: Origin",
            "Link: Author"
        };

        /// <summary>Gets matched Nodes or Links from the most recent parameter search.</summary>
        public ObservableCollection<VisualizerSearchMatchItem> ParameterSearchResults { get; } = new();

        /// <summary>Gets available 2D label projection modes.</summary>
        public ObservableCollection<string> AvailableLabelModes { get; } = new()
        {
            "Focused",
            "All Visible"
        };

        /// <summary>Gets the unified Node &amp; Link inspector sub-view model.</summary>
        public NodeInspectorViewModel Inspector { get; } = new();

        /// <summary>Gets or sets the visibility filter search text.</summary>
        public string SearchText
        {
            get => searchText;
            set
            {
                if (SetProperty(ref searchText, value))
                {
                    ApplyFilters();
                }
            }
        }

        /// <summary>Gets or sets the visibility target kind filter.</summary>
        public string TargetKindFilter
        {
            get => targetKindFilter;
            set
            {
                if (SetProperty(ref targetKindFilter, value))
                {
                    ApplyFilters();
                }
            }
        }

        /// <summary>Gets or sets the minimum trust rating filter [0, 1].</summary>
        public double MinTrustFilter
        {
            get => minTrustFilter;
            set
            {
                if (SetProperty(ref minTrustFilter, value))
                {
                    ApplyFilters();
                }
            }
        }

        /// <summary>Gets or sets the dropdown parameter type for Node/Link inspection search.</summary>
        public string SelectedSearchParameter
        {
            get => selectedSearchParameter;
            set => SetProperty(ref selectedSearchParameter, value);
        }

        /// <summary>Gets or sets the search value for Node/Link inspection search.</summary>
        public string ParameterSearchQuery
        {
            get => parameterSearchQuery;
            set
            {
                if (SetProperty(ref parameterSearchQuery, value))
                {
                    ExecuteParameterSearchCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets or sets the currently selected item in the parameter search match list.</summary>
        public VisualizerSearchMatchItem? SelectedSearchMatch
        {
            get => selectedSearchMatch;
            set
            {
                if (SetProperty(ref selectedSearchMatch, value) && value is not null)
                {
                    if (value.IsNode && value.Node is not null)
                    {
                        Inspector.SelectedNode = value.Node;
                    }
                    else if (!value.IsNode && value.Link is not null)
                    {
                        Inspector.SelectedLink = value.Link;
                    }
                    CenterSelectionRequestId++;
                }
            }
        }

        /// <summary>Gets the feedback message produced by the last Node/Link parameter search.</summary>
        public string SearchFeedbackMessage
        {
            get => searchFeedbackMessage;
            private set => SetProperty(ref searchFeedbackMessage, value);
        }

        /// <summary>Gets whether the last parameter search failed to find any matching Node or Link.</summary>
        public bool HasSearchMiss
        {
            get => hasSearchMiss;
            private set => SetProperty(ref hasSearchMiss, value);
        }

        /// <summary>Gets whether there is active search feedback to display.</summary>
        public bool HasSearchFeedback
        {
            get => hasSearchFeedback;
            private set => SetProperty(ref hasSearchFeedback, value);
        }

        /// <summary>Gets or sets Slider 1: Camera flight movement speed multiplier [0.1, 5.0].</summary>
        public double MovementSpeed
        {
            get => movementSpeed;
            set => SetProperty(ref movementSpeed, Math.Clamp(value, 0.1, 5.0));
        }

        /// <summary>Gets or sets Slider 2: Camera mouse/orbit rotation speed multiplier [0.1, 5.0].</summary>
        public double RotationSpeed
        {
            get => rotationSpeed;
            set => SetProperty(ref rotationSpeed, Math.Clamp(value, 0.1, 5.0));
        }

        /// <summary>Gets or sets Slider 3: Uniform scale factor applied to the entire 3D graph mesh [0.1, 5.0].</summary>
        public double MeshScale
        {
            get => meshScale;
            set => SetProperty(ref meshScale, Math.Clamp(value, 0.1, 5.0));
        }

        /// <summary>Gets or sets whether 2D projected node labels are visible.</summary>
        public bool ShowLabels
        {
            get => showLabels;
            set => SetProperty(ref showLabels, value);
        }

        /// <summary>Gets or sets whether virtual layout spokes and sphere wireframes are visible.</summary>
        public bool ShowLayoutOverlay
        {
            get => showLayoutOverlay;
            set => SetProperty(ref showLayoutOverlay, value);
        }

        /// <summary>Gets or sets whether visual-only staged Sentence/Word/Symbol containment links are visible.</summary>
        public bool ShowStagedContainmentLinks
        {
            get => showStagedContainmentLinks;
            set
            {
                if (SetProperty(ref showStagedContainmentLinks, value))
                {
                    ApplyFilters();
                }
            }
        }

        /// <summary>Gets or sets the 2D label display mode (Focused or All Visible).</summary>
        public string LabelMode
        {
            get => labelMode;
            set => SetProperty(ref labelMode, value);
        }

        /// <summary>Gets or sets whether horizontal mouse look (yaw) is inverted.</summary>
        public bool InvertMouseX
        {
            get => invertMouseX;
            set => SetProperty(ref invertMouseX, value);
        }

        /// <summary>Gets or sets whether vertical mouse look (pitch) is inverted.</summary>
        public bool InvertMouseY
        {
            get => invertMouseY;
            set => SetProperty(ref invertMouseY, value);
        }

        /// <summary>Gets or sets whether the keyboard/mouse help overlay is visible.</summary>
        public bool IsHelpOpen
        {
            get => isHelpOpen;
            set => SetProperty(ref isHelpOpen, value);
        }

        /// <summary>Gets monotonic counter triggering camera Frame-All in Graph3DControl.</summary>
        public int FrameAllRequestId
        {
            get => frameAllRequestId;
            private set => SetProperty(ref frameAllRequestId, value);
        }

        /// <summary>Gets monotonic counter triggering camera Reset-View in Graph3DControl.</summary>
        public int ResetViewRequestId
        {
            get => resetViewRequestId;
            private set => SetProperty(ref resetViewRequestId, value);
        }

        /// <summary>Gets monotonic counter triggering camera focus on the selected node or link.</summary>
        public int CenterSelectionRequestId
        {
            get => centerSelectionRequestId;
            private set => SetProperty(ref centerSelectionRequestId, value);
        }

        /// <summary>Gets monotonic version incremented whenever VisibleNodes/VisibleLinks rebuild.</summary>
        public int SnapshotVersion
        {
            get => snapshotVersion;
            private set => SetProperty(ref snapshotVersion, value);
        }

        /// <summary>Gets or sets the maximum number of nodes to fetch into the snapshot.</summary>
        public int MaxNodes
        {
            get => maxNodes;
            set => SetProperty(ref maxNodes, value);
        }

        /// <summary>Gets or sets the maximum number of links to fetch into the snapshot.</summary>
        public int MaxLinks
        {
            get => maxLinks;
            set => SetProperty(ref maxLinks, value);
        }

        /// <summary>Gets the total count of trusted nodes in the full graph.</summary>
        public int TotalGraphNodes
        {
            get => totalGraphNodes;
            private set => SetProperty(ref totalGraphNodes, value);
        }

        /// <summary>Gets the count of untrusted staged nodes in the full graph.</summary>
        public int UntrustedGraphNodes
        {
            get => untrustedGraphNodes;
            private set => SetProperty(ref untrustedGraphNodes, value);
        }

        /// <summary>Gets the total count of trusted links in the full graph.</summary>
        public int TotalGraphLinks
        {
            get => totalGraphLinks;
            private set => SetProperty(ref totalGraphLinks, value);
        }

        /// <summary>Gets whether snapshot loading is actively running.</summary>
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value))
                {
                    RefreshSnapshotCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the current status report line.</summary>
        public string StatusMessage
        {
            get => statusMessage;
            private set => SetProperty(ref statusMessage, value);
        }

        /// <summary>Gets the command to reload the 3D graph snapshot from Core.</summary>
        public AsyncRelayCommand RefreshSnapshotCommand { get; }

        /// <summary>Gets the command to clear active visibility filters.</summary>
        public RelayCommand ResetFiltersCommand { get; }

        /// <summary>Gets the command to select a node for inspection.</summary>
        public RelayCommand<VisualizerNodeDto> SelectNodeCommand { get; }

        /// <summary>Gets the command to select a link for inspection.</summary>
        public RelayCommand<VisualizerLinkDto> SelectLinkCommand { get; }

        /// <summary>Gets the command to clear the current node/link selection.</summary>
        public RelayCommand ClearSelectionCommand { get; }

        /// <summary>Gets the command to center the 3D camera on the selected node or link.</summary>
        public RelayCommand CenterSelectionCommand { get; }

        /// <summary>Gets the command to execute parameterized Node/Link search for inspection.</summary>
        public RelayCommand ExecuteParameterSearchCommand { get; }

        /// <summary>Gets the command to frame the entire visible graph.</summary>
        public RelayCommand FrameAllCommand { get; }

        /// <summary>Gets the command to return the camera to its initial orientation.</summary>
        public RelayCommand ResetCameraCommand { get; }

        /// <summary>Gets the command to reset MovementSpeed, RotationSpeed, MeshScale, and mouse settings to defaults.</summary>
        public RelayCommand ResetViewSettingsCommand { get; }

        /// <summary>Gets the command to toggle 2D projected node labels.</summary>
        public RelayCommand ToggleLabelsCommand { get; }

        /// <summary>Gets the command to toggle the controls help overlay.</summary>
        public RelayCommand ToggleHelpCommand { get; }

        /// <summary>Gets the command to close the Visualizer window.</summary>
        public RelayCommand CloseVisualizerCommand { get; }

        /// <summary>Creates a new instance of <see cref="VisualizerViewModel"/>.</summary>
        public VisualizerViewModel(
            ICoreEngineService engineService,
            IDialogService dialogService,
            IDispatcherService dispatcherService,
            INavigationService? navigationService = null)
        {
            this.engineService = engineService ?? throw new ArgumentNullException(nameof(engineService));
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            this.dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));
            this.navigationService = navigationService;

            RefreshSnapshotCommand = new AsyncRelayCommand(RefreshSnapshotAsync, () => !IsBusy);
            ResetFiltersCommand = new RelayCommand(ResetFilters);

            SelectNodeCommand = new RelayCommand<VisualizerNodeDto>(node =>
            {
                if (node is null) Inspector.Clear();
                else Inspector.SelectedNode = node;
            });

            SelectLinkCommand = new RelayCommand<VisualizerLinkDto>(link =>
            {
                if (link is null) Inspector.Clear();
                else Inspector.SelectedLink = link;
            });

            ClearSelectionCommand = new RelayCommand(() =>
            {
                selectedSearchMatch = null;
                OnPropertyChanged(nameof(SelectedSearchMatch));
                Inspector.Clear();
            });
            CenterSelectionCommand = new RelayCommand(() =>
            {
                if (Inspector.HasSelection) CenterSelectionRequestId++;
            });

            ExecuteParameterSearchCommand = new RelayCommand(ExecuteParameterSearch);
            FrameAllCommand = new RelayCommand(() => FrameAllRequestId++);
            ResetCameraCommand = new RelayCommand(() => ResetViewRequestId++);
            ResetViewSettingsCommand = new RelayCommand(ResetViewSettings);
            ToggleLabelsCommand = new RelayCommand(() => ShowLabels = !ShowLabels);
            ToggleHelpCommand = new RelayCommand(() => IsHelpOpen = !IsHelpOpen);
            CloseVisualizerCommand = new RelayCommand(() => this.navigationService?.CloseWindow("VISUALIZER"));
        }

        private async Task RefreshSnapshotAsync(CancellationToken cancellationToken)
        {
            IsBusy = true;
            StatusMessage = "Loading pre-calculated 3D presentation snapshot from Core...";

            try
            {
                var snapshot = await engineService.BuildGraphSnapshotAsync(MaxNodes, MaxLinks, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    allNodes.Clear();
                    allNodes.AddRange(snapshot.Nodes);

                    allLinks.Clear();
                    allLinks.AddRange(snapshot.Links);

                    TotalGraphNodes = snapshot.TotalGraphNodes;
                    UntrustedGraphNodes = snapshot.UntrustedGraphNodes;
                    TotalGraphLinks = snapshot.TotalGraphLinks;
                    Layout = snapshot.Layout;

                    ApplyFilters();
                    FrameAllRequestId++;
                    StatusMessage = $"Snapshot ready: {VisibleNodes.Count} node(s), {VisibleLinks.Count} link(s) displayed.";
                });
            }
            catch (Exception ex)
            {
                StatusMessage = $"Snapshot error: {ex.Message}";
                dialogService.ShowError($"Error building graph snapshot: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>
        /// Searches loaded graph nodes or links by <see cref="SelectedSearchParameter"/> and <see cref="ParameterSearchQuery"/>,
        /// auto-selecting the first match for inspection or setting explicit not-found feedback.
        /// </summary>
        public void ExecuteParameterSearch()
        {
            selectedSearchMatch = null;
            OnPropertyChanged(nameof(SelectedSearchMatch));
            ParameterSearchResults.Clear();
            string q = ParameterSearchQuery?.Trim() ?? string.Empty;

            if (string.IsNullOrEmpty(q))
            {
                HasSearchFeedback = true;
                HasSearchMiss = true;
                SearchFeedbackMessage = $"Enter a search value for '{SelectedSearchParameter}'.";
                StatusMessage = SearchFeedbackMessage;
                return;
            }

            if (allNodes.Count == 0 && allLinks.Count == 0)
            {
                HasSearchFeedback = true;
                HasSearchMiss = true;
                SearchFeedbackMessage = $"Cannot find '{q}': the Visualizer snapshot is empty. Refresh Graph after initializing Core.";
                StatusMessage = SearchFeedbackMessage;
                return;
            }

            bool isGuidParam = SelectedSearchParameter.Contains("(GUID)", StringComparison.Ordinal);
            Guid parsedGuid = Guid.Empty;
            if (isGuidParam && !Guid.TryParse(q, out parsedGuid))
            {
                HasSearchFeedback = true;
                HasSearchMiss = true;
                SearchFeedbackMessage = $"Invalid GUID '{q}' for parameter '{SelectedSearchParameter}'.";
                StatusMessage = SearchFeedbackMessage;
                return;
            }

            if (SelectedSearchParameter.StartsWith("Node:", StringComparison.Ordinal))
            {
                IEnumerable<VisualizerNodeDto> matches = SelectedSearchParameter switch
                {
                    "Node: Node ID (GUID)" => allNodes.Where(n => n.Id == parsedGuid),
                    "Node: Target ID (GUID)" => allNodes.Where(n => n.TargetId == parsedGuid),
                    "Node: Label" => allNodes.Where(n => n.Label.Contains(q, StringComparison.OrdinalIgnoreCase) || n.Summary.Contains(q, StringComparison.OrdinalIgnoreCase)),
                    "Node: Target Kind" => allNodes.Where(n => n.TargetKind.Equals(q, StringComparison.OrdinalIgnoreCase) || n.TargetKind.Contains(q, StringComparison.OrdinalIgnoreCase)),
                    "Node: Trust State (Trusted/Untrusted)" => allNodes.Where(n =>
                        (q.Equals("trusted", StringComparison.OrdinalIgnoreCase) && n.IsTrusted) ||
                        (q.Equals("untrusted", StringComparison.OrdinalIgnoreCase) && !n.IsTrusted)),
                    "Node: Class" => allNodes.Where(n => n.Class.Contains(q, StringComparison.OrdinalIgnoreCase)),
                    _ => Enumerable.Empty<VisualizerNodeDto>()
                };

                foreach (var n in matches.Take(100))
                {
                    ParameterSearchResults.Add(new VisualizerSearchMatchItem(
                        true,
                        $"[{n.TargetKind}] {n.Label}",
                        $"Node {n.Id} | {(n.IsTrusted ? "Trusted" : "Untrusted")}",
                        n,
                        null));
                }
            }
            else
            {
                IEnumerable<VisualizerLinkDto> searchableLinks = allLinks
                    .Where(link => ShowStagedContainmentLinks || !link.IsVisualOnly);
                IEnumerable<VisualizerLinkDto> matches = SelectedSearchParameter switch
                {
                    "Link: Assertion ID (GUID)" => searchableLinks.Where(l => l.AssertionId == parsedGuid),
                    "Link: Source Node ID (GUID)" => searchableLinks.Where(l => l.SourceId == parsedGuid),
                    "Link: Target Node ID (GUID)" => searchableLinks.Where(l => l.TargetId == parsedGuid),
                    "Link: Relation Type" => searchableLinks.Where(l => l.RelationType.Contains(q, StringComparison.OrdinalIgnoreCase)),
                    "Link: Label" => searchableLinks.Where(l => l.Label is not null && l.Label.Contains(q, StringComparison.OrdinalIgnoreCase)),
                    "Link: Origin" => searchableLinks.Where(l => l.Origin.Contains(q, StringComparison.OrdinalIgnoreCase)),
                    "Link: Author" => searchableLinks.Where(l => l.Author is not null && l.Author.Contains(q, StringComparison.OrdinalIgnoreCase)),
                    _ => Enumerable.Empty<VisualizerLinkDto>()
                };

                foreach (var l in matches.Take(100))
                {
                    ParameterSearchResults.Add(new VisualizerSearchMatchItem(
                        false,
                        $"[{l.RelationType}] {l.SourceLabel} -> {l.TargetLabel}",
                        $"Assertion {l.AssertionId} | w={l.Confidence:F2} | {l.Origin}",
                        null,
                        l));
                }
            }

            HasSearchFeedback = true;
            if (ParameterSearchResults.Count == 0)
            {
                HasSearchMiss = true;
                SearchFeedbackMessage = $"Not found: no node or link matched {SelectedSearchParameter} = '{q}'.";
                StatusMessage = SearchFeedbackMessage;
                return;
            }

            HasSearchMiss = false;
            SearchFeedbackMessage = $"Found {ParameterSearchResults.Count} match(es) for {SelectedSearchParameter} = '{q}'.";
            StatusMessage = SearchFeedbackMessage;
            SelectedSearchMatch = ParameterSearchResults[0];
        }

        /// <summary>Applies visibility filters across loaded nodes and links.</summary>
        public void ApplyFilters()
        {
            VisibleNodes.Clear();
            var visibleIds = new HashSet<Guid>();

            foreach (var node in allNodes)
            {
                if (node.TrustRating < MinTrustFilter)
                {
                    continue;
                }

                if (TargetKindFilter != "All" && !string.Equals(node.TargetKind, TargetKindFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(SearchText) && !node.Label.Contains(SearchText, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                VisibleNodes.Add(node);
                visibleIds.Add(node.Id);
            }

            VisibleLinks.Clear();
            foreach (var link in allLinks)
            {
                if ((!ShowStagedContainmentLinks && link.IsVisualOnly) ||
                    !visibleIds.Contains(link.SourceId) ||
                    !visibleIds.Contains(link.TargetId))
                {
                    continue;
                }

                VisibleLinks.Add(link);
            }

            if (!ShowStagedContainmentLinks)
            {
                for (int i = ParameterSearchResults.Count - 1; i >= 0; i--)
                {
                    if (ParameterSearchResults[i].Link?.IsVisualOnly == true)
                    {
                        ParameterSearchResults.RemoveAt(i);
                    }
                }

                if (selectedSearchMatch?.Link?.IsVisualOnly == true)
                {
                    selectedSearchMatch = null;
                    OnPropertyChanged(nameof(SelectedSearchMatch));
                }

                if (Inspector.SelectedLink?.IsVisualOnly == true)
                {
                    Inspector.Clear();
                }
            }

            if (Inspector.SelectedNode is not null && !visibleIds.Contains(Inspector.SelectedNode.Id))
            {
                Inspector.Clear();
            }

            SnapshotVersion++;
        }

        private void ResetFilters()
        {
            SearchText = string.Empty;
            TargetKindFilter = "All";
            MinTrustFilter = 0.0;
            ApplyFilters();
        }

        private void ResetViewSettings()
        {
            MovementSpeed = 1.0;
            RotationSpeed = 1.0;
            MeshScale = 1.0;
            InvertMouseX = true;
            InvertMouseY = false;
            LabelMode = "Focused";
            ShowLabels = true;
            ShowLayoutOverlay = false;
            ShowStagedContainmentLinks = false;
        }
    }
}
