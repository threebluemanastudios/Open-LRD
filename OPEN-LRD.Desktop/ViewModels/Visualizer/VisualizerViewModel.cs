using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Desktop.ViewModels.Visualizer
{
    /// <summary>One focusable primary layout bucket or persisted sub-cluster in the loaded snapshot.</summary>
    public sealed class VisualizerClusterFocusOption
    {
        /// <summary>Creates a cluster-focus option.</summary>
        /// <param name="key">Focus option key, or the overview sentinel.</param>
        /// <param name="loadedNodeCount">Number of nodes in this focus option within the current loaded snapshot.</param>
        /// <param name="isOverview">True for the all-buckets overview option.</param>
        /// <param name="parentBucketKey">Primary layout bucket for a persisted sub-cluster.</param>
        /// <param name="persistedClusterKey">Persisted node-cluster key, when this is a sub-cluster option.</param>
        /// <param name="totalNodeCount">Full-store node count from the sphere-first overview; defaults to <paramref name="loadedNodeCount"/>.</param>
        public VisualizerClusterFocusOption(
            string key,
            int loadedNodeCount,
            bool isOverview = false,
            string? parentBucketKey = null,
            string? persistedClusterKey = null,
            int totalNodeCount = -1)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            LoadedNodeCount = loadedNodeCount;
            TotalNodeCount = totalNodeCount >= 0 ? totalNodeCount : loadedNodeCount;
            IsOverview = isOverview;
            ParentBucketKey = parentBucketKey;
            PersistedClusterKey = persistedClusterKey;
        }

        /// <summary>Layout bucket key, or the overview sentinel.</summary>
        public string Key { get; }

        /// <summary>Number of nodes in this bucket within the current loaded snapshot.</summary>
        public int LoadedNodeCount { get; }

        /// <summary>Full-store number of nodes in this bucket/sub-cluster from the sphere-first overview index.</summary>
        public int TotalNodeCount { get; }

        /// <summary>True for the all-buckets overview option.</summary>
        public bool IsOverview { get; }

        /// <summary>Gets whether this option selects a persisted sub-cluster.</summary>
        public bool IsSubCluster => PersistedClusterKey is not null;

        /// <summary>Gets the parent primary layout bucket for a persisted sub-cluster.</summary>
        public string? ParentBucketKey { get; }

        /// <summary>Gets the persisted cluster key for a sub-cluster option.</summary>
        public string? PersistedClusterKey { get; }

        /// <summary>Readable dropdown text with a loaded-snapshot node count.</summary>
        public string DisplayName => IsOverview
            ? $"Overview (All Clusters) — {LoadedNodeCount:N0} loaded"
            : IsSubCluster
                ? $"{ParentBucketKey} / {PersistedClusterKey} — {LoadedNodeCount:N0} loaded"
                : $"{Key} — {LoadedNodeCount:N0} loaded";
    }

    /// <summary>
    /// Represents a matched Node or Link returned by parameterized inspection search.
    /// </summary>
    public sealed record VisualizerSearchMatchItem(
        bool IsNode,
        string DisplayTitle,
        string DisplaySubtitle,
        VisualizerNodeDto? Node,
        VisualizerLinkDto? Link);

    /// <summary>One selectable next-token candidate row in the Live Reasoning panel.</summary>
    public sealed record LiveReasoningCandidateRow(
        int TokenId,
        int Rank,
        string DecodedText,
        string DisplayText,
        double Logit,
        double RawProbability,
        double SamplingProbability,
        bool IncludedInSampling)
    {
        /// <summary>Formatted one-line summary for the candidate list.</summary>
        public string RowText =>
            $"#{Rank + 1}  {DisplayText}  sample {SamplingProbability:P2}  raw {RawProbability:P2}  logit {Logit:F3}" +
            (IncludedInSampling ? string.Empty : "  (outside top-p)");
    }

    /// <summary>One live reasoning branch selectable in the branch controls.</summary>
    public sealed record LiveReasoningBranchItem(
        int Id,
        int? ParentBranchId,
        int GeneratedTokenCount,
        bool IsActive,
        bool IsCompleted,
        string Text,
        string DisplayName);

    /// <summary>Editable per-head gate row for the selected intervention layer.</summary>
    public sealed class LiveHeadGateRow : ObservableObject
    {
        private string gateText = "1";

        /// <summary>Creates a gate row for a query head.</summary>
        public LiveHeadGateRow(int head)
        {
            Head = head;
        }

        /// <summary>Query head index.</summary>
        public int Head { get; }

        /// <summary>Display label for the head.</summary>
        public string HeadLabel => $"Head {Head}";

        /// <summary>Gets or sets the gate value text.</summary>
        public string GateText
        {
            get => gateText;
            set => SetProperty(ref gateText, value);
        }
    }

    /// <summary>Per-layer residual norm row shown in the step trace panel.</summary>
    public sealed record LiveLayerTraceRow(int Layer, double ResidualAfterAttention, double ResidualAfterMlp)
    {
        /// <summary>Formatted summary line.</summary>
        public string Summary =>
            $"Layer {Layer}: attention residual {ResidualAfterAttention:F3}, MLP residual {ResidualAfterMlp:F3}";
    }

    /// <summary>Per-head norm and attention row shown for the selected layer in the trace panel.</summary>
    public sealed record LiveHeadTraceRow(int Head, double NormBefore, double NormAfter, double Entropy, string TopAttended)
    {
        /// <summary>Formatted summary line.</summary>
        public string Summary => TopAttended.Length > 0
            ? $"Head {Head}: ctx norm {NormBefore:F3} -> {NormAfter:F3} | attention entropy {Entropy:F3} | top {TopAttended}"
            : $"Head {Head}: ctx norm {NormBefore:F3} -> {NormAfter:F3}";
    }

    /// <summary>
    /// Master ViewModel for the interactive 3D Graph Visualizer, supporting parameterized Node &amp; Link search
    /// with explicit not-found feedback, unified Node/Link inspection, and navigation, mesh, cluster-budget, and weight controls.
    /// </summary>
    public class VisualizerViewModel : ObservableObject, IDisposable
    {
        private const string StandardViewMode = "Mode 0 — Standard Knowledge Graph";
        private const string SemanticViewMode = "Mode 1 — Projected Semantic & Layer Links";
        private const string TensorViewMode = "Mode 2 — Tensor & Layer Architecture + Vocab";
        private const string TokenViewMode = "Mode 3 — Token-to-Token Links & Weights Only";
        private const string LiveReasoningViewMode = "Mode 4 — Live Reasoning";
        private const int MaximumRenderedClusterSpheres = 64;
        private const int MaximumMacroHubBadges = 64;
        private const int MaximumAggregatedInterClusterLinks = 256;
        private const int MaximumMacroLandmarks = 32;
        private const int MaximumModelLayerHubs = 32;
        private const int MaximumClusterSimilaritySeeds = 8;
        private const int MaximumClusterAttributionSeeds = 64;
        private const int MaximumInspectedCrossClusterNeighbors = 32;
        private const int MaximumVocabularyClusterHubs = 64;
        private const int MaximumLiveBranchLanes = 8;

        private readonly ICoreEngineService engineService;
        private readonly IDialogService dialogService;
        private readonly IDispatcherService dispatcherService;
        private readonly INavigationService? navigationService;
        private readonly Action engineStateChangedHandler;
        private readonly System.ComponentModel.PropertyChangedEventHandler inspectorPropertyChangedHandler;

        private readonly List<VisualizerNodeDto> allNodes = new();
        private readonly Dictionary<Guid, VisualizerNodeDto> allNodeById = new();
        private readonly List<VisualizerLinkDto> allLinks = new();
        private readonly HashSet<Guid> inspectedCrossClusterNeighborIds = new();
        private readonly Dictionary<Guid, HashSet<Guid>> inspectedCrossClusterDiscoveryLinks = new();
        private readonly Dictionary<Guid, HashSet<Guid>> inspectedCrossClusterDiscoveryParents = new();
        private readonly HashSet<Guid> inspectedCrossClusterLinkIds = new();
        private readonly List<Guid> inspectedCrossClusterFrontier = new();
        private readonly List<VisualizerNodeDto> tensorNodes = new();
        private readonly List<VisualizerLinkDto> tensorLinks = new();
        private readonly List<VisualizerNodeDto> tensorVocabularyNodes = new();
        private readonly List<VisualizerLinkDto> tensorVocabularyLinks = new();
        private readonly List<VisualizerNodeDto> layerProjectionNodes = new();
        private readonly List<VisualizerLinkDto> layerProjectionLinks = new();
        private readonly List<VisualizerLinkDto> tokenLayerAttributionLinks = new();
        private readonly List<VisualizerLinkDto> clusterLayerAttributionLinks = new();
        private IReadOnlyList<TensorStatistics> layerProjectionStatistics = Array.Empty<TensorStatistics>();
        private readonly List<VisualizerNodeDto> similarityNodes = new();
        private readonly List<VisualizerLinkDto> similarityLinks = new();
        private readonly List<VisualizerNodeDto> liveNodes = new();
        private readonly List<VisualizerLinkDto> liveLinks = new();
        private LiveReasoningSnapshotDto? liveSnapshot;
        // Loaded saved session shown read-only; null while a live session (or nothing) is shown.
        private LiveReasoningSessionExportDto? liveReplay;
        // True once the live view was closed; late replies from in-flight commands are then dropped.
        private bool liveViewClosed;
        private bool isLiveReasoningBusy;
        private bool hasLiveReasoningSession;
        private bool isLiveSessionCompleted;
        private string liveReasoningStatus = "Enter a prompt and start a live session to step through token generation.";
        private string liveModelSummary = "No .a12 model loaded";
        private string livePromptText = "What is 17 * 23? Think step by step.";
        private string liveTemperatureText = "0.7";
        private string liveTopPText = "0.8";
        private string liveTopKText = "8";
        private string liveSeedText = "1";
        private bool liveUseChatTemplate = true;
        private string liveContinuationText = string.Empty;
        private string liveSessionSummary = "No live session active.";
        private LiveReasoningCandidateRow? selectedLiveCandidate;
        private int selectedLiveLayer;
        private string liveAttentionScaleText = "1.0";
        private string liveMlpScaleText = "1.0";
        private string liveResidualTokenText = string.Empty;
        private string liveResidualStrengthText = "0";
        private string selectedLiveResidualSite = "PostAttention";
        private bool liveInterventionPersistent;
        private string liveInterventionStatus = "No intervention staged.";
        private string liveTraceStatus = "No step trace captured yet.";
        private string liveTokenBiasDeltaText = "0.5";
        private bool liveTokenControlsPersistent;
        private string liveTokenControlsStatus = "No candidate token controls staged.";
        private string liveCandidateSearchText = string.Empty;
        private string liveCandidateSearchStatus = "Showing the current step's top-K candidates.";
        private readonly Dictionary<int, double> liveLogitBiases = new();
        private readonly HashSet<int> liveSuppressedTokens = new();
        private LiveReasoningBranchItem? selectedLiveBranch;
        private int? previewBranchId;
        private int? previewParentBranchId;
        private string livePreviewSummary = "No unadopted preview branch.";
        private string liveBranchDiffStatus = "Select a branch and diff it against the active one.";

        // Sphere-first scoped leaf state (S1-S6): nodes/links loaded on demand for the
        // focused leaf, plus neighbors appended by explicit per-hop reveal.
        private readonly List<VisualizerNodeDto> scopedNodes = new();
        private readonly Dictionary<Guid, VisualizerNodeDto> scopedNodeById = new();
        private readonly Dictionary<Guid, VisualizerNodeDto> scopedDisplayNodeById = new();
        private readonly List<VisualizerLinkDto> scopedLinks = new();
        private readonly HashSet<(Guid AssertionId, Guid SourceId, Guid TargetId)> scopedLinkKeys = new();
        private readonly List<VisualizerNodeDto> scopedNeighborNodes = new();
        private readonly Dictionary<Guid, VisualizerNodeDto> scopedNeighborById = new();
        private readonly List<VisualizerLinkDto> scopedNeighborLinks = new();
        private readonly HashSet<(Guid AssertionId, Guid SourceId, Guid TargetId)> scopedNeighborLinkKeys = new();
        private string? scopeBucketKey;
        private string? scopeClusterKey;
        private bool scopeLoaded;
        private int scopeLoadedNodeCount;
        private int scopeTotalNodeCount;
        private int scopeTotalLinkCount;
        private bool isScopeTruncated;
        private string scopeStatusText = string.Empty;
        private CancellationTokenSource? scopeCancellation;
        private Task? scopeLoadTask;
        private bool scopedNeighborFetchPending;
        private bool isApplyingFilters;
        private bool filtersApplyPending;
        private int scopeGeneration;
        private int renderedSubClusterSphereCount;
        private int totalSubClusterSphereCount;

        private string searchText = string.Empty;
        private string targetKindFilter = "All";
        private string viewMode = StandardViewMode;
        private bool isTensorProjectionBusy;
        private string tensorProjectionStatus = "Load a model to project its tensor architecture.";
        private bool isLayerProjectionBusy;
        private string layerProjectionStatus = "Load a model and project its virtual layer hubs.";
        private bool isTokenLayerAttributionBusy;
        private string tokenLayerAttributionStatus = "Select a Model token to project its measured layer projection norms.";
        private bool isClusterLayerAttributionBusy;
        private string clusterLayerAttributionStatus = "Project measured layer norms for up to 64 visible Model tokens.";
        private int clusterNodeBudget = 2000;
        private string clusterFocusStatus = "Overview: all loaded layout buckets are visible.";
        private string crossClusterRevealStatus = "Focus a cluster and inspect one of its nodes to reveal cross-cluster neighbors.";
        private VisualizerClusterFocusOption selectedClusterFocus = new("__overview__", 0, isOverview: true);
        private Guid? crossClusterRevealAnchorId;
        private string? crossClusterRevealFocusKey;
        private int crossClusterRevealHop;
        private bool crossClusterRevealInitialized;
        private int topKNeighbors = 10;
        private bool isSimilarityProjectionBusy;
        private string similarityProjectionStatus = "Select a Model token to project its nearest embedding neighbors.";
        private bool isClusterSimilarityProjectionBusy;
        private string clusterSimilarityProjectionStatus = "Project bounded top-K neighbors for Model tokens in the current overview or focus.";
        private double minTrustFilter;
        private bool showClusterSpheres = true;
        private bool showSphereLabels = true;
        private int leafNodeCeiling = 25_000;
        private VisualizerOverviewDto? visualizerOverview;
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

        // View Settings: navigation, mesh scale, cluster budget, weight threshold, and camera/label toggles
        private double movementSpeed = 1.0;
        private double rotationSpeed = 1.0;
        private double meshScale = 1.0;
        private double minWeightThreshold;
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
        private double snapshotProgressPercent;
        private string snapshotProgressStatus = "Idle";
        private VisualizerLayoutDto? layout;

        /// <summary>Gets the collection of nodes currently visible after filtering.</summary>
        public ObservableCollection<VisualizerNodeDto> VisibleNodes { get; } = new();

        /// <summary>Gets the collection of links currently visible after filtering.</summary>
        public ObservableCollection<VisualizerLinkDto> VisibleLinks { get; } = new();

        /// <summary>Gets the virtual spoke and sphere geometry from the latest snapshot.</summary>
        public VisualizerLayoutDto? Layout
        {
            get => IsLiveViewMode ? null : layout;
            private set => SetProperty(ref layout, value);
        }

        /// <summary>Gets available target kind filter options.</summary>
        public ObservableCollection<string> AvailableTargetKinds { get; } = new()
        {
            "All", "Word", "Model", "Tensor", "ModelLayer", "VocabularyCluster", "Sense", "Sentence", "Symbol", "Source", "Group", "Function", "Usage"
        };

        /// <summary>Gets the view modes currently supported by the Visualizer.</summary>
        public ObservableCollection<string> AvailableViewModes { get; } = new()
        {
            StandardViewMode,
            SemanticViewMode,
            TensorViewMode,
            TokenViewMode,
            LiveReasoningViewMode
        };

        /// <summary>Gets primary layout buckets that can be focused from the current snapshot.</summary>
        public ObservableCollection<VisualizerClusterFocusOption> AvailableClusterFocus { get; } = new()
        {
            new VisualizerClusterFocusOption("__overview__", 0, isOverview: true)
        };

        /// <summary>Gets populated primary category buckets rendered at the hierarchy root.</summary>
        public ObservableCollection<VisualizerLayoutBucketDto> VisiblePrimaryBuckets { get; } = new();

        /// <summary>Gets bounded, deterministic sphere geometry for persisted sub-clusters in the current focus scope.</summary>
        public ObservableCollection<VisualizerSubClusterSphereDto> VisibleSubClusterSpheres { get; } = new();

        /// <summary>Gets bounded macro-overview badges for primary layout buckets.</summary>
        public ObservableCollection<VisualizerMacroHubBadgeDto> MacroHubBadges { get; } = new();

        /// <summary>Gets bounded aggregated links between macro-overview buckets.</summary>
        public ObservableCollection<VisualizerAggregatedInterClusterLinkDto> MacroInterClusterLinks { get; } = new();

        /// <summary>Gets top-weighted node landmarks from the loaded snapshot while at macro overview.</summary>
        public ObservableCollection<VisualizerNodeDto> MacroLandmarks { get; } = new();

        /// <summary>Gets or sets the focused layout bucket; selecting the overview restores all loaded buckets.</summary>
        public VisualizerClusterFocusOption SelectedClusterFocus
        {
            get => selectedClusterFocus;
            set
            {
                if (value is null || !SetProperty(ref selectedClusterFocus, value)) return;
                ResetInspectedCrossClusterReveal();
                NotifyHierarchyPresentationChanged();
                BeginScopeLoad();
                RebuildVisibleSubClusterSpheres();
                RebuildMacroOverview();
                ApplyFilters();
                // Sphere-first leaves frame after their scoped nodes arrive; parent levels
                // already have all sphere geometry and frame immediately.
                bool deferFrameUntilScope = IsSphereFirstView && IsClusterLeafLevel;
                if (!deferFrameUntilScope) FrameAllRequestId++;
                UpdateClusterFocusStatus();
                ReturnToOverviewCommand?.RaiseCanExecuteChanged();
                GoBackCommand?.RaiseCanExecuteChanged();
            }
        }

        /// <summary>Gets whether one primary layout bucket is focused and cluster navigation is active.</summary>
        public bool IsClusterFocused => !selectedClusterFocus.IsOverview && IsClusterNavigationAvailable;

        /// <summary>Gets whether the current view can navigate primary layout buckets.</summary>
        public bool IsClusterNavigationAvailable => Layout is not null && ViewMode != TensorViewMode && !IsLiveViewMode;

        /// <summary>Gets whether the live reasoning view mode is selected.</summary>
        public bool IsLiveViewMode => ViewMode == LiveReasoningViewMode;

        /// <summary>Gets or sets the maximum number of loaded-snapshot nodes revealed in a focused bucket [500, 15,000].</summary>
        public int ClusterNodeBudget
        {
            get => clusterNodeBudget;
            set
            {
                int clamped = Math.Clamp(value, 500, 15_000);
                if (SetProperty(ref clusterNodeBudget, clamped))
                {
                    ApplyFilters();
                    if (IsClusterFocused)
                    {
                        FrameAllRequestId++;
                        UpdateClusterFocusStatus();
                    }
                }
            }
        }

        /// <summary>Gets or sets whether the sphere-first cluster spheres drive the Standard/Semantic navigation model (S1).</summary>
        public bool ShowClusterSpheres
        {
            get => showClusterSpheres;
            set
            {
                if (!SetProperty(ref showClusterSpheres, value)) return;
                NotifyHierarchyPresentationChanged();
                if (!value)
                {
                    CancelScopeLoad();
                    ClearScopedState();
                }
                else
                {
                    BeginScopeLoad();
                }
                RebuildVisibleSubClusterSpheres();
                ApplyFilters();
                FrameAllRequestId++;
                LoadMoreLeafCommand?.RaiseCanExecuteChanged();
            }
        }

        /// <summary>Gets or sets whether primary/sub-cluster sphere labels are drawn (S1/S2).</summary>
        public bool ShowSphereLabels
        {
            get => showSphereLabels;
            set => SetProperty(ref showSphereLabels, value);
        }

        /// <summary>
        /// Gets or sets the configurable leaf safety ceiling (S3, default 25,000): the maximum
        /// number of leaf nodes loaded per scope page in sphere-first mode. Beyond the ceiling
        /// the status reports <c>Showing N of M</c> and <see cref="LoadMoreLeafCommand"/> pages.
        /// </summary>
        public int LeafNodeCeiling
        {
            get => leafNodeCeiling;
            set
            {
                int clamped = Math.Clamp(value, 100, 250_000);
                if (!SetProperty(ref leafNodeCeiling, clamped)) return;
                if (IsScopeSourceActive)
                {
                    BeginScopeLoad();
                }
                else
                {
                    ApplyFilters();
                }
            }
        }

        /// <summary>Gets the cached sphere-first full-store overview built at refresh time, when available.</summary>
        public VisualizerOverviewDto? Overview
        {
            get => visualizerOverview;
            private set
            {
                if (SetProperty(ref visualizerOverview, value))
                {
                    OnPropertyChanged(nameof(IsSphereFirstOverview));
                    OnPropertyChanged(nameof(FocusedSphereKey));
                }
            }
        }

        /// <summary>Gets whether the sphere-first model applies (Standard/Semantic graph views with spheres shown).</summary>
        public bool IsSphereFirstView =>
            ShowClusterSpheres && Layout is not null &&
            (ViewMode == StandardViewMode || ViewMode == SemanticViewMode);

        /// <summary>Gets whether nodes/links are hidden behind spheres (overview or a primary sphere with sub-clusters).</summary>
        public bool IsSphereFirstOverview =>
            IsSphereFirstView && (SelectedClusterFocus.IsOverview || IsPrimaryWithSubClustersFocused);

        /// <summary>Gets whether the 3D control should render the hierarchical sphere-first scene.</summary>
        public bool IsHierarchyScene => IsSphereFirstView;

        /// <summary>Gets whether cluster spheres are active in the current view mode.</summary>
        public bool ShowSceneClusterSpheres => ShowClusterSpheres && IsSphereFirstView;

        /// <summary>Gets whether the root primary category shells are the current hierarchy level.</summary>
        public bool ShowPrimarySpheres => IsSphereFirstView && !IsClusterFocused;

        /// <summary>Gets whether axial arms joining the root categories to the centre anchor are shown.</summary>
        public bool ShowClusterArms => ShowPrimarySpheres;

        /// <summary>Gets whether sphere-first cluster focus is at a leaf whose nodes are (or will be) shown.</summary>
        public bool IsClusterLeafLevel => IsClusterFocused && (SelectedClusterFocus.IsSubCluster || !HasSubClusters(SelectedClusterFocus.Key));

        /// <summary>Gets whether a Back action returns to a previous cluster hierarchy level.</summary>
        public bool CanGoBack => IsClusterFocused;

        /// <summary>Gets the focused sphere key for the 3D control (bucket key or sub-cluster focus key), or null at overview.</summary>
        public string? FocusedSphereKey =>
            IsSphereFirstView && !SelectedClusterFocus.IsOverview ? SelectedClusterFocus.Key : null;

        /// <summary>Gets whether the focused primary bucket has persisted sub-clusters (so it shows spheres, not nodes).</summary>
        private bool IsPrimaryWithSubClustersFocused =>
            IsClusterFocused && !SelectedClusterFocus.IsSubCluster && HasSubClusters(SelectedClusterFocus.Key);

        /// <summary>Gets whether the latest scope page was truncated by the leaf ceiling or link cap.</summary>
        public bool IsScopeTruncated
        {
            get => isScopeTruncated;
            private set => SetProperty(ref isScopeTruncated, value);
        }

        /// <summary>Gets the number of leaf nodes loaded into the current scope (all pages).</summary>
        public int ScopeLoadedNodeCount => scopeLoadedNodeCount;

        /// <summary>Gets the whole-leaf node total reported by the current scope.</summary>
        public int ScopeTotalNodeCount => scopeTotalNodeCount;

        /// <summary>Gets the whole-leaf internal link total reported by the current scope.</summary>
        public int ScopeTotalLinkCount => scopeTotalLinkCount;

        /// <summary>Gets the <c>Showing N of M nodes</c> leaf scope status, or empty when no scope is loaded.</summary>
        public string ScopeStatusText
        {
            get => scopeStatusText;
            private set => SetProperty(ref scopeStatusText, value);
        }

        /// <summary>Gets the 64-sphere cap status, or empty when every sub-cluster sphere fits.</summary>
        public string SubClusterSphereStatus =>
            totalSubClusterSphereCount > renderedSubClusterSphereCount && totalSubClusterSphereCount > 0
                ? $"Showing {renderedSubClusterSphereCount:N0} of {totalSubClusterSphereCount:N0} sub-cluster spheres; use the focus list for the rest."
                : string.Empty;

        /// <summary>Gets the current focused-bucket or overview status.</summary>
        public string ClusterFocusStatus
        {
            get => clusterFocusStatus;
            private set => SetProperty(ref clusterFocusStatus, value);
        }

        /// <summary>Gets the status of the bounded one-hop-at-a-time cross-cluster reveal.</summary>
        public string CrossClusterRevealStatus
        {
            get => crossClusterRevealStatus;
            private set => SetProperty(ref crossClusterRevealStatus, value);
        }

        /// <summary>Gets whether the tensor architecture view is selected.</summary>
        public bool IsTensorViewMode => ViewMode == TensorViewMode;

        /// <summary>Gets whether the projected semantic/layer view is selected.</summary>
        public bool IsSemanticViewMode => ViewMode == SemanticViewMode;

        /// <summary>Gets whether model tensor statistics are being projected.</summary>
        public bool IsTensorProjectionBusy
        {
            get => isTensorProjectionBusy;
            private set
            {
                if (SetProperty(ref isTensorProjectionBusy, value))
                {
                    LoadTensorProjectionCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the tensor architecture loading status.</summary>
        public string TensorProjectionStatus
        {
            get => tensorProjectionStatus;
            private set => SetProperty(ref tensorProjectionStatus, value);
        }

        /// <summary>Gets whether virtual transformer layer hubs are being projected.</summary>
        public bool IsLayerProjectionBusy
        {
            get => isLayerProjectionBusy;
            private set
            {
                if (SetProperty(ref isLayerProjectionBusy, value))
                {
                    ProjectLayerHubsCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the current virtual layer-hub projection status.</summary>
        public string LayerProjectionStatus
        {
            get => layerProjectionStatus;
            private set => SetProperty(ref layerProjectionStatus, value);
        }

        /// <summary>Gets whether selected-token layer attribution is being computed.</summary>
        public bool IsTokenLayerAttributionBusy
        {
            get => isTokenLayerAttributionBusy;
            private set
            {
                if (SetProperty(ref isTokenLayerAttributionBusy, value))
                {
                    ProjectTokenLayerAttributionCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the status of the latest selected-token layer attribution.</summary>
        public string TokenLayerAttributionStatus
        {
            get => tokenLayerAttributionStatus;
            private set => SetProperty(ref tokenLayerAttributionStatus, value);
        }

        /// <summary>Gets whether bounded cluster-to-layer attribution is running.</summary>
        public bool IsClusterLayerAttributionBusy
        {
            get => isClusterLayerAttributionBusy;
            private set
            {
                if (SetProperty(ref isClusterLayerAttributionBusy, value))
                {
                    ProjectClusterLayerAttributionCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the status of the bounded cluster-to-layer attribution projection.</summary>
        public string ClusterLayerAttributionStatus
        {
            get => clusterLayerAttributionStatus;
            private set => SetProperty(ref clusterLayerAttributionStatus, value);
        }

        /// <summary>Gets or sets the active graph view mode.</summary>
        public string ViewMode
        {
            get => viewMode;
            set
            {
                if (SetProperty(ref viewMode, value))
                {
                    ResetClusterFocusForModeChange();
                    NotifyHierarchyPresentationChanged();
                    OnPropertyChanged(nameof(IsLiveViewMode));
                    OnPropertyChanged(nameof(Layout));
                    BeginScopeLoad();
                    RebuildVisibleSubClusterSpheres();
                    RebuildMacroOverview();
                    ApplyFilters();
                    StatusMessage = value switch
                    {
                        SemanticViewMode => "Semantic view hides structural and BPE edges; select a Model token for top-K neighbors or load virtual layer hubs.",
                        TensorViewMode => "Tensor view requires loading tensor statistics from the currently loaded model.",
                        TokenViewMode => "Token mode shows Model-part-of-speech words and bpe_merge links; select a Model token to project top-K cosine neighbors.",
                        LiveReasoningViewMode => "Live Reasoning steps the loaded model one token at a time without loading the graph snapshot. Use the Live Reasoning tab to start or control a session.",
                        _ => "Standard knowledge graph view."
                    };
                    OnPropertyChanged(nameof(IsTensorViewMode));
                    OnPropertyChanged(nameof(IsSemanticViewMode));
                    OnPropertyChanged(nameof(IsClusterFocused));
                    OnPropertyChanged(nameof(IsClusterNavigationAvailable));
                    OnPropertyChanged(nameof(IsSimilarityProjectionView));
                    ReturnToOverviewCommand?.RaiseCanExecuteChanged();
                    GoBackCommand?.RaiseCanExecuteChanged();
                    FrameAllRequestId++;
                    ProjectLayerHubsCommand?.RaiseCanExecuteChanged();
                    ProjectTokenSimilaritiesCommand?.RaiseCanExecuteChanged();
                    ProjectClusterSimilaritiesCommand?.RaiseCanExecuteChanged();
                    ProjectTokenLayerAttributionCommand?.RaiseCanExecuteChanged();
                    ProjectClusterLayerAttributionCommand?.RaiseCanExecuteChanged();
                    if (!IsSemanticViewMode)
                    {
                        tokenLayerAttributionLinks.Clear();
                        clusterLayerAttributionLinks.Clear();
                        ClusterLayerAttributionStatus = "Project measured layer norms for up to 64 visible Model tokens.";
                    }
                }
            }
        }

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

        /// <summary>Gets or sets the minimum confidence shown for non-structural, non-staged links [0, 1].</summary>
        public double MinWeightThreshold
        {
            get => minWeightThreshold;
            set
            {
                double clamped = double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0;
                if (SetProperty(ref minWeightThreshold, clamped))
                {
                    RebuildMacroOverview();
                    ApplyFilters();
                }
            }
        }

        /// <summary>Gets or sets the maximum number of AVX2 cosine neighbors projected per selected Model token [1, 32].</summary>
        public int TopKNeighbors
        {
            get => topKNeighbors;
            set
            {
                int clamped = Math.Clamp(value, 1, 32);
                if (SetProperty(ref topKNeighbors, clamped))
                {
                    ProjectTokenSimilaritiesCommand.RaiseCanExecuteChanged();
                    ProjectClusterSimilaritiesCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets whether the current view mode supports embedding-similarity projections.</summary>
        public bool IsSimilarityProjectionView => ViewMode == SemanticViewMode || ViewMode == TokenViewMode;

        /// <summary>Gets whether the selected node is a Model vocabulary token.</summary>
        public bool IsModelTokenSelected => Inspector.SelectedNode?.ModelTokenId.HasValue == true;

        /// <summary>Gets whether the selected Model token is a persisted snapshot node rather than a virtual neighbor.</summary>
        public bool IsPersistedModelTokenSelected =>
            Inspector.SelectedNode is { IsVirtual: false, ModelTokenId: not null };

        /// <summary>Gets whether top-K similarity projection is running.</summary>
        public bool IsSimilarityProjectionBusy
        {
            get => isSimilarityProjectionBusy;
            private set
            {
                if (SetProperty(ref isSimilarityProjectionBusy, value))
                {
                    ProjectTokenSimilaritiesCommand.RaiseCanExecuteChanged();
                    ProjectClusterSimilaritiesCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the latest top-K similarity projection status.</summary>
        public string SimilarityProjectionStatus
        {
            get => similarityProjectionStatus;
            private set => SetProperty(ref similarityProjectionStatus, value);
        }

        /// <summary>Gets whether bounded cluster-wide top-K projection is running.</summary>
        public bool IsClusterSimilarityProjectionBusy
        {
            get => isClusterSimilarityProjectionBusy;
            private set
            {
                if (SetProperty(ref isClusterSimilarityProjectionBusy, value))
                {
                    ProjectClusterSimilaritiesCommand.RaiseCanExecuteChanged();
                    ProjectTokenSimilaritiesCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the latest bounded cluster-wide similarity projection status.</summary>
        public string ClusterSimilarityProjectionStatus
        {
            get => clusterSimilarityProjectionStatus;
            private set => SetProperty(ref clusterSimilarityProjectionStatus, value);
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
                    RebuildMacroOverview();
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

        /// <summary>Gets the current snapshot build percentage.</summary>
        public double SnapshotProgressPercent
        {
            get => snapshotProgressPercent;
            private set => SetProperty(ref snapshotProgressPercent, Math.Clamp(value, 0, 100));
        }

        /// <summary>Gets the current snapshot build stage label.</summary>
        public string SnapshotProgressStatus
        {
            get => snapshotProgressStatus;
            private set => SetProperty(ref snapshotProgressStatus, value);
        }

        /// <summary>Gets the command to reload the 3D graph snapshot from Core.</summary>
        public AsyncRelayCommand RefreshSnapshotCommand { get; }

        /// <summary>Gets the command to build a virtual tensor/layer projection from the loaded model.</summary>
        public AsyncRelayCommand LoadTensorProjectionCommand { get; }

        /// <summary>Gets the command to project virtual layer hubs from loaded-model tensor statistics.</summary>
        public AsyncRelayCommand ProjectLayerHubsCommand { get; }

        /// <summary>Gets the command to project one selected Model token's measured layer norms.</summary>
        public AsyncRelayCommand ProjectTokenLayerAttributionCommand { get; }

        /// <summary>Gets the command to project layer norms for at most 64 visible Model tokens.</summary>
        public AsyncRelayCommand ProjectClusterLayerAttributionCommand { get; }

        /// <summary>Gets the command to project top-K embedding neighbors for the selected Model token.</summary>
        public AsyncRelayCommand ProjectTokenSimilaritiesCommand { get; }

        /// <summary>Gets the bounded command to project top-K neighbors for Model tokens in the current cluster scope.</summary>
        public AsyncRelayCommand ProjectClusterSimilaritiesCommand { get; }

        /// <summary>Gets the command to return to the overview across all loaded layout buckets.</summary>
        public RelayCommand ReturnToOverviewCommand { get; }

        /// <summary>Gets the command to navigate back one cluster hierarchy level.</summary>
        public RelayCommand GoBackCommand { get; }

        /// <summary>Gets the command to reveal the next cross-cluster neighbor hop (snapshot or on-demand scoped fetch).</summary>
        public AsyncRelayCommand RevealNextCrossClusterHopCommand { get; }

        /// <summary>Gets the command to load the next leaf scope page beyond the leaf ceiling (Load more).</summary>
        public AsyncRelayCommand LoadMoreLeafCommand { get; }

        /// <summary>Gets the command used by Graph3DControl when a primary layout bucket sphere is picked.</summary>
        public RelayCommand<string> FocusClusterCommand { get; }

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

        /// <summary>Gets the command to start or reset a live token-step reasoning session.</summary>
        public AsyncRelayCommand StartLiveReasoningCommand { get; }

        /// <summary>Gets the command to sample and commit the next token in the active live session.</summary>
        public AsyncRelayCommand StepLiveReasoningCommand { get; }

        /// <summary>Gets the command to force the selected next-token candidate in the active live session.</summary>
        public AsyncRelayCommand CommitSelectedLiveCandidateCommand { get; }

        /// <summary>Gets the command to close the active live reasoning session.</summary>
        public RelayCommand CloseLiveReasoningSessionCommand { get; }

        /// <summary>Gets whether a live reasoning request is running.</summary>
        public bool IsLiveReasoningBusy
        {
            get => isLiveReasoningBusy;
            private set
            {
                if (SetProperty(ref isLiveReasoningBusy, value))
                {
                    RaiseLiveCommandStates();
                }
            }
        }

        /// <summary>Gets whether a live reasoning session is active in the service.</summary>
        public bool HasLiveReasoningSession
        {
            get => hasLiveReasoningSession;
            private set
            {
                if (SetProperty(ref hasLiveReasoningSession, value))
                {
                    RaiseLiveCommandStates();
                }
            }
        }

        /// <summary>Gets whether the active live reasoning branch is completed.</summary>
        public bool IsLiveSessionCompleted
        {
            get => isLiveSessionCompleted;
            private set
            {
                if (SetProperty(ref isLiveSessionCompleted, value))
                {
                    RaiseLiveCommandStates();
                }
            }
        }

        /// <summary>Gets the live reasoning status line.</summary>
        public string LiveReasoningStatus
        {
            get => liveReasoningStatus;
            private set => SetProperty(ref liveReasoningStatus, value);
        }

        /// <summary>Gets the loaded-model summary shown in the Live Reasoning panel.</summary>
        public string LiveModelSummary
        {
            get => liveModelSummary;
            private set => SetProperty(ref liveModelSummary, value);
        }

        /// <summary>Gets or sets the live reasoning prompt text.</summary>
        public string LivePromptText
        {
            get => livePromptText;
            set => SetProperty(ref livePromptText, value);
        }

        /// <summary>Gets or sets the live sampling temperature text.</summary>
        public string LiveTemperatureText
        {
            get => liveTemperatureText;
            set => SetProperty(ref liveTemperatureText, value);
        }

        /// <summary>Gets or sets the live nucleus top-p text.</summary>
        public string LiveTopPText
        {
            get => liveTopPText;
            set => SetProperty(ref liveTopPText, value);
        }

        /// <summary>Gets or sets the live top-K candidate count text.</summary>
        public string LiveTopKText
        {
            get => liveTopKText;
            set => SetProperty(ref liveTopKText, value);
        }

        /// <summary>Gets or sets the live deterministic seed text.</summary>
        public string LiveSeedText
        {
            get => liveSeedText;
            set => SetProperty(ref liveSeedText, value);
        }

        /// <summary>Gets or sets whether live prompt formatting applies the model chat template.</summary>
        public bool LiveUseChatTemplate
        {
            get => liveUseChatTemplate;
            set => SetProperty(ref liveUseChatTemplate, value);
        }

        /// <summary>Gets the active branch's continuation text.</summary>
        public string LiveContinuationText
        {
            get => liveContinuationText;
            private set => SetProperty(ref liveContinuationText, value);
        }

        /// <summary>Gets the live session summary line.</summary>
        public string LiveSessionSummary
        {
            get => liveSessionSummary;
            private set => SetProperty(ref liveSessionSummary, value);
        }

        /// <summary>Gets the ranked next-token candidate rows for the active step.</summary>
        public ObservableCollection<LiveReasoningCandidateRow> LiveCandidates { get; } = new();

        /// <summary>Gets or sets the candidate selected for forced commit.</summary>
        public LiveReasoningCandidateRow? SelectedLiveCandidate
        {
            get => selectedLiveCandidate;
            set
            {
                if (SetProperty(ref selectedLiveCandidate, value))
                {
                    RaiseLiveCommandStates();
                }
            }
        }

        /// <summary>Gets the latest live reasoning snapshot, or null when no session has produced one.</summary>
        public LiveReasoningSnapshotDto? LiveSnapshot => liveSnapshot;

        /// <summary>Gets the command to stage the configured intervention on the active live session.</summary>
        public AsyncRelayCommand StageLiveInterventionCommand { get; }

        /// <summary>Gets the command to clear the pending live intervention.</summary>
        public AsyncRelayCommand ClearLiveInterventionCommand { get; }

        /// <summary>Gets the command to reset all head gates to identity.</summary>
        public RelayCommand ResetLiveHeadGatesCommand { get; }

        /// <summary>Gets the command to preview the selected candidate on a new branch.</summary>
        public AsyncRelayCommand PreviewSelectedCandidateCommand { get; }

        /// <summary>Gets the command to adopt the active unadopted preview branch.</summary>
        public RelayCommand AdoptPreviewBranchCommand { get; }

        /// <summary>Gets the command to discard the preview branch and return to its parent branch.</summary>
        public AsyncRelayCommand DiscardPreviewBranchCommand { get; }

        /// <summary>Gets the command to fork the active branch into a new active branch.</summary>
        public AsyncRelayCommand ForkActiveBranchCommand { get; }

        /// <summary>Gets the command to activate the selected live branch.</summary>
        public AsyncRelayCommand ActivateSelectedLiveBranchCommand { get; }

        /// <summary>Gets the command to discard the selected non-active live branch.</summary>
        public AsyncRelayCommand DiscardSelectedLiveBranchCommand { get; }

        /// <summary>Gets the command to compare the selected branch with the active branch.</summary>
        public RelayCommand DiffSelectedLiveBranchCommand { get; }

        /// <summary>Gets the command to add the bias delta to the selected next-token candidate.</summary>
        public AsyncRelayCommand BiasSelectedCandidateUpCommand { get; }

        /// <summary>Gets the command to subtract the bias delta from the selected next-token candidate.</summary>
        public AsyncRelayCommand BiasSelectedCandidateDownCommand { get; }

        /// <summary>Gets the command to suppress the selected next-token candidate.</summary>
        public AsyncRelayCommand SuppressSelectedCandidateCommand { get; }

        /// <summary>Gets the command to clear all candidate logit biases and suppressions.</summary>
        public AsyncRelayCommand ClearLiveTokenControlsCommand { get; }

        /// <summary>Gets the command to apply the sampling fields to the active live session without restarting it.</summary>
        public AsyncRelayCommand ApplyLiveSamplingCommand { get; }

        /// <summary>Gets the command to search the full vocabulary and show the matches in the candidate list.</summary>
        public AsyncRelayCommand SearchLiveCandidatesCommand { get; }

        /// <summary>Gets the command to restore the current step's top-K candidate list after a search.</summary>
        public RelayCommand ClearLiveCandidateSearchCommand { get; }

        /// <summary>Gets the command to save the active live session as JSON.</summary>
        public AsyncRelayCommand ExportLiveSessionCommand { get; }

        /// <summary>Gets the command to load a saved live session for read-only replay.</summary>
        public AsyncRelayCommand ReplayLiveSessionCommand { get; }

        /// <summary>Gets whether a saved session is currently loaded for read-only replay.</summary>
        public bool IsLiveReplayActive => liveReplay is not null;

        /// <summary>Gets selectable live branches for the active session.</summary>
        public ObservableCollection<LiveReasoningBranchItem> LiveBranches { get; } = new();

        /// <summary>Gets or sets the branch selected in the branch controls.</summary>
        public LiveReasoningBranchItem? SelectedLiveBranch
        {
            get => selectedLiveBranch;
            set
            {
                if (SetProperty(ref selectedLiveBranch, value))
                {
                    // In replay mode the branch list is the only navigation, so show its text.
                    if (liveReplay is not null)
                    {
                        LiveContinuationText = value?.Text ?? string.Empty;
                    }
                    RaiseLiveCommandStates();
                }
            }
        }

        /// <summary>Gets selectable transformer layer indices for intervention and trace controls.</summary>
        public ObservableCollection<int> LiveLayerOptions { get; } = new() { 0 };

        /// <summary>Gets or sets the layer targeted by the intervention controls and head trace rows.</summary>
        public int SelectedLiveLayer
        {
            get => selectedLiveLayer;
            set
            {
                int clamped = LiveLayerOptions.Count > 0
                    ? Math.Clamp(value, 0, LiveLayerOptions.Count - 1)
                    : Math.Max(0, value);
                if (SetProperty(ref selectedLiveLayer, clamped))
                {
                    RebuildLiveHeadTraceRows();
                    UpdateLiveTraceStatus();
                }
            }
        }

        /// <summary>Gets editable per-head gate rows for the selected intervention layer.</summary>
        public ObservableCollection<LiveHeadGateRow> LiveHeadGateRows { get; } = new();

        /// <summary>Gets residual norm rows for every layer from the last forward trace.</summary>
        public ObservableCollection<LiveLayerTraceRow> LiveLayerTraceRows { get; } = new();

        /// <summary>Gets head norm and attention rows for the selected layer from the last forward trace.</summary>
        public ObservableCollection<LiveHeadTraceRow> LiveHeadTraceRows { get; } = new();

        /// <summary>Gets the selectable residual steering sites.</summary>
        public IReadOnlyList<string> LiveResidualSiteOptions { get; } = new[] { "PostAttention", "PostMlp" };

        /// <summary>Gets or sets the attention residual scale text for the selected layer.</summary>
        public string LiveAttentionScaleText
        {
            get => liveAttentionScaleText;
            set => SetProperty(ref liveAttentionScaleText, value);
        }

        /// <summary>Gets or sets the MLP residual scale text for the selected layer.</summary>
        public string LiveMlpScaleText
        {
            get => liveMlpScaleText;
            set => SetProperty(ref liveMlpScaleText, value);
        }

        /// <summary>Gets or sets the residual steering direction token id text.</summary>
        public string LiveResidualTokenText
        {
            get => liveResidualTokenText;
            set => SetProperty(ref liveResidualTokenText, value);
        }

        /// <summary>Gets or sets the residual steering strength text.</summary>
        public string LiveResidualStrengthText
        {
            get => liveResidualStrengthText;
            set => SetProperty(ref liveResidualStrengthText, value);
        }

        /// <summary>Gets or sets the selected residual steering site ("PostAttention" or "PostMlp").</summary>
        public string SelectedLiveResidualSite
        {
            get => selectedLiveResidualSite;
            set => SetProperty(ref selectedLiveResidualSite, value);
        }

        /// <summary>Gets or sets whether staged interventions remain active across commits until cleared.</summary>
        public bool LiveInterventionPersistent
        {
            get => liveInterventionPersistent;
            set => SetProperty(ref liveInterventionPersistent, value);
        }

        /// <summary>Gets the status of the pending single-step intervention.</summary>
        public string LiveInterventionStatus
        {
            get => liveInterventionStatus;
            private set => SetProperty(ref liveInterventionStatus, value);
        }

        /// <summary>Gets the status line for the last forward trace.</summary>
        public string LiveTraceStatus
        {
            get => liveTraceStatus;
            private set => SetProperty(ref liveTraceStatus, value);
        }

        /// <summary>Gets or sets the logit bias delta text applied by the bias candidate commands.</summary>
        public string LiveTokenBiasDeltaText
        {
            get => liveTokenBiasDeltaText;
            set => SetProperty(ref liveTokenBiasDeltaText, value);
        }

        /// <summary>Gets or sets whether candidate bias/suppression controls persist across commits until cleared.</summary>
        public bool LiveTokenControlsPersistent
        {
            get => liveTokenControlsPersistent;
            set => SetProperty(ref liveTokenControlsPersistent, value);
        }

        /// <summary>Gets the status of active candidate logit biases and suppressions.</summary>
        public string LiveTokenControlsStatus
        {
            get => liveTokenControlsStatus;
            private set => SetProperty(ref liveTokenControlsStatus, value);
        }

        /// <summary>Gets or sets the full-vocabulary candidate search text (token id or decoded text).</summary>
        public string LiveCandidateSearchText
        {
            get => liveCandidateSearchText;
            set
            {
                if (SetProperty(ref liveCandidateSearchText, value))
                {
                    RaiseLiveCommandStates();
                }
            }
        }

        /// <summary>Gets the candidate search status line.</summary>
        public string LiveCandidateSearchStatus
        {
            get => liveCandidateSearchStatus;
            private set => SetProperty(ref liveCandidateSearchStatus, value);
        }

        /// <summary>Gets the preview-branch status description.</summary>
        public string LivePreviewSummary
        {
            get => livePreviewSummary;
            private set => SetProperty(ref livePreviewSummary, value);
        }

        /// <summary>Gets the summary comparing the selected branch with the active branch.</summary>
        public string LiveBranchDiffStatus
        {
            get => liveBranchDiffStatus;
            private set => SetProperty(ref liveBranchDiffStatus, value);
        }

        /// <summary>Gets whether an unadopted preview branch is active.</summary>
        public bool HasPreviewBranch => previewBranchId.HasValue;

        /// <summary>Gets the active unadopted preview branch id, or null.</summary>
        public int? PreviewBranchId => previewBranchId;

        /// <summary>Gets the parent branch id of the active unadopted preview branch, or null.</summary>
        public int? PreviewParentBranchId => previewParentBranchId;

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
            liveModelSummary = engineService.LoadedModelSummary;

            RefreshSnapshotCommand = new AsyncRelayCommand(RefreshSnapshotAsync, () => !IsBusy);
            StartLiveReasoningCommand = new AsyncRelayCommand(
                StartLiveReasoningAsync,
                () => !IsLiveReasoningBusy && engineService.IsModelLoaded);
            StepLiveReasoningCommand = new AsyncRelayCommand(
                StepLiveReasoningAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && !IsLiveSessionCompleted &&
                      liveSnapshot?.Distribution is not null);
            CommitSelectedLiveCandidateCommand = new AsyncRelayCommand(
                CommitSelectedLiveCandidateAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && !IsLiveSessionCompleted &&
                      liveSnapshot?.Distribution is not null && SelectedLiveCandidate is not null);
            CloseLiveReasoningSessionCommand = new RelayCommand(
                CloseLiveReasoningSession,
                () => !IsLiveReasoningBusy && HasLiveReasoningSession);
            StageLiveInterventionCommand = new AsyncRelayCommand(
                StageLiveInterventionAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && !IsLiveSessionCompleted);
            ClearLiveInterventionCommand = new AsyncRelayCommand(
                ClearLiveInterventionAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && liveSnapshot?.HasPendingIntervention == true);
            ResetLiveHeadGatesCommand = new RelayCommand(ResetLiveHeadGates);
            PreviewSelectedCandidateCommand = new AsyncRelayCommand(
                PreviewSelectedCandidateAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && !IsLiveSessionCompleted &&
                      SelectedLiveCandidate is not null && liveSnapshot?.Distribution is not null && !HasPreviewBranch);
            AdoptPreviewBranchCommand = new RelayCommand(
                AdoptPreviewBranch,
                () => HasPreviewBranch && !IsLiveReasoningBusy);
            DiscardPreviewBranchCommand = new AsyncRelayCommand(
                DiscardPreviewBranchAsync,
                () => HasPreviewBranch && !IsLiveReasoningBusy);
            ForkActiveBranchCommand = new AsyncRelayCommand(
                ForkActiveBranchAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && !IsLiveSessionCompleted && !HasPreviewBranch);
            ActivateSelectedLiveBranchCommand = new AsyncRelayCommand(
                ActivateSelectedLiveBranchAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && SelectedLiveBranch is { IsActive: false });
            DiscardSelectedLiveBranchCommand = new AsyncRelayCommand(
                DiscardSelectedLiveBranchAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && SelectedLiveBranch is { IsActive: false } &&
                      !(HasPreviewBranch && SelectedLiveBranch.Id == previewParentBranchId));
            DiffSelectedLiveBranchCommand = new RelayCommand(
                DiffSelectedLiveBranch,
                () => SelectedLiveBranch is not null && (liveSnapshot is not null || liveReplay is not null));
            BiasSelectedCandidateUpCommand = new AsyncRelayCommand(
                BiasSelectedCandidateUpAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && !IsLiveSessionCompleted &&
                      SelectedLiveCandidate is not null && liveSnapshot?.Distribution is not null);
            BiasSelectedCandidateDownCommand = new AsyncRelayCommand(
                BiasSelectedCandidateDownAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && !IsLiveSessionCompleted &&
                      SelectedLiveCandidate is not null && liveSnapshot?.Distribution is not null);
            SuppressSelectedCandidateCommand = new AsyncRelayCommand(
                SuppressSelectedCandidateAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && !IsLiveSessionCompleted &&
                      SelectedLiveCandidate is not null && liveSnapshot?.Distribution is not null);
            ClearLiveTokenControlsCommand = new AsyncRelayCommand(
                ClearLiveTokenControlsAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy &&
                      (liveSnapshot?.HasTokenControls == true || liveLogitBiases.Count > 0 || liveSuppressedTokens.Count > 0));
            ApplyLiveSamplingCommand = new AsyncRelayCommand(
                ApplyLiveSamplingAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && !IsLiveSessionCompleted &&
                      liveSnapshot?.Distribution is not null);
            SearchLiveCandidatesCommand = new AsyncRelayCommand(
                SearchLiveCandidatesAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && !IsLiveSessionCompleted &&
                      liveSnapshot?.Distribution is not null && !string.IsNullOrWhiteSpace(LiveCandidateSearchText));
            ClearLiveCandidateSearchCommand = new RelayCommand(
                ClearLiveCandidateSearch,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy && liveSnapshot?.Distribution is not null);
            ExportLiveSessionCommand = new AsyncRelayCommand(
                ExportLiveSessionAsync,
                () => HasLiveReasoningSession && !IsLiveReasoningBusy);
            ReplayLiveSessionCommand = new AsyncRelayCommand(
                ReplayLiveSessionAsync,
                () => !IsLiveReasoningBusy && !HasLiveReasoningSession);
            LoadTensorProjectionCommand = new AsyncRelayCommand(
                LoadTensorProjectionAsync,
                () => engineService.IsModelLoaded && !IsTensorProjectionBusy);
            ProjectLayerHubsCommand = new AsyncRelayCommand(
                ProjectLayerHubsAsync,
                () => engineService.IsModelLoaded && IsSemanticViewMode && !IsLayerProjectionBusy);
            ProjectTokenLayerAttributionCommand = new AsyncRelayCommand(
                ProjectTokenLayerAttributionAsync,
                () => engineService.IsModelLoaded && IsSemanticViewMode && IsPersistedModelTokenSelected &&
                      !IsTokenLayerAttributionBusy);
            ProjectClusterLayerAttributionCommand = new AsyncRelayCommand(
                ProjectClusterLayerAttributionAsync,
                () => engineService.IsModelLoaded && IsSemanticViewMode && !IsClusterLayerAttributionBusy);
            ProjectTokenSimilaritiesCommand = new AsyncRelayCommand(
                ProjectTokenSimilaritiesAsync,
                () => engineService.IsModelLoaded && IsSimilarityProjectionView && IsModelTokenSelected &&
                      !IsSimilarityProjectionBusy && !IsClusterSimilarityProjectionBusy);
            ProjectClusterSimilaritiesCommand = new AsyncRelayCommand(
                ProjectClusterSimilaritiesAsync,
                () => engineService.IsModelLoaded && IsSimilarityProjectionView &&
                      !IsSimilarityProjectionBusy && !IsClusterSimilarityProjectionBusy);
            engineStateChangedHandler = () =>
                this.dispatcherService.Invoke(() =>
                {
                    LoadTensorProjectionCommand.RaiseCanExecuteChanged();
                    ProjectLayerHubsCommand.RaiseCanExecuteChanged();
                    ProjectTokenLayerAttributionCommand.RaiseCanExecuteChanged();
                    ProjectClusterLayerAttributionCommand.RaiseCanExecuteChanged();
                    ProjectTokenSimilaritiesCommand.RaiseCanExecuteChanged();
                    ProjectClusterSimilaritiesCommand.RaiseCanExecuteChanged();
                    LiveModelSummary = this.engineService.LoadedModelSummary;
                    RaiseLiveCommandStates();
                });
            this.engineService.StateChanged += engineStateChangedHandler;
            inspectorPropertyChangedHandler = (_, eventArgs) =>
            {
                if (eventArgs.PropertyName == nameof(Inspector.SelectedNode))
                {
                    ResetInspectedCrossClusterReveal();
                    OnPropertyChanged(nameof(IsModelTokenSelected));
                    OnPropertyChanged(nameof(IsPersistedModelTokenSelected));
                    ProjectTokenSimilaritiesCommand.RaiseCanExecuteChanged();
                    ProjectTokenLayerAttributionCommand.RaiseCanExecuteChanged();
                    tokenLayerAttributionLinks.Clear();
                    clusterLayerAttributionLinks.Clear();
                    TokenLayerAttributionStatus = "Select a Model token to project its measured layer projection norms.";
                    ClusterLayerAttributionStatus = "Project measured layer norms for up to 64 visible Model tokens.";
                    ProjectClusterLayerAttributionCommand.RaiseCanExecuteChanged();
                    ApplyFilters();
                }
            };
            Inspector.PropertyChanged += inspectorPropertyChangedHandler;
            ResetFiltersCommand = new RelayCommand(ResetFilters);
            ReturnToOverviewCommand = new RelayCommand(ReturnToOverview, () => IsClusterFocused);
            GoBackCommand = new RelayCommand(NavigateBack, () => CanGoBack);
            RevealNextCrossClusterHopCommand = new AsyncRelayCommand(
                RevealNextCrossClusterHopAsync,
                CanRevealNextCrossClusterHop);
            LoadMoreLeafCommand = new AsyncRelayCommand(
                LoadMoreLeafAsync,
                () => IsScopeTruncated && !IsBusy);
            FocusClusterCommand = new RelayCommand<string>(FocusCluster, key =>
                key is not null && AvailableClusterFocus.Any(option => !option.IsOverview && option.Key == key));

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

        /// <summary>Detaches service and inspector handlers when the Visualizer window closes.</summary>
        public void Dispose()
        {
            liveViewClosed = true;
            try
            {
                // Try the immediate close first; it is only deferred when a step is in flight, because
                // closing waits for that step to release the session lock and must not block the UI thread.
                if (engineService.HasActiveLiveReasoningSession && !engineService.TryCloseLiveReasoningSession())
                {
                    _ = System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            engineService.CloseLiveReasoningSession();
                        }
                        catch
                        {
                            // Teardown must not throw; the engine stays consistent either way.
                        }
                    });
                }
            }
            catch
            {
                // Window teardown should not throw if the live session cannot be disposed.
            }
            liveNodes.Clear();
            liveLinks.Clear();
            CancelScopeLoad();
            engineService.StateChanged -= engineStateChangedHandler;
            Inspector.PropertyChanged -= inspectorPropertyChangedHandler;
            GC.SuppressFinalize(this);
        }

        private async Task RefreshSnapshotAsync(CancellationToken cancellationToken)
        {
            IsBusy = true;
            SnapshotProgressPercent = 0;
            SnapshotProgressStatus = "Starting snapshot build";
            StatusMessage = "Loading pre-calculated 3D presentation snapshot from Core...";
            var progress = new Progress<VisualizerSnapshotProgressDto>(update =>
            {
                dispatcherService.Invoke(() =>
                {
                    if (update.Percent < SnapshotProgressPercent) return;
                    SnapshotProgressPercent = update.Percent;
                    if (!string.IsNullOrWhiteSpace(update.Status)) SnapshotProgressStatus = update.Status;
                });
            });

            try
            {
                var snapshot = await engineService.BuildGraphSnapshotAsync(MaxNodes, MaxLinks, cancellationToken, progress);
                VisualizerOverviewDto? overview = await engineService.BuildVisualizerOverviewAsync(cancellationToken, progress);
                string fullStoreSummary = string.Empty;
                if (snapshot.TotalGraphNodes > snapshot.Nodes.Count)
                {
                    // Prefer the already-built overview index counts over a third full
                    // presentation stream; fall back to the service query when the
                    // overview carries no sub-cluster data.
                    Dictionary<string, int> overviewClusterCounts = overview?.Buckets
                        .SelectMany(bucket => bucket.SubClusters)
                        .GroupBy(subCluster => subCluster.ClusterKey, StringComparer.Ordinal)
                        .ToDictionary(group => group.Key, group => group.Sum(subCluster => subCluster.NodeCount), StringComparer.Ordinal)
                        ?? new Dictionary<string, int>(StringComparer.Ordinal);
                    IReadOnlyDictionary<string, int> clusterCounts = overviewClusterCounts.Count > 0
                        ? overviewClusterCounts
                        : await engineService.GetPersistedClusterCountsAsync(cancellationToken);
                    int clusteredNodes = clusterCounts.Values.Sum();
                    string topClusters = string.Join(", ", clusterCounts
                        .OrderByDescending(pair => pair.Value)
                        .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                        .Take(3)
                        .Select(pair => $"{pair.Key} ({pair.Value:N0})"));
                    fullStoreSummary = clusterCounts.Count == 0
                        ? $" Full store: {snapshot.TotalGraphNodes:N0} node(s), {snapshot.TotalGraphLinks:N0} link(s)."
                        : $" Full store: {snapshot.TotalGraphNodes:N0} node(s), {snapshot.TotalGraphLinks:N0} link(s), {clusteredNodes:N0} in {clusterCounts.Count:N0} cluster key(s); top: {topClusters}.";
                }
                await dispatcherService.InvokeAsync(() =>
                {
                    ResetInspectedCrossClusterReveal();
                    CancelScopeLoad();
                    ClearScopedState();
                    Overview = overview;
                    allNodes.Clear();
                    allNodes.AddRange(snapshot.Nodes);
                    allNodeById.Clear();
                    foreach (VisualizerNodeDto node in allNodes)
                    {
                        allNodeById[node.Id] = node;
                    }

                    allLinks.Clear();
                    allLinks.AddRange(snapshot.Links);

                    TotalGraphNodes = snapshot.TotalGraphNodes;
                    UntrustedGraphNodes = snapshot.UntrustedGraphNodes;
                    TotalGraphLinks = snapshot.TotalGraphLinks;
                    Layout = snapshot.Layout;
                    if (layerProjectionStatistics.Count > 0)
                    {
                        BuildLayerHubProjection(layerProjectionStatistics);
                    }
                    OnPropertyChanged(nameof(IsClusterNavigationAvailable));
                    RebuildClusterFocusOptions();

                    ApplyFilters();
                    FrameAllRequestId++;
                    SnapshotProgressPercent = 100;
                    SnapshotProgressStatus = "Snapshot complete";
                    StatusMessage = $"Snapshot ready: {VisibleNodes.Count} node(s), {VisibleLinks.Count} link(s) displayed." + fullStoreSummary;
                });

                // A preserved leaf focus reloads its first scope page (awaited so refresh
                // completion implies the scope is ready; focus changes use the same path
                // fire-and-forget with stale-request cancellation).
                BeginScopeLoad();
                if (scopeLoadTask is not null)
                {
                    await scopeLoadTask;
                }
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
            // Scoped neighbor fetches and inspector clearing can re-enter while a filter
            // pass is on the stack; coalesce those into one rerun instead of nesting a
            // second pass that would double-populate the visible collections.
            if (isApplyingFilters)
            {
                filtersApplyPending = true;
                return;
            }

            isApplyingFilters = true;
            try
            {
                do
                {
                    filtersApplyPending = false;
                    ApplyFiltersCore();
                }
                while (filtersApplyPending);
            }
            finally
            {
                isApplyingFilters = false;
            }
        }

        private void ApplyFiltersCore()
        {
            VisibleNodes.Clear();
            if (IsLiveViewMode)
            {
                VisibleLinks.Clear();
                foreach (VisualizerNodeDto node in liveNodes) VisibleNodes.Add(node);
                foreach (VisualizerLinkDto link in liveLinks) VisibleLinks.Add(link);
                bool staleNode = Inspector.SelectedNode is not null &&
                                 !liveNodes.Any(node => node.Id == Inspector.SelectedNode.Id);
                bool staleLink = Inspector.SelectedLink is not null &&
                                 !liveLinks.Any(link => link.AssertionId == Inspector.SelectedLink.AssertionId);
                if (staleNode || staleLink) Inspector.Clear();
                SnapshotVersion++;
                return;
            }
            if (IsSphereFirstOverview)
            {
                // S1: overview and sub-clustered primary spheres hide all nodes/links.
                VisibleLinks.Clear();
                if (Inspector.SelectedNode is not null) Inspector.Clear();
                SnapshotVersion++;
                UpdateClusterFocusStatus();
                RevealNextCrossClusterHopCommand?.RaiseCanExecuteChanged();
                return;
            }

            var visibleIds = new HashSet<Guid>();
            bool scopeSourceActive = IsScopeSourceActive;
            IEnumerable<VisualizerNodeDto> sourceNodes = ViewMode == TensorViewMode
                ? tensorNodes
                : scopeSourceActive ? scopedNodes.Concat(scopedNeighborNodes) : allNodes;
            if (ViewMode == TensorViewMode) sourceNodes = sourceNodes.Concat(tensorVocabularyNodes);
            if (IsSemanticViewMode) sourceNodes = sourceNodes.Concat(layerProjectionNodes);
            if (IsSimilarityProjectionView) sourceNodes = sourceNodes.Concat(similarityNodes);
            string? focusedBucketKey = IsClusterFocused && !SelectedClusterFocus.IsSubCluster
                ? SelectedClusterFocus.Key
                : null;
            string? focusedSubClusterKey = IsClusterFocused && SelectedClusterFocus.IsSubCluster
                ? SelectedClusterFocus.PersistedClusterKey
                : null;
            Guid? inspectedFocusNodeId = GetInspectedFocusNodeId(focusedBucketKey, focusedSubClusterKey);
            EnsureInspectedCrossClusterRevealState(
                focusedBucketKey, focusedSubClusterKey, inspectedFocusNodeId);
            HashSet<Guid> crossClusterNeighborIds = GetVisibleInspectedCrossClusterNeighborIds();
            bool useLeafDisplayCoordinates = IsSphereFirstView && IsClusterLeafLevel;
            int revealedClusterNodes = 0;
            int revealCap = EffectiveRevealCap;

            foreach (var node in sourceNodes)
            {
                bool isVirtualLayerHub = IsSemanticViewMode && node.IsVirtual &&
                                          string.Equals(node.TargetKind, "ModelLayer", StringComparison.Ordinal);
                bool isInspectedCrossClusterNeighbor = crossClusterNeighborIds.Contains(node.Id);
                if (!isVirtualLayerHub && !isInspectedCrossClusterNeighbor && ((focusedBucketKey is not null &&
                     !string.Equals(node.LayoutBucketKey, focusedBucketKey, StringComparison.Ordinal)) ||
                    (focusedSubClusterKey is not null &&
                     (!string.Equals(node.LayoutBucketKey, SelectedClusterFocus.ParentBucketKey, StringComparison.Ordinal) ||
                      !string.Equals(node.ClusterKey, focusedSubClusterKey, StringComparison.Ordinal)))))
                {
                    continue;
                }

                if (node.TrustRating < MinTrustFilter)
                {
                    continue;
                }

                if (TargetKindFilter != "All" && !string.Equals(node.TargetKind, TargetKindFilter, StringComparison.OrdinalIgnoreCase))
                {
                    if (!(TargetKindFilter == "Model" &&
                          string.Equals(node.PartOfSpeech, "Model", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                }

                if (ViewMode == TokenViewMode &&
                    !string.Equals(node.PartOfSpeech, "Model", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(SearchText) && !node.Label.Contains(SearchText, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                bool isFocusedClusterMember = !isVirtualLayerHub && !isInspectedCrossClusterNeighbor &&
                                              (focusedBucketKey is not null || focusedSubClusterKey is not null);
                if (isFocusedClusterMember && revealedClusterNodes >= revealCap)
                {
                    continue;
                }

                VisualizerNodeDto renderedNode = useLeafDisplayCoordinates &&
                                                   scopedDisplayNodeById.TryGetValue(node.Id, out VisualizerNodeDto? projectedNode)
                    ? projectedNode
                    : node;
                VisibleNodes.Add(renderedNode);
                visibleIds.Add(node.Id);
                if (isFocusedClusterMember) revealedClusterNodes++;
            }

            VisibleLinks.Clear();
            IEnumerable<VisualizerLinkDto> sourceLinks = ViewMode == TensorViewMode
                ? tensorLinks
                : scopeSourceActive ? scopedLinks.Concat(scopedNeighborLinks) : allLinks;
            if (ViewMode == TensorViewMode) sourceLinks = sourceLinks.Concat(tensorVocabularyLinks);
            if (IsSemanticViewMode)
            {
                sourceLinks = sourceLinks
                    .Concat(layerProjectionLinks)
                    .Concat(tokenLayerAttributionLinks)
                    .Concat(clusterLayerAttributionLinks);
            }
            if (IsSimilarityProjectionView) sourceLinks = sourceLinks.Concat(similarityLinks);
            List<VisualizerLinkDto> sourceLinkList = sourceLinks.ToList();
            HashSet<Guid> snapshotLinkIds = (scopeSourceActive
                ? scopedLinks.Concat(scopedNeighborLinks)
                : (IEnumerable<VisualizerLinkDto>)allLinks).Select(link => link.AssertionId).ToHashSet();
            foreach (var link in sourceLinkList)
            {
                bool isCrossClusterLink = snapshotLinkIds.Contains(link.AssertionId) &&
                                          (focusedBucketKey is not null || focusedSubClusterKey is not null) &&
                                          (!IsNodeInFocusScope(link.SourceId, focusedBucketKey, focusedSubClusterKey) ||
                                           !IsNodeInFocusScope(link.TargetId, focusedBucketKey, focusedSubClusterKey));
                if ((!ShowStagedContainmentLinks && link.IsVisualOnly) ||
                    (MinWeightThreshold > 0.0 && !link.IsVisualOnly &&
                     !string.Equals(link.Origin, "Structural", StringComparison.OrdinalIgnoreCase) &&
                     (!double.IsFinite(link.Confidence) || link.Confidence < MinWeightThreshold)) ||
                    (ViewMode == TokenViewMode &&
                     !(link.Label?.StartsWith("bpe_merge:", StringComparison.Ordinal) ?? false) &&
                     !(link.Label?.StartsWith("embedding_similarity:", StringComparison.Ordinal) ?? false)) ||
                    (ViewMode == SemanticViewMode &&
                      (string.Equals(link.Origin, "Structural", StringComparison.Ordinal) ||
                       (link.Label?.StartsWith("bpe_merge:", StringComparison.Ordinal) ?? false))) ||
                    (isCrossClusterLink &&
                     !inspectedCrossClusterLinkIds.Contains(link.AssertionId)) ||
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
            UpdateClusterFocusStatus();
            RevealNextCrossClusterHopCommand?.RaiseCanExecuteChanged();
        }

        private void RebuildClusterFocusOptions()
        {
            string selectedKey = selectedClusterFocus.Key;
            AvailableClusterFocus.Clear();
            var overview = new VisualizerClusterFocusOption(
                "__overview__", allNodes.Count, isOverview: true,
                totalNodeCount: visualizerOverview?.TotalNodeCount ?? allNodes.Count);
            AvailableClusterFocus.Add(overview);
            if (Layout is not null)
            {
                Dictionary<string, VisualizerOverviewBucketDto>? overviewBuckets = visualizerOverview?.Buckets
                    .ToDictionary(bucket => bucket.BucketKey, StringComparer.Ordinal);
                foreach (VisualizerLayoutBucketDto bucket in Layout.Buckets.OrderBy(bucket => bucket.Key, StringComparer.Ordinal))
                {
                    int count = allNodes.Count(node => string.Equals(node.LayoutBucketKey, bucket.Key, StringComparison.Ordinal));
                    int totalCount = overviewBuckets is not null &&
                                     overviewBuckets.TryGetValue(bucket.Key, out VisualizerOverviewBucketDto? overviewBucket)
                        ? overviewBucket.NodeCount
                        : count;
                    AvailableClusterFocus.Add(new VisualizerClusterFocusOption(
                        bucket.Key, count, totalNodeCount: totalCount));

                    if (overviewBuckets is not null &&
                        overviewBuckets.TryGetValue(bucket.Key, out VisualizerOverviewBucketDto? bucketOverview) &&
                        bucketOverview.SubClusters.Count > 0)
                    {
                        // S6: every persisted sub-cluster stays reachable through the focus
                        // list even when only the top rendered spheres fit the 64 cap.
                        foreach (VisualizerOverviewSubClusterDto subCluster in bucketOverview.SubClusters
                                     .OrderBy(sub => sub.ClusterKey, StringComparer.Ordinal))
                        {
                            int loaded = allNodes.Count(node =>
                                string.Equals(node.LayoutBucketKey, bucket.Key, StringComparison.Ordinal) &&
                                string.Equals(node.ClusterKey, subCluster.ClusterKey, StringComparison.Ordinal));
                            string optionKey = "subcluster:" + bucket.Key + ":" + subCluster.ClusterKey;
                            AvailableClusterFocus.Add(new VisualizerClusterFocusOption(
                                optionKey,
                                loaded,
                                parentBucketKey: bucket.Key,
                                persistedClusterKey: subCluster.ClusterKey,
                                totalNodeCount: subCluster.NodeCount));
                        }
                        continue;
                    }

                    if (visualizerOverview is not null || count <= 2500) continue;

                    foreach (IGrouping<string, VisualizerNodeDto> cluster in allNodes
                                 .Where(node => string.Equals(node.LayoutBucketKey, bucket.Key, StringComparison.Ordinal) &&
                                                !string.IsNullOrWhiteSpace(node.ClusterKey))
                                 .GroupBy(node => node.ClusterKey!, StringComparer.Ordinal)
                                 .OrderBy(group => group.Key, StringComparer.Ordinal))
                    {
                        string optionKey = "subcluster:" + bucket.Key + ":" + cluster.Key;
                        AvailableClusterFocus.Add(new VisualizerClusterFocusOption(
                            optionKey,
                            cluster.Count(),
                            parentBucketKey: bucket.Key,
                            persistedClusterKey: cluster.Key));
                    }
                }
            }

            selectedClusterFocus = AvailableClusterFocus.FirstOrDefault(option =>
                !option.IsOverview && string.Equals(option.Key, selectedKey, StringComparison.Ordinal)) ?? overview;
            OnPropertyChanged(nameof(SelectedClusterFocus));
            NotifyHierarchyPresentationChanged();
            RebuildVisibleSubClusterSpheres();
            RebuildMacroOverview();
            ReturnToOverviewCommand?.RaiseCanExecuteChanged();
            GoBackCommand?.RaiseCanExecuteChanged();
            FocusClusterCommand?.RaiseCanExecuteChanged();
        }

        private Guid? GetInspectedFocusNodeId(string? focusedBucketKey, string? focusedSubClusterKey)
        {
            if (focusedBucketKey is null && focusedSubClusterKey is null) return null;
            VisualizerNodeDto? selected = Inspector.SelectedNode;
            if (selected is null || selected.IsVirtual || !TryGetAnyNode(selected.Id, out _) ||
                !IsNodeInFocusScope(selected.Id, focusedBucketKey, focusedSubClusterKey))
            {
                return null;
            }
            return selected.Id;
        }

        private void EnsureInspectedCrossClusterRevealState(
            string? focusedBucketKey,
            string? focusedSubClusterKey,
            Guid? inspectedNodeId)
        {
            string? focusKey = focusedBucketKey is null && focusedSubClusterKey is null
                ? null
                : SelectedClusterFocus.Key;
            if (crossClusterRevealAnchorId != inspectedNodeId ||
                !string.Equals(crossClusterRevealFocusKey, focusKey, StringComparison.Ordinal))
            {
                ResetInspectedCrossClusterReveal();
                crossClusterRevealAnchorId = inspectedNodeId;
                crossClusterRevealFocusKey = focusKey;
            }

            if ((crossClusterRevealInitialized &&
                 (crossClusterRevealHop > 0 || inspectedCrossClusterNeighborIds.Count > 0)) ||
                !inspectedNodeId.HasValue || focusKey is null) return;

            if (IsScopeSourceActive)
            {
                // S5: scoped leaves fetch neighbors on demand from the service instead of
                // scanning the loaded snapshot. Mark initialized first so the completion's
                // ApplyFilters does not re-enter this seeding path.
                crossClusterRevealInitialized = true;
                crossClusterRevealHop = 0;
                if (!scopedNeighborFetchPending)
                {
                    _ = FetchScopedNeighborsAsync(
                        new[] { inspectedNodeId.Value }, scopeGeneration,
                        scopeCancellation?.Token ?? CancellationToken.None);
                }
                return;
            }

            List<(Guid NeighborId, double Confidence, Guid[] LinkIds, Guid[] ParentIds)> directCandidates =
                GetCrossClusterRevealCandidates(new[] { inspectedNodeId.Value }, focusedBucketKey, focusedSubClusterKey)
                    .Take(MaximumInspectedCrossClusterNeighbors)
                    .ToList();
            foreach (var candidate in directCandidates)
            {
                AddInspectedCrossClusterNeighbor(candidate.NeighborId, candidate.LinkIds, new[] { inspectedNodeId.Value });
            }
            inspectedCrossClusterFrontier.Clear();
            inspectedCrossClusterFrontier.AddRange(directCandidates.Select(candidate => candidate.NeighborId));
            crossClusterRevealHop = directCandidates.Count == 0 ? 0 : 1;
            crossClusterRevealInitialized = true;
            UpdateCrossClusterRevealStatus();
        }

        private List<(Guid NeighborId, double Confidence, Guid[] LinkIds, Guid[] ParentIds)> GetCrossClusterRevealCandidates(
            IEnumerable<Guid> frontierNodeIds,
            string? focusedBucketKey,
            string? focusedSubClusterKey)
        {
            var frontier = frontierNodeIds.ToHashSet();
            var candidates = new Dictionary<Guid, (double Confidence, HashSet<Guid> LinkIds, HashSet<Guid> ParentIds)>();
            foreach (VisualizerLinkDto link in allLinks)
            {
                Guid parentId;
                Guid targetId;
                if (frontier.Contains(link.SourceId))
                {
                    parentId = link.SourceId;
                    targetId = link.TargetId;
                }
                else if (frontier.Contains(link.TargetId))
                {
                    parentId = link.TargetId;
                    targetId = link.SourceId;
                }
                else
                {
                    continue;
                }

                if (IsNodeInFocusScope(targetId, focusedBucketKey, focusedSubClusterKey) ||
                    inspectedCrossClusterNeighborIds.Contains(targetId) ||
                    !allNodeById.TryGetValue(targetId, out VisualizerNodeDto? targetNode) ||
                    !PassesCrossClusterRevealNodeFilters(targetNode) ||
                    !IsCrossClusterRevealLinkEligible(link))
                {
                    continue;
                }

                double confidence = double.IsFinite(link.Confidence)
                    ? link.Confidence
                    : double.NegativeInfinity;
                if (!candidates.TryGetValue(targetId, out var candidate))
                {
                    candidate = (confidence, new HashSet<Guid>(), new HashSet<Guid>());
                }
                else if (confidence > candidate.Confidence)
                {
                    candidate.Confidence = confidence;
                }
                candidate.LinkIds.Add(link.AssertionId);
                candidate.ParentIds.Add(parentId);
                candidates[targetId] = candidate;
            }

            return candidates
                .Select(candidate => (
                    NeighborId: candidate.Key,
                    candidate.Value.Confidence,
                    LinkIds: candidate.Value.LinkIds.OrderBy(id => id).ToArray(),
                    ParentIds: candidate.Value.ParentIds.OrderBy(id => id).ToArray()))
                .OrderByDescending(candidate => candidate.Confidence)
                .ThenBy(candidate => candidate.NeighborId)
                .ToList();
        }

        private bool PassesCrossClusterRevealNodeFilters(VisualizerNodeDto node)
        {
            if (node.TrustRating < MinTrustFilter) return false;
            if (TargetKindFilter != "All" &&
                !string.Equals(node.TargetKind, TargetKindFilter, StringComparison.OrdinalIgnoreCase) &&
                !(TargetKindFilter == "Model" &&
                  string.Equals(node.PartOfSpeech, "Model", StringComparison.OrdinalIgnoreCase))) return false;
            if (ViewMode == TokenViewMode &&
                !string.Equals(node.PartOfSpeech, "Model", StringComparison.OrdinalIgnoreCase)) return false;
            return string.IsNullOrWhiteSpace(SearchText) ||
                   node.Label.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
        }

        private bool IsCrossClusterRevealLinkEligible(VisualizerLinkDto link)
        {
            if (!ShowStagedContainmentLinks && link.IsVisualOnly) return false;
            if (MinWeightThreshold > 0.0 && !link.IsVisualOnly &&
                !string.Equals(link.Origin, "Structural", StringComparison.OrdinalIgnoreCase) &&
                (!double.IsFinite(link.Confidence) || link.Confidence < MinWeightThreshold)) return false;
            if (ViewMode == SemanticViewMode &&
                (string.Equals(link.Origin, "Structural", StringComparison.Ordinal) ||
                 (link.Label?.StartsWith("bpe_merge:", StringComparison.Ordinal) ?? false))) return false;
            return ViewMode != TokenViewMode ||
                   (link.Label?.StartsWith("bpe_merge:", StringComparison.Ordinal) ?? false) ||
                   (link.Label?.StartsWith("embedding_similarity:", StringComparison.Ordinal) ?? false);
        }

        private void AddInspectedCrossClusterNeighbor(
            Guid neighborId,
            IEnumerable<Guid> discoveryLinkIds,
            IEnumerable<Guid> discoveryParentIds)
        {
            inspectedCrossClusterNeighborIds.Add(neighborId);
            var linkIds = discoveryLinkIds.ToHashSet();
            inspectedCrossClusterDiscoveryLinks[neighborId] = linkIds;
            inspectedCrossClusterDiscoveryParents[neighborId] = discoveryParentIds.ToHashSet();
            inspectedCrossClusterLinkIds.UnionWith(linkIds);
        }

        private HashSet<Guid> GetVisibleInspectedCrossClusterNeighborIds()
        {
            var visibleNeighborIds = new HashSet<Guid>();
            HashSet<Guid> eligibleLinkIds = allLinks
                .Concat(scopedLinks)
                .Concat(scopedNeighborLinks)
                .Where(IsCrossClusterRevealLinkEligible)
                .Select(link => link.AssertionId)
                .ToHashSet();
            var reachableIds = new HashSet<Guid>();
            if (crossClusterRevealAnchorId is Guid anchorId && TryGetAnyNode(anchorId, out VisualizerNodeDto? anchor) &&
                anchor is not null && PassesCrossClusterRevealNodeFilters(anchor))
            {
                reachableIds.Add(anchorId);
            }

            bool added;
            do
            {
                added = false;
                foreach (KeyValuePair<Guid, HashSet<Guid>> discovery in inspectedCrossClusterDiscoveryLinks)
                {
                    if (visibleNeighborIds.Contains(discovery.Key) ||
                        !discovery.Value.Overlaps(eligibleLinkIds) ||
                        !inspectedCrossClusterDiscoveryParents.TryGetValue(discovery.Key, out HashSet<Guid>? parents) ||
                        !parents.Any(reachableIds.Contains) ||
                        !TryGetAnyNode(discovery.Key, out VisualizerNodeDto? node) ||
                        node is null || !PassesCrossClusterRevealNodeFilters(node))
                    {
                        continue;
                    }
                    visibleNeighborIds.Add(discovery.Key);
                    reachableIds.Add(discovery.Key);
                    added = true;
                }
            }
            while (added);
            return visibleNeighborIds;
        }

        private bool CanRevealNextCrossClusterHop()
        {
            return IsClusterFocused && crossClusterRevealInitialized &&
                   crossClusterRevealAnchorId == GetInspectedFocusNodeId(
                       SelectedClusterFocus.IsSubCluster ? null : SelectedClusterFocus.Key,
                       SelectedClusterFocus.IsSubCluster ? SelectedClusterFocus.PersistedClusterKey : null) &&
                   inspectedCrossClusterNeighborIds.Count < MaximumInspectedCrossClusterNeighbors &&
                   inspectedCrossClusterFrontier.Any(frontierId => VisibleNodes.Any(node => node.Id == frontierId));
        }

        private async Task RevealNextCrossClusterHopAsync(CancellationToken cancellationToken)
        {
            if (IsScopeSourceActive)
            {
                if (!CanRevealNextCrossClusterHop()) return;
                Guid[] visibleFrontier = inspectedCrossClusterFrontier
                    .Where(frontierId => VisibleNodes.Any(node => node.Id == frontierId))
                    .ToArray();
                int generation = scopeGeneration;
                bool added = await FetchScopedNeighborsAsync(visibleFrontier, generation, cancellationToken);
                if (added && generation == scopeGeneration)
                {
                    FrameAllRequestId++;
                }
                return;
            }

            RevealNextCrossClusterHop();
        }

        /// <summary>
        /// S5 on-demand neighbor fetch for scoped leaves: asks the service for neighbors of
        /// the frontier (capped at the shared 32 total), appends them to the scoped neighbor
        /// lists, and re-runs filtering. Stale generations (focus changed mid-flight) are dropped.
        /// </summary>
        private async Task<bool> FetchScopedNeighborsAsync(
            IReadOnlyList<Guid> frontierIds,
            int generation,
            CancellationToken cancellationToken)
        {
            if (scopedNeighborFetchPending || frontierIds.Count == 0) return false;
            int remaining = MaximumInspectedCrossClusterNeighbors - inspectedCrossClusterNeighborIds.Count;
            if (remaining <= 0) return false;

            scopedNeighborFetchPending = true;
            try
            {
                VisualizerNeighborResultDto result =
                    await engineService.GetVisualizerNeighborsAsync(frontierIds, remaining, cancellationToken);
                if (generation != scopeGeneration || cancellationToken.IsCancellationRequested) return false;

                bool added = false;
                foreach (VisualizerNodeDto node in result.Nodes)
                {
                    if (inspectedCrossClusterNeighborIds.Contains(node.Id) ||
                        scopedNodeById.ContainsKey(node.Id) ||
                        scopedNeighborById.ContainsKey(node.Id))
                    {
                        continue;
                    }
                    List<VisualizerLinkDto> incident = result.Links
                        .Where(link => link.SourceId == node.Id || link.TargetId == node.Id)
                        .ToList();
                    if (incident.Count == 0) continue;
                    Guid[] parents = frontierIds
                        .Where(frontierId => incident.Any(link =>
                            (link.SourceId == frontierId && link.TargetId == node.Id) ||
                            (link.TargetId == frontierId && link.SourceId == node.Id)))
                        .ToArray();
                    scopedNeighborNodes.Add(node);
                    scopedNeighborById[node.Id] = node;
                    AddInspectedCrossClusterNeighbor(node.Id, incident.Select(link => link.AssertionId), parents);
                    added = true;
                }

                foreach (VisualizerLinkDto link in result.Links)
                {
                    var key = (link.AssertionId, link.SourceId, link.TargetId);
                    if (scopedNeighborLinkKeys.Add(key) && !scopedLinkKeys.Contains(key))
                    {
                        scopedNeighborLinks.Add(link);
                    }
                }

                if (!added)
                {
                    CrossClusterRevealStatus = inspectedCrossClusterNeighborIds.Count == 0
                        ? "No eligible cross-cluster neighbors were found for the inspected node."
                        : "No additional eligible cross-cluster neighbors are available from the current frontier.";
                    RevealNextCrossClusterHopCommand?.RaiseCanExecuteChanged();
                    return false;
                }

                crossClusterRevealHop++;
                inspectedCrossClusterFrontier.Clear();
                inspectedCrossClusterFrontier.AddRange(
                    result.Nodes.Where(node => inspectedCrossClusterNeighborIds.Contains(node.Id)).Select(node => node.Id));
                UpdateCrossClusterRevealStatus();
                ApplyFilters();
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                if (generation == scopeGeneration)
                {
                    CrossClusterRevealStatus = $"Neighbor reveal failed: {ex.Message}";
                }
                return false;
            }
            finally
            {
                scopedNeighborFetchPending = false;
            }
        }

        private void RevealNextCrossClusterHop()
        {
            if (!CanRevealNextCrossClusterHop()) return;
            string? focusedBucketKey = SelectedClusterFocus.IsSubCluster ? null : SelectedClusterFocus.Key;
            string? focusedSubClusterKey = SelectedClusterFocus.IsSubCluster
                ? SelectedClusterFocus.PersistedClusterKey
                : null;
            Guid[] visibleFrontier = inspectedCrossClusterFrontier
                .Where(frontierId => VisibleNodes.Any(node => node.Id == frontierId))
                .ToArray();
            int remainingBudget = MaximumInspectedCrossClusterNeighbors - inspectedCrossClusterNeighborIds.Count;
            List<(Guid NeighborId, double Confidence, Guid[] LinkIds, Guid[] ParentIds)> nextHop =
                GetCrossClusterRevealCandidates(visibleFrontier, focusedBucketKey, focusedSubClusterKey)
                    .Take(remainingBudget)
                    .ToList();
            if (nextHop.Count == 0)
            {
                CrossClusterRevealStatus = "No eligible unseen cross-cluster neighbors are available from the current frontier.";
                RevealNextCrossClusterHopCommand.RaiseCanExecuteChanged();
                return;
            }

            foreach (var candidate in nextHop)
            {
                AddInspectedCrossClusterNeighbor(candidate.NeighborId, candidate.LinkIds, candidate.ParentIds);
            }
            inspectedCrossClusterFrontier.Clear();
            inspectedCrossClusterFrontier.AddRange(nextHop.Select(candidate => candidate.NeighborId));
            crossClusterRevealHop++;
            ApplyFilters();
            FrameAllRequestId++;
            UpdateCrossClusterRevealStatus();
        }

        private void ResetInspectedCrossClusterReveal()
        {
            inspectedCrossClusterNeighborIds.Clear();
            inspectedCrossClusterDiscoveryLinks.Clear();
            inspectedCrossClusterDiscoveryParents.Clear();
            inspectedCrossClusterLinkIds.Clear();
            inspectedCrossClusterFrontier.Clear();
            crossClusterRevealAnchorId = null;
            crossClusterRevealFocusKey = null;
            crossClusterRevealHop = 0;
            crossClusterRevealInitialized = false;
            scopedNeighborFetchPending = false;
            CrossClusterRevealStatus = "Focus a cluster and inspect one of its nodes to reveal cross-cluster neighbors.";
            RevealNextCrossClusterHopCommand?.RaiseCanExecuteChanged();
        }

        private void UpdateCrossClusterRevealStatus()
        {
            if (!crossClusterRevealAnchorId.HasValue || !crossClusterRevealInitialized)
            {
                CrossClusterRevealStatus = "Focus a cluster and inspect one of its nodes to reveal cross-cluster neighbors.";
            }
            else if (inspectedCrossClusterNeighborIds.Count == 0)
            {
                CrossClusterRevealStatus = "No eligible cross-cluster neighbors were found in the loaded snapshot.";
            }
            else
            {
                CrossClusterRevealStatus =
                    $"Hop {crossClusterRevealHop}: {inspectedCrossClusterNeighborIds.Count:N0}/{MaximumInspectedCrossClusterNeighbors:N0} " +
                    "cross-cluster neighbor(s) revealed from the inspected node.";
            }
            RevealNextCrossClusterHopCommand?.RaiseCanExecuteChanged();
        }

        private bool TryGetAnyNode(Guid nodeId, out VisualizerNodeDto? node)
        {
            if (allNodeById.TryGetValue(nodeId, out node)) return true;
            if (scopedNodeById.TryGetValue(nodeId, out node)) return true;
            if (scopedNeighborById.TryGetValue(nodeId, out node)) return true;
            node = null;
            return false;
        }

        private bool HasSubClusters(string bucketKey)
        {
            if (visualizerOverview?.Buckets.Any(bucket =>
                    string.Equals(bucket.BucketKey, bucketKey, StringComparison.Ordinal) &&
                    bucket.SubClusters.Count > 0) == true)
            {
                return true;
            }
            return AvailableClusterFocus.Any(option => option.IsSubCluster &&
                string.Equals(option.ParentBucketKey, bucketKey, StringComparison.Ordinal));
        }

        private bool IsNodeInFocusScope(Guid nodeId, string? focusedBucketKey, string? focusedSubClusterKey)
        {
            if (focusedBucketKey is null && focusedSubClusterKey is null) return true;
            if (!TryGetAnyNode(nodeId, out VisualizerNodeDto? node) || node is null) return false;
            if (focusedBucketKey is not null)
            {
                return string.Equals(node.LayoutBucketKey, focusedBucketKey, StringComparison.Ordinal);
            }
            return string.Equals(node.LayoutBucketKey, SelectedClusterFocus.ParentBucketKey, StringComparison.Ordinal) &&
                   string.Equals(node.ClusterKey, focusedSubClusterKey, StringComparison.Ordinal);
        }

        /// <summary>
        /// Gets the focused-leaf reveal cap: in sphere-first mode the leaf ceiling bounds each
        /// loaded page, and already-loaded scope pages remain revealable after Load more;
        /// legacy focused reveal uses the cluster node budget.
        /// </summary>
        private int EffectiveRevealCap => IsScopeSourceActive
            ? Math.Max(LeafNodeCeiling, scopeLoadedNodeCount)
            : IsSphereFirstView && IsClusterFocused ? LeafNodeCeiling : ClusterNodeBudget;

        /// <summary>Gets whether the loaded scope belongs to the currently focused leaf.</summary>
        private bool IsScopeSourceActive
        {
            get
            {
                if (!scopeLoaded || SelectedClusterFocus.IsOverview) return false;
                if (SelectedClusterFocus.IsSubCluster)
                {
                    return string.Equals(scopeBucketKey, SelectedClusterFocus.ParentBucketKey, StringComparison.Ordinal) &&
                           string.Equals(scopeClusterKey, SelectedClusterFocus.PersistedClusterKey, StringComparison.Ordinal);
                }
                return scopeClusterKey is null &&
                       string.Equals(scopeBucketKey, SelectedClusterFocus.Key, StringComparison.Ordinal);
            }
        }

        private bool ShouldLoadScope() =>
            ShowClusterSpheres && Layout is not null && IsClusterFocused &&
            (ViewMode == StandardViewMode || ViewMode == SemanticViewMode) &&
            !IsPrimaryWithSubClustersFocused;

        /// <summary>
        /// Starts loading the focused leaf scope on demand (S3/S4), cancelling any stale
        /// in-flight scope request first. Fire-and-forget: completion applies on the
        /// dispatcher and re-runs filtering; <see cref="scopeLoadTask"/> lets refresh await it.
        /// </summary>
        private void BeginScopeLoad()
        {
            CancelScopeLoad();
            ClearScopedState();
            if (!ShouldLoadScope()) return;

            scopeBucketKey = SelectedClusterFocus.IsSubCluster
                ? SelectedClusterFocus.ParentBucketKey
                : SelectedClusterFocus.Key;
            scopeClusterKey = SelectedClusterFocus.IsSubCluster
                ? SelectedClusterFocus.PersistedClusterKey
                : null;
            var cancellation = new CancellationTokenSource();
            scopeCancellation = cancellation;
            int generation = scopeGeneration;
            scopeLoadTask = LoadScopePageAsync(generation, cancellation.Token, append: false);
        }

        private void CancelScopeLoad()
        {
            scopeGeneration++;
            scopeLoadTask = null;
            scopedNeighborFetchPending = false;
            scopeCancellation?.Cancel();
            scopeCancellation?.Dispose();
            scopeCancellation = null;
        }

        private void ClearScopedState()
        {
            scopedNodes.Clear();
            scopedNodeById.Clear();
            scopedDisplayNodeById.Clear();
            scopedLinks.Clear();
            scopedLinkKeys.Clear();
            scopedNeighborNodes.Clear();
            scopedNeighborById.Clear();
            scopedNeighborLinks.Clear();
            scopedNeighborLinkKeys.Clear();
            scopeBucketKey = null;
            scopeClusterKey = null;
            scopeLoaded = false;
            scopeLoadedNodeCount = 0;
            scopeTotalNodeCount = 0;
            scopeTotalLinkCount = 0;
            IsScopeTruncated = false;
            ScopeStatusText = string.Empty;
            OnPropertyChanged(nameof(ScopeLoadedNodeCount));
            OnPropertyChanged(nameof(ScopeTotalNodeCount));
            LoadMoreLeafCommand?.RaiseCanExecuteChanged();
        }

        private async Task LoadScopePageAsync(int generation, CancellationToken cancellationToken, bool append)
        {
            string bucketKey = scopeBucketKey ?? string.Empty;
            string? clusterKey = scopeClusterKey;
            int offset = append ? scopeLoadedNodeCount : 0;
            var request = new VisualizerScopeRequest(bucketKey, clusterKey, LeafNodeCeiling, MaxLinks, offset);
            VisualizerScopeDto scope;
            try
            {
                scope = await engineService.GetVisualizerScopeAsync(request, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (generation == scopeGeneration)
                {
                    ScopeStatusText = $"Leaf scope load failed: {ex.Message}";
                }
                return;
            }

            if (generation != scopeGeneration || cancellationToken.IsCancellationRequested) return;
            await dispatcherService.InvokeAsync(() =>
            {
                if (generation != scopeGeneration) return;
                ApplyScopePage(scope, append);
            });
        }

        private void ApplyScopePage(VisualizerScopeDto scope, bool append)
        {
            if (!append)
            {
                scopedNodes.Clear();
                scopedNodeById.Clear();
                scopedDisplayNodeById.Clear();
                scopedLinks.Clear();
                scopedLinkKeys.Clear();
                scopedNeighborNodes.Clear();
                scopedNeighborById.Clear();
                scopedNeighborLinks.Clear();
                scopedNeighborLinkKeys.Clear();
                scopeLoadedNodeCount = 0;
            }

            foreach (VisualizerNodeDto node in scope.Nodes)
            {
                if (scopedNodeById.ContainsKey(node.Id) || scopedNeighborById.ContainsKey(node.Id)) continue;
                scopedNodes.Add(node);
                scopedNodeById[node.Id] = node;
            }
            foreach (VisualizerLinkDto link in scope.Links)
            {
                var key = (link.AssertionId, link.SourceId, link.TargetId);
                if (scopedLinkKeys.Add(key) && !scopedNeighborLinkKeys.Contains(key))
                {
                    scopedLinks.Add(link);
                }
            }

            scopeLoadedNodeCount += scope.Nodes.Count;
            scopeTotalNodeCount = scope.TotalNodeCount;
            scopeTotalLinkCount = scope.TotalLinkCount;
            IsScopeTruncated = scope.IsTruncated;
            scopeLoaded = true;
            if (IsSphereFirstView && IsClusterLeafLevel)
            {
                ProjectScopedNodesForLeafDisplay();
            }
            ScopeStatusText = $"Showing {scopeLoadedNodeCount:N0} of {scope.TotalNodeCount:N0} nodes" +
                              (scope.IsTruncated ? " (leaf ceiling reached; load more for the remainder)" : string.Empty);
            OnPropertyChanged(nameof(ScopeLoadedNodeCount));
            OnPropertyChanged(nameof(ScopeTotalNodeCount));
            LoadMoreLeafCommand?.RaiseCanExecuteChanged();
            ApplyFilters();
            if (!append && IsSphereFirstView && IsClusterLeafLevel)
            {
                FrameAllRequestId++;
            }
        }

        /// <summary>
        /// Maps newly loaded scoped nodes into deterministic local coordinates around the
        /// selected sphere centre. Positions depend only on the leaf key, stable node id,
        /// and the leaf's total extent, so paging never moves already-visible nodes.
        /// </summary>
        private void ProjectScopedNodesForLeafDisplay()
        {
            if (!TryGetLeafDisplayFrame(out double centerX, out double centerY, out double centerZ, out double radius))
            {
                return;
            }

            string focusKey = SelectedClusterFocus.Key;
            double fillRadius = radius * 0.82;
            foreach (VisualizerNodeDto node in scopedNodes)
            {
                if (scopedDisplayNodeById.ContainsKey(node.Id)) continue;
                (double u1, double u2, double u3) = StableUnitSample(focusKey, node.Id);
                double radial = Math.Cbrt(u1);
                double yUnit = 2.0 * u2 - 1.0;
                double ring = Math.Sqrt(Math.Max(0.0, 1.0 - yUnit * yUnit));
                double angle = Math.Tau * u3;
                double distance = radial * fillRadius;
                scopedDisplayNodeById[node.Id] = node with
                {
                    X = centerX + Math.Cos(angle) * ring * distance,
                    Y = centerY + yUnit * distance,
                    Z = centerZ + Math.Sin(angle) * ring * distance
                };
            }
        }

        private bool TryGetLeafDisplayFrame(
            out double centerX,
            out double centerY,
            out double centerZ,
            out double radius)
        {
            centerX = 0.0;
            centerY = 0.0;
            centerZ = 0.0;
            radius = 6.0;
            if (Layout is null || SelectedClusterFocus.IsOverview) return false;

            double baseRadius;
            if (SelectedClusterFocus.IsSubCluster)
            {
                VisualizerLayoutBucketDto? parent = Layout.Buckets.FirstOrDefault(bucket =>
                    string.Equals(bucket.Key, SelectedClusterFocus.ParentBucketKey, StringComparison.Ordinal) &&
                    IsFiniteLayoutBucket(bucket));
                if (parent is null) return false;
                VisualizerClusterFocusOption[] siblings = GetOrderedSubClusterOptions(parent.Key);
                int index = Array.FindIndex(siblings, option =>
                    string.Equals(option.Key, SelectedClusterFocus.Key, StringComparison.Ordinal));
                if (index < 0 || siblings.Length == 0) return false;
                (centerX, centerY, centerZ, baseRadius) = CalculateSubClusterMarker(parent, index, siblings.Length);
            }
            else
            {
                VisualizerLayoutBucketDto? bucket = Layout.Buckets.FirstOrDefault(candidate =>
                    string.Equals(candidate.Key, SelectedClusterFocus.Key, StringComparison.Ordinal) &&
                    IsFiniteLayoutBucket(candidate));
                if (bucket is null) return false;
                centerX = bucket.CenterX;
                centerY = bucket.CenterY;
                centerZ = bucket.CenterZ;
                baseRadius = bucket.Radius;
            }

            int totalNodes = Math.Max(scopeTotalNodeCount, scopeLoadedNodeCount);
            int totalLinks = Math.Max(0, scopeTotalLinkCount);
            double capacityRadius = Math.Cbrt(Math.Max(1, totalNodes) * 12.0 + totalLinks * 3.0) * 2.05;
            radius = Math.Max(baseRadius, capacityRadius);
            return true;
        }

        private static (double U1, double U2, double U3) StableUnitSample(string focusKey, Guid nodeId)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(focusKey + "|" + nodeId.ToString("N")));
            uint first = (uint)(hash[0] | hash[1] << 8 | hash[2] << 16 | hash[3] << 24);
            uint second = (uint)(hash[4] | hash[5] << 8 | hash[6] << 16 | hash[7] << 24);
            uint third = (uint)(hash[8] | hash[9] << 8 | hash[10] << 16 | hash[11] << 24);
            const double scale = 1.0 / 4294967296.0;
            return ((first + 0.5) * scale, (second + 0.5) * scale, (third + 0.5) * scale);
        }

        private async Task LoadMoreLeafAsync(CancellationToken cancellationToken)
        {
            if (!IsScopeTruncated || !IsScopeSourceActive) return;
            int generation = scopeGeneration;
            await LoadScopePageAsync(generation, cancellationToken, append: true);
            if (generation == scopeGeneration)
            {
                FrameAllRequestId++;
            }
        }

        private void RebuildVisibleSubClusterSpheres()
        {
            VisibleSubClusterSpheres.Clear();
            renderedSubClusterSphereCount = 0;
            totalSubClusterSphereCount = 0;
            OnPropertyChanged(nameof(SubClusterSphereStatus));
            if (Layout is null || ViewMode == TensorViewMode || SelectedClusterFocus.IsSubCluster) return;
            if (!IsSphereFirstView)
            {
                RebuildLegacyVisibleSubClusterSpheres();
                return;
            }
            if (SelectedClusterFocus.IsOverview || !HasSubClusters(SelectedClusterFocus.Key)) return;

            VisualizerLayoutBucketDto? bucket = Layout.Buckets.FirstOrDefault(candidate =>
                string.Equals(candidate.Key, SelectedClusterFocus.Key, StringComparison.Ordinal) &&
                IsFiniteLayoutBucket(candidate));
            if (bucket is null) return;

            // Only the focused category's children are displayed. They are distributed
            // deterministically inside the selected category volume around its centre.
            VisualizerClusterFocusOption[] candidates = GetOrderedSubClusterOptions(bucket.Key);
            totalSubClusterSphereCount = candidates.Length;
            int visibleCount = Math.Min(MaximumRenderedClusterSpheres, candidates.Length);
            renderedSubClusterSphereCount = visibleCount;
            OnPropertyChanged(nameof(SubClusterSphereStatus));

            for (int index = 0; index < visibleCount; index++)
            {
                VisualizerClusterFocusOption cluster = candidates[index];
                (double x, double y, double z, double radius) = CalculateSubClusterMarker(bucket, index, candidates.Length);
                VisibleSubClusterSpheres.Add(new VisualizerSubClusterSphereDto(
                    cluster.Key,
                    bucket.Key,
                    cluster.PersistedClusterKey!,
                    cluster.TotalNodeCount,
                    x,
                    y,
                    z,
                    radius,
                    index % 6));
            }
        }

        private void RebuildLegacyVisibleSubClusterSpheres()
        {
            if (Layout is null) return;
            int primarySphereCount = Layout.Buckets.Count(IsFiniteLayoutBucket);
            int maximumSubClusterSpheres = Math.Max(0, MaximumRenderedClusterSpheres - primarySphereCount);
            var bucketsByKey = Layout.Buckets
                .Where(IsFiniteLayoutBucket)
                .ToDictionary(bucket => bucket.Key, StringComparer.Ordinal);
            IEnumerable<string> eligibleBucketKeys = bucketsByKey.Keys;
            if (!SelectedClusterFocus.IsOverview)
            {
                eligibleBucketKeys = eligibleBucketKeys.Where(key =>
                    string.Equals(key, SelectedClusterFocus.Key, StringComparison.Ordinal));
            }
            var eligible = eligibleBucketKeys.ToHashSet(StringComparer.Ordinal);
            VisualizerClusterFocusOption[] candidates = AvailableClusterFocus
                .Where(option => option.IsSubCluster && eligible.Contains(option.ParentBucketKey!))
                .OrderByDescending(option => option.TotalNodeCount)
                .ThenBy(option => option.ParentBucketKey, StringComparer.Ordinal)
                .ThenBy(option => option.PersistedClusterKey, StringComparer.Ordinal)
                .ToArray();
            totalSubClusterSphereCount = candidates.Length;
            VisualizerClusterFocusOption[] selected = candidates.Take(maximumSubClusterSpheres).ToArray();
            renderedSubClusterSphereCount = selected.Length;
            OnPropertyChanged(nameof(SubClusterSphereStatus));

            const int SpheresPerRing = 12;
            foreach (IGrouping<string?, VisualizerClusterFocusOption> parentGroup in selected.GroupBy(option => option.ParentBucketKey))
            {
                VisualizerLayoutBucketDto bucket = bucketsByKey[parentGroup.Key!];
                VisualizerClusterFocusOption[] clusters = parentGroup.ToArray();
                for (int index = 0; index < clusters.Length; index++)
                {
                    VisualizerClusterFocusOption cluster = clusters[index];
                    int ring = index / SpheresPerRing;
                    int slot = index % SpheresPerRing;
                    int ringCount = Math.Min(SpheresPerRing, clusters.Length - ring * SpheresPerRing);
                    double angle = 2.0 * Math.PI * slot / Math.Max(1, ringCount);
                    double offsetRadius = bucket.Radius * (0.52 + ring * 0.18);
                    double sphereRadius = Math.Clamp(bucket.Radius * 0.11, 0.55, 2.25);
                    double verticalOffset = ((slot % 3) - 1) * sphereRadius * 0.8;
                    VisibleSubClusterSpheres.Add(new VisualizerSubClusterSphereDto(
                        cluster.Key,
                        bucket.Key,
                        cluster.PersistedClusterKey!,
                        cluster.TotalNodeCount,
                        bucket.CenterX + Math.Cos(angle) * offsetRadius,
                        bucket.CenterY + verticalOffset,
                        bucket.CenterZ + Math.Sin(angle) * offsetRadius,
                        sphereRadius,
                        index % 6));
                }
            }
        }

        private VisualizerClusterFocusOption[] GetOrderedSubClusterOptions(string bucketKey) =>
            AvailableClusterFocus
                .Where(option => option.IsSubCluster &&
                    string.Equals(option.ParentBucketKey, bucketKey, StringComparison.Ordinal))
                .OrderByDescending(option => option.TotalNodeCount)
                .ThenBy(option => option.ParentBucketKey, StringComparer.Ordinal)
                .ThenBy(option => option.PersistedClusterKey, StringComparer.Ordinal)
                .ToArray();

        private static bool IsFiniteLayoutBucket(VisualizerLayoutBucketDto bucket) =>
            double.IsFinite(bucket.Radius) && bucket.Radius > 0.0 &&
            double.IsFinite(bucket.CenterX) && double.IsFinite(bucket.CenterY) && double.IsFinite(bucket.CenterZ);

        private static (double X, double Y, double Z, double Radius) CalculateSubClusterMarker(
            VisualizerLayoutBucketDto bucket,
            int index,
            int count)
        {
            const double goldenAngle = 2.399963229728653;
            double radius = Math.Clamp(bucket.Radius * 0.11, 0.55, 2.25);
            int safeCount = Math.Max(1, count);
            double shellRadius = safeCount == 1 ? 0.0 : Math.Max(0.0, bucket.Radius * 0.72 - radius);
            double yUnit = safeCount == 1 ? 0.0 : 1.0 - 2.0 * (index + 0.5) / safeCount;
            double ring = Math.Sqrt(Math.Max(0.0, 1.0 - yUnit * yUnit));
            double angle = goldenAngle * (index + 1);
            return (
                bucket.CenterX + Math.Cos(angle) * ring * shellRadius,
                bucket.CenterY + yUnit * shellRadius,
                bucket.CenterZ + Math.Sin(angle) * ring * shellRadius,
                radius);
        }

        private void RebuildMacroOverview()
        {
            VisiblePrimaryBuckets.Clear();
            MacroHubBadges.Clear();
            MacroInterClusterLinks.Clear();
            MacroLandmarks.Clear();
            if (Layout is null || ViewMode == TensorViewMode || !SelectedClusterFocus.IsOverview) return;

            foreach (VisualizerNodeDto landmark in allNodes
                         .Where(node => !node.IsVirtual && double.IsFinite(node.Weight))
                         .OrderByDescending(node => node.Weight)
                         .ThenByDescending(node => node.TrustRating)
                         .ThenByDescending(node => node.IncidentLinkCount)
                         .ThenBy(node => node.Id)
                         .Take(MaximumMacroLandmarks))
            {
                MacroLandmarks.Add(landmark);
            }

            Dictionary<string, int>? overviewCounts = visualizerOverview?.Buckets
                .ToDictionary(bucket => bucket.BucketKey, bucket => bucket.NodeCount, StringComparer.Ordinal);
            var loadedBuckets = Layout.Buckets
                .Select(bucket => new
                {
                    Bucket = bucket,
                    NodeCount = overviewCounts is not null && overviewCounts.TryGetValue(bucket.Key, out int fullCount)
                        ? fullCount
                        : allNodes.Count(node =>
                            string.Equals(node.LayoutBucketKey, bucket.Key, StringComparison.Ordinal))
                })
                .Where(item => item.NodeCount > 0)
                .OrderByDescending(item => item.NodeCount)
                .ThenBy(item => item.Bucket.Key, StringComparer.Ordinal)
                .Take(MaximumMacroHubBadges)
                .ToArray();
            if (loadedBuckets.Length == 0) return;
            foreach (var item in loadedBuckets)
            {
                VisiblePrimaryBuckets.Add(item.Bucket);
            }

            var loadedBucketKeys = loadedBuckets.Select(item => item.Bucket.Key).ToHashSet(StringComparer.Ordinal);
            var bucketByNodeId = allNodes
                .Where(node => !string.IsNullOrWhiteSpace(node.LayoutBucketKey))
                .ToDictionary(node => node.Id, node => node.LayoutBucketKey);
            var aggregates = new Dictionary<(string Source, string Target), (int Count, double Confidence)>();

            foreach (VisualizerLinkDto link in allLinks)
            {
                if ((link.IsVisualOnly && !ShowStagedContainmentLinks) ||
                    (MinWeightThreshold > 0.0 && !link.IsVisualOnly &&
                     !string.Equals(link.Origin, "Structural", StringComparison.OrdinalIgnoreCase) &&
                     (!double.IsFinite(link.Confidence) || link.Confidence < MinWeightThreshold)) ||
                    !bucketByNodeId.TryGetValue(link.SourceId, out string? sourceBucket) ||
                    !bucketByNodeId.TryGetValue(link.TargetId, out string? targetBucket) ||
                    string.Equals(sourceBucket, targetBucket, StringComparison.Ordinal) ||
                    !loadedBucketKeys.Contains(sourceBucket) || !loadedBucketKeys.Contains(targetBucket))
                {
                    continue;
                }

                if (string.CompareOrdinal(sourceBucket, targetBucket) > 0)
                {
                    (sourceBucket, targetBucket) = (targetBucket, sourceBucket);
                }

                var key = (sourceBucket, targetBucket);
                aggregates.TryGetValue(key, out (int Count, double Confidence) current);
                double confidence = double.IsFinite(link.Confidence) ? Math.Max(0.0, link.Confidence) : 0.0;
                aggregates[key] = (current.Count + 1, current.Confidence + confidence);
            }

            var orderedAggregates = aggregates
                .Select(pair => new VisualizerAggregatedInterClusterLinkDto(
                    pair.Key.Source,
                    pair.Key.Target,
                    pair.Value.Count,
                    pair.Value.Confidence))
                .OrderByDescending(link => link.LinkCount)
                .ThenByDescending(link => link.AggregateConfidence)
                .ThenBy(link => link.SourceBucketKey, StringComparer.Ordinal)
                .ThenBy(link => link.TargetBucketKey, StringComparer.Ordinal)
                .Take(MaximumAggregatedInterClusterLinks)
                .ToArray();
            foreach (VisualizerAggregatedInterClusterLinkDto link in orderedAggregates)
            {
                MacroInterClusterLinks.Add(link);
            }

            var incidentCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var pair in aggregates)
            {
                incidentCounts[pair.Key.Source] = incidentCounts.GetValueOrDefault(pair.Key.Source) + pair.Value.Count;
                incidentCounts[pair.Key.Target] = incidentCounts.GetValueOrDefault(pair.Key.Target) + pair.Value.Count;
            }

            foreach (var item in loadedBuckets)
            {
                VisualizerLayoutBucketDto bucket = item.Bucket;
                MacroHubBadges.Add(new VisualizerMacroHubBadgeDto(
                    bucket.Key,
                    bucket.TargetKind,
                    bucket.IsTrusted ?? true,
                    item.NodeCount,
                    incidentCounts.GetValueOrDefault(bucket.Key),
                    bucket.CenterX,
                    bucket.CenterY,
                    bucket.CenterZ));
            }
        }

        private void FocusCluster(string? bucketKey)
        {
            if (bucketKey is null) return;
            VisualizerClusterFocusOption? option = AvailableClusterFocus.FirstOrDefault(candidate =>
                !candidate.IsOverview && string.Equals(candidate.Key, bucketKey, StringComparison.Ordinal));
            if (option is not null) SelectedClusterFocus = option;
        }

        private void ReturnToOverview()
        {
            VisualizerClusterFocusOption overview = AvailableClusterFocus.First(option => option.IsOverview);
            SelectedClusterFocus = overview;
        }

        private void NavigateBack()
        {
            if (!CanGoBack) return;
            if (SelectedClusterFocus.IsSubCluster)
            {
                VisualizerClusterFocusOption? parent = AvailableClusterFocus.FirstOrDefault(option =>
                    !option.IsOverview && !option.IsSubCluster &&
                    string.Equals(option.Key, SelectedClusterFocus.ParentBucketKey, StringComparison.Ordinal));
                if (parent is not null)
                {
                    SelectedClusterFocus = parent;
                    return;
                }
            }
            ReturnToOverview();
        }

        private void NotifyHierarchyPresentationChanged()
        {
            OnPropertyChanged(nameof(IsSphereFirstView));
            OnPropertyChanged(nameof(IsSphereFirstOverview));
            OnPropertyChanged(nameof(IsHierarchyScene));
            OnPropertyChanged(nameof(ShowSceneClusterSpheres));
            OnPropertyChanged(nameof(ShowPrimarySpheres));
            OnPropertyChanged(nameof(ShowClusterArms));
            OnPropertyChanged(nameof(IsClusterFocused));
            OnPropertyChanged(nameof(IsClusterLeafLevel));
            OnPropertyChanged(nameof(CanGoBack));
            OnPropertyChanged(nameof(FocusedSphereKey));
        }

        private void ResetClusterFocusForModeChange()
        {
            VisualizerClusterFocusOption? overview = AvailableClusterFocus.FirstOrDefault(option => option.IsOverview);
            if (overview is null || selectedClusterFocus.IsOverview) return;
            selectedClusterFocus = overview;
            ResetInspectedCrossClusterReveal();
            OnPropertyChanged(nameof(SelectedClusterFocus));
            ReturnToOverviewCommand?.RaiseCanExecuteChanged();
        }

        private void UpdateClusterFocusStatus()
        {
            if (!SelectedClusterFocus.IsOverview && ViewMode == TensorViewMode)
            {
                ClusterFocusStatus = "Primary graph bucket focus is unavailable in the tensor architecture view.";
                return;
            }

            if (!IsClusterFocused)
            {
                if (IsSphereFirstOverview)
                {
                    int sphereCount = Layout?.Buckets.Count ?? 0;
                    string sphereStatus = SubClusterSphereStatus;
                    ClusterFocusStatus = $"Overview: {sphereCount:N0} sphere(s) showing {(visualizerOverview?.TotalNodeCount ?? allNodes.Count):N0} nodes in full store (nodes hidden until a leaf sphere is selected)." +
                                         (sphereStatus.Length == 0 ? string.Empty : " " + sphereStatus);
                }
                else
                {
                    ClusterFocusStatus = $"Overview: {VisibleNodes.Count:N0} node(s) from the current snapshot (snapshot cap {MaxNodes:N0}).";
                }
                return;
            }

            if (IsPrimaryWithSubClustersFocused)
            {
                int subClusterCount = AvailableClusterFocus.Count(option => option.IsSubCluster &&
                    string.Equals(option.ParentBucketKey, SelectedClusterFocus.Key, StringComparison.Ordinal));
                string sphereStatus = SubClusterSphereStatus;
                ClusterFocusStatus = $"Focused {SelectedClusterFocus.DisplayName}: {subClusterCount:N0} sub-cluster sphere(s) (nodes hidden until a leaf is selected)." +
                                     (sphereStatus.Length == 0 ? string.Empty : " " + sphereStatus);
                return;
            }

            string? focusedBucketKey = SelectedClusterFocus.IsSubCluster ? null : SelectedClusterFocus.Key;
            string? focusedSubClusterKey = SelectedClusterFocus.IsSubCluster
                ? SelectedClusterFocus.PersistedClusterKey
                : null;
            int inspectedNeighborCount = VisibleNodes.Count(node =>
                !node.IsVirtual && !IsNodeInFocusScope(node.Id, focusedBucketKey, focusedSubClusterKey));
            string neighborText = inspectedNeighborCount == 0
                ? string.Empty
                : $"; {inspectedNeighborCount:N0} inspected cross-cluster neighbor(s)";
            int revealCap = EffectiveRevealCap;
            string scopeText = scopeLoaded
                ? $" Showing {scopeLoadedNodeCount:N0} of {scopeTotalNodeCount:N0} nodes."
                : string.Empty;
            ClusterFocusStatus = $"Focused {SelectedClusterFocus.DisplayName}: showing {VisibleNodes.Count:N0} loaded node(s) " +
                                 $"(budget {revealCap:N0}; snapshot cap {MaxNodes:N0}{neighborText}).{scopeText}";
        }

        private async Task LoadTensorProjectionAsync(CancellationToken cancellationToken)
        {
            if (!engineService.IsModelLoaded)
            {
                TensorProjectionStatus = "Load an .a12 model before building its tensor architecture view.";
                return;
            }

            IsTensorProjectionBusy = true;
            TensorProjectionStatus = "Reading cached tensor statistics and building virtual layer nodes...";
            try
            {
                IReadOnlyList<TensorStatistics> statistics =
                    await engineService.GetLoadedModelTensorStatisticsAsync(cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    BuildTensorProjection(statistics);
                    int projectedNodeCount = tensorNodes.Count + tensorVocabularyNodes.Count;
                    int projectedLinkCount = tensorLinks.Count + tensorVocabularyLinks.Count;
                    TensorProjectionStatus = $"Tensor architecture ready: {projectedNodeCount:N0} virtual node(s), {projectedLinkCount:N0} link(s).";
                    ApplyFilters();
                    StatusMessage = TensorProjectionStatus;
                });
            }
            catch (OperationCanceledException)
            {
                TensorProjectionStatus = "Tensor architecture load cancelled.";
                throw;
            }
            catch (Exception ex)
            {
                TensorProjectionStatus = $"Tensor architecture load failed: {ex.Message}";
                StatusMessage = TensorProjectionStatus;
                dialogService.ShowError(TensorProjectionStatus);
            }
            finally
            {
                IsTensorProjectionBusy = false;
            }
        }

        private async Task ProjectLayerHubsAsync(CancellationToken cancellationToken)
        {
            if (!engineService.IsModelLoaded || !IsSemanticViewMode)
            {
                LayerProjectionStatus = "Load a model and select Mode 1 before projecting virtual layer hubs.";
                return;
            }

            IsLayerProjectionBusy = true;
            LayerProjectionStatus = "Reading loaded-model tensor summaries and building layer hubs...";
            try
            {
                IReadOnlyList<TensorStatistics> statistics =
                    await engineService.GetLoadedModelTensorStatisticsAsync(cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    layerProjectionStatistics = statistics.ToArray();
                    BuildLayerHubProjection(layerProjectionStatistics);
                    LayerProjectionStatus = layerProjectionNodes.Count == 0
                        ? "No transformer layer tensor statistics are available in the loaded model."
                        : $"Projected {layerProjectionNodes.Count - 1:N0} virtual layer hub(s) from loaded-model tensor summaries.";
                    ApplyFilters();
                    FrameAllRequestId++;
                    StatusMessage = LayerProjectionStatus;
                });
            }
            catch (OperationCanceledException)
            {
                LayerProjectionStatus = "Layer-hub projection cancelled.";
                throw;
            }
            catch (Exception ex)
            {
                LayerProjectionStatus = $"Layer-hub projection failed: {ex.Message}";
                StatusMessage = LayerProjectionStatus;
                dialogService.ShowError(LayerProjectionStatus);
            }
            finally
            {
                IsLayerProjectionBusy = false;
            }
        }

        private async Task ProjectTokenLayerAttributionAsync(CancellationToken cancellationToken)
        {
            VisualizerNodeDto? selectedToken = Inspector.SelectedNode;
            if (selectedToken is null || selectedToken.IsVirtual || selectedToken.ModelTokenId is not int tokenId)
            {
                TokenLayerAttributionStatus = "Select a persisted Model token before projecting layer attribution.";
                return;
            }
            if (!IsSemanticViewMode)
            {
                TokenLayerAttributionStatus = "Select Mode 1 before projecting token-to-layer attribution.";
                return;
            }

            IsTokenLayerAttributionBusy = true;
            tokenLayerAttributionLinks.Clear();
            clusterLayerAttributionLinks.Clear();
            TokenLayerAttributionStatus = $"Projecting token {tokenId} through loaded-model layer matrices...";
            try
            {
                IReadOnlyList<ProjectionNorm> projections =
                    await engineService.GetLoadedModelTokenProjectionNormsAsync(tokenId, cancellationToken);
                IReadOnlyList<TensorStatistics> statistics =
                    await engineService.GetLoadedModelTensorStatisticsAsync(cancellationToken);

                await dispatcherService.InvokeAsync(() =>
                {
                    layerProjectionStatistics = statistics.ToArray();
                    BuildLayerHubProjection(layerProjectionStatistics);
                    BuildTokenLayerAttribution(selectedToken, tokenId, projections);
                    ApplyFilters();
                    TokenLayerAttributionStatus = tokenLayerAttributionLinks.Count == 0
                        ? $"No finite layer projection norms were returned for token {tokenId}."
                        : $"Projected token {tokenId} to {tokenLayerAttributionLinks.Count:N0} layer(s) using aggregated Q/K/V/output/gate/up L2 norms.";
                    StatusMessage = TokenLayerAttributionStatus;
                    FrameAllRequestId++;
                });
            }
            catch (OperationCanceledException)
            {
                TokenLayerAttributionStatus = "Token-to-layer attribution cancelled.";
                throw;
            }
            catch (Exception ex)
            {
                TokenLayerAttributionStatus = $"Token-to-layer attribution failed: {ex.Message}";
                StatusMessage = TokenLayerAttributionStatus;
                dialogService.ShowError(TokenLayerAttributionStatus);
            }
            finally
            {
                IsTokenLayerAttributionBusy = false;
            }
        }

        private async Task ProjectClusterLayerAttributionAsync(CancellationToken cancellationToken)
        {
            if (!IsSemanticViewMode)
            {
                ClusterLayerAttributionStatus = "Select Mode 1 before projecting cluster-to-layer attribution.";
                return;
            }

            VisualizerNodeDto[] seeds = VisibleNodes
                .Where(node => !node.IsVirtual && node.ModelTokenId.HasValue &&
                               string.Equals(node.PartOfSpeech, "Model", StringComparison.OrdinalIgnoreCase))
                .OrderBy(node => node.ModelTokenId)
                .ThenBy(node => node.Id)
                .Take(Math.Min(MaximumClusterAttributionSeeds, ClusterNodeBudget))
                .ToArray();
            if (seeds.Length == 0)
            {
                ClusterLayerAttributionStatus = "No persisted Model tokens are visible in the current overview/focus.";
                return;
            }
            int attributionSeedCap = Math.Min(MaximumClusterAttributionSeeds, ClusterNodeBudget);

            IsClusterLayerAttributionBusy = true;
            tokenLayerAttributionLinks.Clear();
            clusterLayerAttributionLinks.Clear();
            ClusterLayerAttributionStatus =
                $"Projecting measured layer norms for {seeds.Length} of at most {attributionSeedCap:N0} visible Model-token seed(s)...";
            try
            {
                var projectionsByToken = new List<(VisualizerNodeDto Token, int TokenId, IReadOnlyList<ProjectionNorm> Norms)>(seeds.Length);
                foreach (VisualizerNodeDto seed in seeds)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int tokenId = seed.ModelTokenId!.Value;
                    IReadOnlyList<ProjectionNorm> norms =
                        await engineService.GetLoadedModelTokenProjectionNormsAsync(tokenId, cancellationToken);
                    projectionsByToken.Add((seed, tokenId, norms));
                }

                IReadOnlyList<TensorStatistics> statistics =
                    await engineService.GetLoadedModelTensorStatisticsAsync(cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    layerProjectionStatistics = statistics.ToArray();
                    BuildLayerHubProjection(layerProjectionStatistics);
                    foreach (var projection in projectionsByToken)
                    {
                        clusterLayerAttributionLinks.AddRange(CreateTokenLayerAttributionLinks(
                            projection.Token,
                            projection.TokenId,
                            projection.Norms,
                            "cluster_layer_attribution"));
                    }
                    ApplyFilters();
                    ClusterLayerAttributionStatus = clusterLayerAttributionLinks.Count == 0
                        ? "The selected tokens returned no finite layer projection norms."
                        : $"Projected {clusterLayerAttributionLinks.Count:N0} token-to-layer link(s) from {projectionsByToken.Count:N0} of at most {attributionSeedCap:N0} Model-token seed(s).";
                    StatusMessage = ClusterLayerAttributionStatus;
                    FrameAllRequestId++;
                });
            }
            catch (OperationCanceledException)
            {
                ClusterLayerAttributionStatus = "Cluster-to-layer attribution cancelled.";
                throw;
            }
            catch (Exception ex)
            {
                ClusterLayerAttributionStatus = $"Cluster-to-layer attribution failed: {ex.Message}";
                StatusMessage = ClusterLayerAttributionStatus;
                dialogService.ShowError(ClusterLayerAttributionStatus);
            }
            finally
            {
                IsClusterLayerAttributionBusy = false;
            }
        }

        private void BuildTokenLayerAttribution(
            VisualizerNodeDto selectedToken,
            int tokenId,
            IReadOnlyList<ProjectionNorm> projections)
        {
            tokenLayerAttributionLinks.Clear();
            tokenLayerAttributionLinks.AddRange(CreateTokenLayerAttributionLinks(
                selectedToken, tokenId, projections, "token_layer_attribution"));
        }

        private List<VisualizerLinkDto> CreateTokenLayerAttributionLinks(
            VisualizerNodeDto selectedToken,
            int tokenId,
            IReadOnlyList<ProjectionNorm> projections,
            string labelPrefix)
        {
            var links = new List<VisualizerLinkDto>();
            var squaredNormsByLayer = new SortedDictionary<int, double>();
            foreach (ProjectionNorm projection in projections)
            {
                if (!TryGetLayerIndex(projection.Name, out int layerIndex) ||
                    layerIndex < 0 || layerIndex >= MaximumModelLayerHubs ||
                    !float.IsFinite(projection.L2Norm) || projection.L2Norm < 0f)
                {
                    continue;
                }

                squaredNormsByLayer.TryGetValue(layerIndex, out double squaredNorm);
                squaredNormsByLayer[layerIndex] = squaredNorm + (double)projection.L2Norm * projection.L2Norm;
            }

            if (squaredNormsByLayer.Count == 0) return links;
            double maximumNorm = squaredNormsByLayer.Values.Max(value => Math.Sqrt(value));
            if (!double.IsFinite(maximumNorm) || maximumNorm <= 0.0) return links;

            VisualizerNodeDto sourceNode = allNodes.FirstOrDefault(node => node.Id == selectedToken.Id) ?? selectedToken;
            foreach (KeyValuePair<int, double> layerNorm in squaredNormsByLayer)
            {
                VisualizerNodeDto? layerNode = layerProjectionNodes.FirstOrDefault(node =>
                    string.Equals(node.Label, "Layer " + layerNorm.Key.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        StringComparison.Ordinal));
                if (layerNode is null) continue;

                double aggregateNorm = Math.Sqrt(layerNorm.Value);
                double confidence = Math.Clamp(aggregateNorm / maximumNorm, 0.0, 1.0);
                string label = $"{labelPrefix}:{tokenId}:{layerNorm.Key}";
                links.Add(new VisualizerLinkDto(
                    sourceNode.Id,
                    layerNode.Id,
                    "TokenLayerAttribution",
                    confidence,
                    VirtualId(labelPrefix + ":" + tokenId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
                              layerNorm.Key.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    sourceNode.Label,
                    layerNode.Label,
                    label,
                    "ModelProjection",
                    "ModelWeightInspector"));
            }
            return links;
        }

        private void BuildLayerHubProjection(IReadOnlyList<TensorStatistics> statistics)
        {
            layerProjectionNodes.Clear();
            layerProjectionLinks.Clear();
            IGrouping<int, TensorStatistics>[] layers = statistics
                .Where(tensor => TryGetLayerIndex(tensor.Name, out int index) && index is >= 0 and < MaximumModelLayerHubs)
                .GroupBy(tensor => GetLayerIndex(tensor.Name))
                .OrderBy(group => group.Key)
                .ToArray();
            if (layers.Length == 0) return;

            double anchorX = Layout?.AnchorX ?? 0.0;
            double anchorY = Layout?.AnchorY ?? 0.0;
            double anchorZ = Layout?.AnchorZ ?? 0.0;
            double maxLayerRms = layers
                .Select(group => group.Where(tensor => double.IsFinite(tensor.Rms))
                    .Select(tensor => tensor.Rms)
                    .DefaultIfEmpty(0.0)
                    .Average())
                .DefaultIfEmpty(0.0)
                .Max();
            Guid rootId = VirtualId("layer-hub:root");
            layerProjectionNodes.Add(CreateVirtualNode(
                rootId,
                "Transformer Layers",
                "ModelLayer",
                anchorX,
                anchorY,
                anchorZ,
                1.8,
                0.82,
                $"Virtual layer-stack hub | {layers.Length} layer(s) summarized from loaded tensor statistics.",
                "ModelLayers"));

            double centerOffset = (layers.Length - 1) * 0.5;
            foreach (IGrouping<int, TensorStatistics> layer in layers)
            {
                TensorStatistics[] layerTensors = layer.ToArray();
                double[] finiteRmsValues = layerTensors
                    .Where(tensor => double.IsFinite(tensor.Rms))
                    .Select(tensor => tensor.Rms)
                    .ToArray();
                double meanRms = finiteRmsValues.Length == 0 ? 0.0 : finiteRmsValues.Average();
                double maximumRms = finiteRmsValues.Length == 0 ? 0.0 : finiteRmsValues.Max();
                double magnitude = maxLayerRms > 0.0 ? Math.Clamp(meanRms / maxLayerRms, 0.0, 1.0) : 0.0;
                double angle = layer.Key * 2.399963229728653;
                double x = anchorX + Math.Cos(angle) * 6.0;
                double y = anchorY + (layer.Key - centerOffset) * 1.5;
                double z = anchorZ + Math.Sin(angle) * 6.0;
                Guid layerId = VirtualId("layer-hub:" + layer.Key.ToString(System.Globalization.CultureInfo.InvariantCulture));
                string summary =
                    $"Virtual Layer {layer.Key} | {layerTensors.Length} tensor(s) | mean RMS {meanRms:F5} | maximum RMS {maximumRms:F5}.";
                layerProjectionNodes.Add(CreateVirtualNode(
                    layerId,
                    "Layer " + layer.Key.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "ModelLayer",
                    x,
                    y,
                    z,
                    1.0 + magnitude * 0.6,
                    0.5 + magnitude * 0.5,
                    summary,
                    "ModelLayers"));
                layerProjectionLinks.Add(CreateVirtualLink(rootId, layerId, "ContainsLayer", "model_layer:" + layer.Key));
            }
        }

        private async Task ProjectTokenSimilaritiesAsync(CancellationToken cancellationToken)
        {
            VisualizerNodeDto? focusNode = Inspector.SelectedNode;
            if (focusNode?.ModelTokenId is not int focusTokenId)
            {
                SimilarityProjectionStatus = "Select a Model token to project its nearest embedding neighbors.";
                return;
            }
            if (!IsSimilarityProjectionView)
            {
                SimilarityProjectionStatus = "Select the semantic or token view before projecting similarity neighbors.";
                return;
            }

            IsSimilarityProjectionBusy = true;
            SimilarityProjectionStatus = $"Scanning top-{TopKNeighbors} embedding neighbors for token {focusTokenId}...";
            try
            {
                // The inspector includes the query token itself, so request one extra result and omit that self edge.
                IReadOnlyList<VisualizerTokenSimilarityDto> neighbors =
                    await engineService.GetLoadedModelTokenSimilaritiesAsync(
                        focusTokenId,
                        TopKNeighbors + 1,
                        MinWeightThreshold,
                        cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    BuildTokenSimilarityProjection(focusNode, focusTokenId, neighbors);
                    SimilarityProjectionStatus = $"Projected {similarityLinks.Count:N0} neighbor link(s) for token {focusTokenId}.";
                    ApplyFilters();
                    FrameAllRequestId++;
                    StatusMessage = SimilarityProjectionStatus;
                });
            }
            catch (OperationCanceledException)
            {
                SimilarityProjectionStatus = "Embedding-similarity projection cancelled.";
                throw;
            }
            catch (Exception ex)
            {
                SimilarityProjectionStatus = $"Embedding-similarity projection failed: {ex.Message}";
                StatusMessage = SimilarityProjectionStatus;
                dialogService.ShowError(SimilarityProjectionStatus);
            }
            finally
            {
                IsSimilarityProjectionBusy = false;
            }
        }

        private async Task ProjectClusterSimilaritiesAsync(CancellationToken cancellationToken)
        {
            if (!IsSimilarityProjectionView)
            {
                ClusterSimilarityProjectionStatus = "Select the semantic or token view before projecting cluster neighbors.";
                return;
            }

            VisualizerNodeDto[] seeds = VisibleNodes
                .Where(node => !node.IsVirtual && node.ModelTokenId.HasValue)
                .OrderBy(node => node.ModelTokenId)
                .ThenBy(node => node.Id)
                .Take(Math.Min(MaximumClusterSimilaritySeeds, ClusterNodeBudget))
                .ToArray();
            if (seeds.Length == 0)
            {
                ClusterSimilarityProjectionStatus = "No loaded Model tokens are visible in the current overview/focus.";
                return;
            }

            IsClusterSimilarityProjectionBusy = true;
            ClusterSimilarityProjectionStatus =
                $"Scanning top-{TopKNeighbors} neighbors for at most {seeds.Length} visible Model-token seed(s)...";
            try
            {
                var projections = new List<(VisualizerNodeDto FocusNode, int FocusTokenId,
                    IReadOnlyList<VisualizerTokenSimilarityDto> Neighbors)>(seeds.Length);
                foreach (VisualizerNodeDto seed in seeds)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int tokenId = seed.ModelTokenId!.Value;
                    // Inspector results include the seed token itself; one extra result preserves the requested neighbor count.
                    IReadOnlyList<VisualizerTokenSimilarityDto> neighbors =
                        await engineService.GetLoadedModelTokenSimilaritiesAsync(
                            tokenId,
                            TopKNeighbors + 1,
                            MinWeightThreshold,
                            cancellationToken);
                    projections.Add((seed, tokenId, neighbors));
                }

                await dispatcherService.InvokeAsync(() =>
                {
                    BuildTokenSimilarityProjections(projections);
                    ApplyFilters();
                    ClusterSimilarityProjectionStatus =
                        $"Projected {similarityLinks.Count:N0} neighbor link(s) from {projections.Count:N0} of at most {MaximumClusterSimilaritySeeds} Model-token seed(s).";
                    FrameAllRequestId++;
                    StatusMessage = ClusterSimilarityProjectionStatus;
                });
            }
            catch (OperationCanceledException)
            {
                ClusterSimilarityProjectionStatus = "Cluster-wide embedding-similarity projection cancelled.";
                throw;
            }
            catch (Exception ex)
            {
                ClusterSimilarityProjectionStatus = $"Cluster-wide embedding-similarity projection failed: {ex.Message}";
                StatusMessage = ClusterSimilarityProjectionStatus;
                dialogService.ShowError(ClusterSimilarityProjectionStatus);
            }
            finally
            {
                IsClusterSimilarityProjectionBusy = false;
            }
        }

        private void BuildTokenSimilarityProjection(
            VisualizerNodeDto focusNode,
            int focusTokenId,
            IReadOnlyList<VisualizerTokenSimilarityDto> neighbors)
        {
            BuildTokenSimilarityProjections(new[] { (focusNode, focusTokenId, neighbors) });
        }

        private void BuildTokenSimilarityProjections(
            IReadOnlyList<(VisualizerNodeDto FocusNode, int FocusTokenId,
                IReadOnlyList<VisualizerTokenSimilarityDto> Neighbors)> projections)
        {
            similarityNodes.Clear();
            similarityLinks.Clear();
            Dictionary<int, VisualizerNodeDto> existingModelNodes = allNodes
                .Where(node => node.ModelTokenId.HasValue)
                .GroupBy(node => node.ModelTokenId!.Value)
                .ToDictionary(group => group.Key, group => group.First());
            var virtualNodesByTokenId = new Dictionary<int, VisualizerNodeDto>();
            var projectedPairs = new HashSet<(int SourceTokenId, int TargetTokenId)>();

            int projectedIndex = 0;
            foreach (var projection in projections.OrderBy(item => item.FocusTokenId))
            {
                VisualizerNodeDto sourceNode = existingModelNodes.TryGetValue(
                    projection.FocusTokenId, out VisualizerNodeDto? snapshotFocus)
                    ? snapshotFocus
                    : projection.FocusNode;
                foreach (VisualizerTokenSimilarityDto neighbor in projection.Neighbors
                             .OrderByDescending(item => item.Cosine)
                             .ThenBy(item => item.TokenId))
                {
                    if (neighbor.TokenId == projection.FocusTokenId ||
                        !projectedPairs.Add((projection.FocusTokenId, neighbor.TokenId)))
                    {
                        continue;
                    }

                    VisualizerNodeDto targetNode;
                    if (existingModelNodes.TryGetValue(neighbor.TokenId, out VisualizerNodeDto? snapshotTarget))
                    {
                        targetNode = snapshotTarget;
                    }
                    else if (!virtualNodesByTokenId.TryGetValue(neighbor.TokenId, out targetNode!))
                    {
                        double angle = projectedIndex * 2.399963229728653;
                        double radius = 4.0 + (projectedIndex % 4) * 0.6;
                        double x = sourceNode.X + Math.Cos(angle) * radius;
                        double y = sourceNode.Y + Math.Sin(angle * 0.5) * 1.5;
                        double z = sourceNode.Z + Math.Sin(angle) * radius;
                        string label = string.Equals(neighbor.RawToken, neighbor.DecodedToken, StringComparison.Ordinal)
                            ? $"token {neighbor.TokenId}: {neighbor.DecodedToken}"
                            : $"token {neighbor.TokenId}: {neighbor.DecodedToken} [raw {neighbor.RawToken}]";
                        targetNode = CreateVirtualNode(
                            VirtualId("similarity-token:" + neighbor.WordId.ToString("N")),
                            label,
                            "Word",
                            x,
                            y,
                            z,
                            0.65,
                            Math.Clamp(neighbor.Cosine, 0.0, 1.0),
                            $"Model token {neighbor.TokenId} | cosine {neighbor.Cosine:F4} | raw {neighbor.RawToken}",
                            sourceNode.LayoutBucketKey,
                            targetId: neighbor.WordId,
                            partOfSpeech: "Model",
                            modelTokenId: neighbor.TokenId);
                        virtualNodesByTokenId.Add(neighbor.TokenId, targetNode);
                        similarityNodes.Add(targetNode);
                        projectedIndex++;
                    }

                    double confidence = Math.Clamp(neighbor.Cosine, 0.0, 1.0);
                    string labelKey = $"embedding_similarity:{projection.FocusTokenId}:{neighbor.TokenId}";
                    similarityLinks.Add(new VisualizerLinkDto(
                        sourceNode.Id,
                        targetNode.Id,
                        "Similarity",
                        confidence,
                        VirtualId("similarity-link:" + labelKey),
                        sourceNode.Label,
                        targetNode.Label,
                        labelKey,
                        "ModelProjection",
                        "ModelWeightInspector"));
                }
            }
        }

        private void BuildTensorProjection(IReadOnlyList<TensorStatistics> statistics)
        {
            tensorNodes.Clear();
            tensorLinks.Clear();
            tensorVocabularyNodes.Clear();
            tensorVocabularyLinks.Clear();
            if (statistics.Count == 0) return;

            double maximumRms = statistics.Max(tensor => double.IsFinite(tensor.Rms) ? tensor.Rms : 0.0);
            int maximumLayer = statistics
                .Select(tensor => TryGetLayerIndex(tensor.Name, out int layer) ? layer : -1)
                .DefaultIfEmpty(-1)
                .Max();
            double layerSpacing = 6.0;
            Guid architectureId = VirtualId("architecture:root");
            tensorNodes.Add(CreateVirtualNode(
                architectureId,
                "Model Architecture",
                "ModelLayer",
                0.0,
                -7.0,
                0.0,
                2.0,
                0.75,
                "Virtual hub for the loaded model tensor architecture.",
                "ModelArchitecture"));

            var layerNodes = new Dictionary<int, Guid>();
            foreach (IGrouping<int, TensorStatistics> layer in statistics
                         .Where(tensor => TryGetLayerIndex(tensor.Name, out _))
                         .GroupBy(tensor => GetLayerIndex(tensor.Name))
                         .OrderBy(group => group.Key))
            {
                double angle = 2.0 * Math.PI * layer.Key / 8.0;
                double centerX = Math.Cos(angle) * 5.0;
                double centerY = layer.Key * layerSpacing;
                double centerZ = Math.Sin(angle) * 5.0;
                Guid layerId = VirtualId("layer:" + layer.Key.ToString(System.Globalization.CultureInfo.InvariantCulture));
                layerNodes.Add(layer.Key, layerId);
                tensorNodes.Add(CreateVirtualNode(
                    layerId,
                    "Layer " + layer.Key.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "ModelLayer",
                    centerX,
                    centerY,
                    centerZ,
                    1.4,
                    0.8,
                    $"Layer {layer.Key}: {layer.Count():N0} tensor(s).",
                    "ModelLayers"));
                tensorLinks.Add(CreateVirtualLink(architectureId, layerId, "ContainsLayer", "model_layer:" + layer.Key));

                TensorStatistics[] layerTensors = layer.OrderBy(tensor => tensor.Name, StringComparer.Ordinal).ToArray();
                for (int index = 0; index < layerTensors.Length; index++)
                {
                    TensorStatistics tensor = layerTensors[index];
                    double tensorAngle = (2.0 * Math.PI * index) / Math.Max(1, layerTensors.Length);
                    double x = centerX + Math.Cos(tensorAngle) * 2.0;
                    double z = centerZ + Math.Sin(tensorAngle) * 2.0;
                    double y = centerY + ((index % 2 == 0) ? 0.8 : -0.8);
                    Guid tensorId = AddTensorNode(tensor, x, y, z, maximumRms);
                    tensorLinks.Add(CreateVirtualLink(layerId, tensorId, "ContainsTensor", "model_tensor:" + tensor.Name));
                }
            }

            TensorStatistics[] globalTensors = statistics
                .Where(tensor => !TryGetLayerIndex(tensor.Name, out _))
                .OrderBy(tensor => tensor.Name, StringComparer.Ordinal)
                .ToArray();
            Guid? tokenEmbeddingTensorId = null;
            for (int index = 0; index < globalTensors.Length; index++)
            {
                TensorStatistics tensor = globalTensors[index];
                double y = tensor.Name == "token_embd" ? -3.0 : (maximumLayer + 1) * layerSpacing + 4.0 + index;
                Guid tensorId = AddTensorNode(tensor, 0.0, y, 0.0, maximumRms);
                if (string.Equals(tensor.Name, "token_embd", StringComparison.Ordinal))
                {
                    tokenEmbeddingTensorId = tensorId;
                }
                tensorLinks.Add(CreateVirtualLink(architectureId, tensorId, "ContainsTensor", "model_tensor:" + tensor.Name));
            }

            if (tokenEmbeddingTensorId.HasValue)
            {
                BuildTensorVocabularyClusterProjection(tokenEmbeddingTensorId.Value);
            }
        }

        private void BuildTensorVocabularyClusterProjection(Guid tokenEmbeddingTensorId)
        {
            var clusters = allNodes
                .Where(node => string.Equals(node.PartOfSpeech, "Model", StringComparison.OrdinalIgnoreCase) &&
                               !string.IsNullOrWhiteSpace(node.ClusterKey))
                .GroupBy(node => node.ClusterKey!, StringComparer.Ordinal)
                .Select(group => new { Key = group.Key, NodeCount = group.Count() })
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Take(MaximumVocabularyClusterHubs)
                .ToArray();
            if (clusters.Length == 0) return;

            int maximumClusterSize = clusters.Max(cluster => cluster.NodeCount);
            const int ClustersPerRing = 24;
            for (int index = 0; index < clusters.Length; index++)
            {
                var cluster = clusters[index];
                int ring = index / ClustersPerRing;
                int slot = index % ClustersPerRing;
                int ringCount = Math.Min(ClustersPerRing, clusters.Length - ring * ClustersPerRing);
                double angle = 2.0 * Math.PI * slot / Math.Max(1, ringCount);
                double radius = 4.5 + ring * 2.5;
                double x = Math.Cos(angle) * radius;
                double y = -3.0 + (ring % 2 == 0 ? -0.75 : 0.75);
                double z = Math.Sin(angle) * radius;
                double normalizedWeight = maximumClusterSize > 0
                    ? (double)cluster.NodeCount / maximumClusterSize
                    : 0.0;
                string label = DescribeVocabularyCluster(cluster.Key);
                string summary =
                    $"Persisted A12 sub-cluster {cluster.Key} | {cluster.NodeCount:N0} Model token(s) in the loaded snapshot.";
                Guid clusterNodeId = VirtualId("tensor-vocab-cluster:" + cluster.Key);
                tensorVocabularyNodes.Add(CreateVirtualNode(
                    clusterNodeId,
                    label,
                    "VocabularyCluster",
                    x,
                    y,
                    z,
                    0.75 + normalizedWeight * 0.5,
                    normalizedWeight,
                    summary,
                    "VocabularyClusters",
                    clusterKey: cluster.Key));
                string linkLabel = "tensor_vocab_cluster:" + cluster.Key;
                tensorVocabularyLinks.Add(new VisualizerLinkDto(
                    tokenEmbeddingTensorId,
                    clusterNodeId,
                    "EmbedsVocabularyCluster",
                    1.0,
                    VirtualId("tensor-vocab-link:" + cluster.Key),
                    "token_embd",
                    label,
                    linkLabel,
                    "ModelProjection",
                    "ModelWeightInspector"));
            }
        }

        private static string DescribeVocabularyCluster(string clusterKey)
        {
            const string subwordPrefix = "a12:subword:";
            const string byteSpecialPrefix = "a12:byte-special:";
            if (clusterKey.StartsWith(subwordPrefix, StringComparison.Ordinal))
            {
                return "A12 Subwords · " + clusterKey.Substring(subwordPrefix.Length);
            }
            if (clusterKey.StartsWith(byteSpecialPrefix, StringComparison.Ordinal))
            {
                return "A12 Bytes/Specials · " + clusterKey.Substring(byteSpecialPrefix.Length);
            }
            return "A12 Vocabulary · " + clusterKey;
        }

        private Guid AddTensorNode(TensorStatistics tensor, double x, double y, double z, double maximumRms)
        {
            double normalizedRms = maximumRms > 0.0 && double.IsFinite(tensor.Rms)
                ? Math.Clamp(tensor.Rms / maximumRms, 0.0, 1.0)
                : 0.0;
            double logParameterScale = Math.Clamp(Math.Log10(Math.Max(1L, tensor.ParameterCount)) / 12.0, 0.0, 1.0);
            string scaleSummary = string.Equals(tensor.Kind, "int8", StringComparison.OrdinalIgnoreCase)
                ? $"Group-{QMat.GroupSize} scales ({tensor.ParameterCount / QMat.GroupSize:N0} group(s)) " +
                  $"min/mean/max {tensor.MinimumScale:F5}/{tensor.MeanScale:F5}/{tensor.MaximumScale:F5}"
                : "No quantization scale groups (f32)";
            string summary =
                $"{tensor.Kind} {tensor.Rows:N0}x{tensor.Cols:N0} | {tensor.ParameterCount:N0} parameters | " +
                $"{tensor.PayloadBytes:N0} payload bytes | RMS {tensor.Rms:F5} | {scaleSummary} | " +
                (tensor.HasLora
                    ? $"LoRA A/B norms {tensor.LoraANorm:F5}/{tensor.LoraBNorm:F5}"
                    : "No attached LoRA factor");
            Guid tensorId = VirtualId("tensor:" + tensor.Name);
            tensorNodes.Add(CreateVirtualNode(
                tensorId,
                tensor.Name,
                "Tensor",
                x,
                y,
                z,
                0.5 + logParameterScale,
                0.45 + normalizedRms * 0.5,
                summary,
                "ModelTensors"));
            return tensorId;
        }

        private static VisualizerNodeDto CreateVirtualNode(
            Guid id,
            string label,
            string targetKind,
            double x,
            double y,
            double z,
            double size,
            double magnitude,
            string summary,
            string bucket,
            Guid targetId = default,
            string? partOfSpeech = null,
            int? modelTokenId = null,
            string? clusterKey = null)
        {
            byte red = (byte)Math.Clamp((int)(70 + magnitude * 170), 0, 255);
            byte green = (byte)Math.Clamp((int)(130 + magnitude * 90), 0, 255);
            byte blue = (byte)Math.Clamp((int)(210 - magnitude * 100), 0, 255);
            return new VisualizerNodeDto(
                id,
                label,
                targetKind,
                x,
                y,
                z,
                size,
                1.0,
                red,
                green,
                blue,
                TargetId: targetId,
                IsTrusted: false,
                Class: "ModelProjection",
                Weight: Math.Clamp(magnitude, 0.0, 1.0),
                Summary: summary,
                LayoutBucketKey: bucket,
                PartOfSpeech: partOfSpeech,
                IsVirtual: true,
                ModelTokenId: modelTokenId,
                ClusterKey: clusterKey);
        }

        private static VisualizerLinkDto CreateVirtualLink(Guid sourceId, Guid targetId, string relation, string label) =>
            new VisualizerLinkDto(
                sourceId,
                targetId,
                relation,
                1.0,
                VirtualId("link:" + label),
                label,
                label,
                label,
                "ModelProjection",
                "ModelWeightInspector");

        private static Guid VirtualId(string value)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes("OPEN-LRD.Visualizer:" + value));
            return new Guid(hash.AsSpan(0, 16));
        }

        private static bool TryGetLayerIndex(string tensorName, out int layerIndex)
        {
            layerIndex = -1;
            if (!tensorName.StartsWith("blk.", StringComparison.Ordinal)) return false;
            int separator = tensorName.IndexOf('.', 4);
            return separator > 4 && int.TryParse(tensorName.Substring(4, separator - 4), out layerIndex);
        }

        private static int GetLayerIndex(string tensorName)
        {
            _ = TryGetLayerIndex(tensorName, out int layerIndex);
            return layerIndex;
        }

        private async Task StartLiveReasoningAsync(CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(LivePromptText))
            {
                LiveReasoningStatus = "Enter a non-empty prompt first.";
                StatusMessage = LiveReasoningStatus;
                return;
            }
            if (!engineService.IsModelLoaded)
            {
                LiveReasoningStatus = "Load a .a12 model in the Workbench before starting live reasoning.";
                StatusMessage = LiveReasoningStatus;
                return;
            }
            if (!TryParseLiveSettings(out double temperature, out double topP, out int topK, out ulong seed))
            {
                return;
            }

            IsLiveReasoningBusy = true;
            try
            {
                if (engineService.HasActiveLiveReasoningSession || hasLiveReasoningSession)
                {
                    engineService.CloseLiveReasoningSession();
                }
                await dispatcherService.InvokeAsync(() =>
                {
                    ClearLiveSessionView("Prefilling prompt and building the first token distribution...");
                });
                var options = new LiveReasoningOptionsDto(
                    temperature, topP, topK, seed, MaxBranches: 16, UseChatTemplate: LiveUseChatTemplate);
                LiveReasoningSnapshotDto snapshot = await engineService.CreateLiveReasoningSessionAsync(
                    LivePromptText, options, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    if (!IsLiveViewMode) ViewMode = LiveReasoningViewMode;
                    liveViewClosed = false;
                    ApplyLiveSnapshot(snapshot);
                    LiveReasoningStatus = snapshot.Distribution is null
                        ? $"Live session ready: {snapshot.PromptTokenCount:N0} prompt token(s), branch {snapshot.ActiveBranch.Id}, no candidates available."
                        : $"Live session ready: {snapshot.PromptTokenCount:N0} prompt token(s), branch {snapshot.ActiveBranch.Id}, {snapshot.Distribution.TopCandidates.Count:N0} top candidate(s).";
                    StatusMessage = LiveReasoningStatus;
                    FrameAllRequestId++;
                });
            }
            catch (OperationCanceledException)
            {
                LiveReasoningStatus = "Live session start cancelled.";
                StatusMessage = LiveReasoningStatus;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    HasLiveReasoningSession = false;
                    IsLiveSessionCompleted = false;
                    LiveReasoningStatus = $"Live session failed: {ex.Message}";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private async Task StepLiveReasoningAsync(CancellationToken cancellationToken)
        {
            if (!hasLiveReasoningSession)
            {
                LiveReasoningStatus = "Start a live session first.";
                StatusMessage = LiveReasoningStatus;
                return;
            }

            IsLiveReasoningBusy = true;
            try
            {
                await EnsureLiveTraceLayerAsync(cancellationToken);
                LiveStepResultDto result = await engineService.SampleLiveReasoningTokenAsync(cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    ApplyLiveStepResult(result, $"Sampled {result.ChosenDisplayText}.");
                });
            }
            catch (OperationCanceledException)
            {
                LiveReasoningStatus = "Live step cancelled.";
                StatusMessage = LiveReasoningStatus;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveReasoningStatus = $"Live step failed: {ex.Message}";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private async Task CommitSelectedLiveCandidateAsync(CancellationToken cancellationToken)
        {
            LiveReasoningCandidateRow? candidate = SelectedLiveCandidate;
            if (candidate is null)
            {
                LiveReasoningStatus = "Select a next-token candidate first.";
                StatusMessage = LiveReasoningStatus;
                return;
            }
            if (!hasLiveReasoningSession)
            {
                LiveReasoningStatus = "Start a live session first.";
                StatusMessage = LiveReasoningStatus;
                return;
            }

            IsLiveReasoningBusy = true;
            try
            {
                await EnsureLiveTraceLayerAsync(cancellationToken);
                LiveStepResultDto result = await engineService.CommitLiveReasoningTokenAsync(candidate.TokenId, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    ApplyLiveStepResult(result, $"Forced {result.ChosenDisplayText} (id {result.ChosenTokenId}).");
                });
            }
            catch (OperationCanceledException)
            {
                LiveReasoningStatus = "Live commit cancelled.";
                StatusMessage = LiveReasoningStatus;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveReasoningStatus = $"Live commit failed: {ex.Message}";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private void CloseLiveReasoningSession()
        {
            try
            {
                if (engineService.HasActiveLiveReasoningSession || hasLiveReasoningSession)
                {
                    engineService.CloseLiveReasoningSession();
                }
            }
            catch (Exception ex)
            {
                LiveReasoningStatus = $"Closing the live session failed: {ex.Message}";
                StatusMessage = LiveReasoningStatus;
                return;
            }
            ClearLiveSessionView("Live reasoning session closed. The loaded model is available for other inference.");
        }

        private void ClearLiveSessionView(string status)
        {
            liveViewClosed = true;
            liveReplay = null;
            OnPropertyChanged(nameof(IsLiveReplayActive));
            liveSnapshot = null;
            OnPropertyChanged(nameof(LiveSnapshot));
            HasLiveReasoningSession = false;
            IsLiveSessionCompleted = false;
            LiveCandidates.Clear();
            SelectedLiveCandidate = null;
            LiveContinuationText = string.Empty;
            LiveSessionSummary = "No live session active.";
            LiveBranches.Clear();
            SelectedLiveBranch = null;
            LiveLayerOptions.Clear();
            LiveLayerOptions.Add(0);
            selectedLiveLayer = 0;
            OnPropertyChanged(nameof(SelectedLiveLayer));
            LiveHeadGateRows.Clear();
            LiveLayerTraceRows.Clear();
            LiveHeadTraceRows.Clear();
            liveLogitBiases.Clear();
            liveSuppressedTokens.Clear();
            LiveInterventionStatus = "No intervention staged.";
            LiveTraceStatus = "No step trace captured yet.";
            LiveTokenControlsStatus = "No candidate token controls staged.";
            LiveBranchDiffStatus = "Select a branch and diff it against the active one.";
            SetPreviewTracking(null, null);
            liveNodes.Clear();
            liveLinks.Clear();
            if (IsLiveViewMode) ApplyFilters();
            LiveReasoningStatus = status;
            StatusMessage = status;
            RaiseLiveCommandStates();
        }

        private void RaiseLiveCommandStates()
        {
            StartLiveReasoningCommand?.RaiseCanExecuteChanged();
            StepLiveReasoningCommand?.RaiseCanExecuteChanged();
            CommitSelectedLiveCandidateCommand?.RaiseCanExecuteChanged();
            CloseLiveReasoningSessionCommand?.RaiseCanExecuteChanged();
            StageLiveInterventionCommand?.RaiseCanExecuteChanged();
            ClearLiveInterventionCommand?.RaiseCanExecuteChanged();
            PreviewSelectedCandidateCommand?.RaiseCanExecuteChanged();
            AdoptPreviewBranchCommand?.RaiseCanExecuteChanged();
            DiscardPreviewBranchCommand?.RaiseCanExecuteChanged();
            ForkActiveBranchCommand?.RaiseCanExecuteChanged();
            ActivateSelectedLiveBranchCommand?.RaiseCanExecuteChanged();
            DiscardSelectedLiveBranchCommand?.RaiseCanExecuteChanged();
            BiasSelectedCandidateUpCommand?.RaiseCanExecuteChanged();
            BiasSelectedCandidateDownCommand?.RaiseCanExecuteChanged();
            SuppressSelectedCandidateCommand?.RaiseCanExecuteChanged();
            ClearLiveTokenControlsCommand?.RaiseCanExecuteChanged();
            ApplyLiveSamplingCommand?.RaiseCanExecuteChanged();
            SearchLiveCandidatesCommand?.RaiseCanExecuteChanged();
            ClearLiveCandidateSearchCommand?.RaiseCanExecuteChanged();
            ExportLiveSessionCommand?.RaiseCanExecuteChanged();
            ReplayLiveSessionCommand?.RaiseCanExecuteChanged();
            DiffSelectedLiveBranchCommand?.RaiseCanExecuteChanged();
        }

        private async Task EnsureLiveTraceLayerAsync(CancellationToken cancellationToken)
        {
            if (liveSnapshot?.TraceCaptureLayer is int currentLayer && currentLayer != SelectedLiveLayer)
            {
                await engineService.ConfigureLiveReasoningTraceLayerAsync(SelectedLiveLayer, cancellationToken);
                liveSnapshot = liveSnapshot with { TraceCaptureLayer = SelectedLiveLayer };
                OnPropertyChanged(nameof(LiveSnapshot));
            }
        }

        private bool TryParseLiveSampling(out double temperature, out double topP, out int topK)
        {
            temperature = 0.0;
            topP = 0.8;
            topK = 8;
            if (!double.TryParse(LiveTemperatureText, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedTemperature) ||
                !double.IsFinite(parsedTemperature) || parsedTemperature < 0.0)
            {
                return FailLiveSetting("Temperature must be a finite number >= 0.");
            }
            if (!double.TryParse(LiveTopPText, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedTopP) ||
                !double.IsFinite(parsedTopP) || parsedTopP <= 0.0 || parsedTopP > 1.0)
            {
                return FailLiveSetting("Top-P must be a finite number in (0, 1].");
            }
            if (!int.TryParse(LiveTopKText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedTopK) ||
                parsedTopK < 1 || parsedTopK > 64)
            {
                return FailLiveSetting("Top-K must be an integer between 1 and 64.");
            }
            temperature = parsedTemperature;
            topP = parsedTopP;
            topK = parsedTopK;
            return true;
        }

        private bool TryParseLiveSettings(out double temperature, out double topP, out int topK, out ulong seed)
        {
            seed = 1;
            if (!TryParseLiveSampling(out temperature, out topP, out topK))
            {
                return false;
            }
            if (!ulong.TryParse(LiveSeedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong parsedSeed))
            {
                return FailLiveSetting("Seed must be a non-negative integer.");
            }
            seed = parsedSeed;
            return true;
        }

        private bool FailLiveSetting(string message)
        {
            LiveReasoningStatus = message;
            StatusMessage = message;
            return false;
        }

        private void ApplyLiveSnapshot(LiveReasoningSnapshotDto snapshot, bool preserveCandidateSelection = false)
        {
            // A step that was in flight when the session was closed must not resurrect the view state.
            if (liveViewClosed)
            {
                return;
            }
            int? previousSelectedTokenId = preserveCandidateSelection ? SelectedLiveCandidate?.TokenId : null;
            bool hadPendingIntervention = liveSnapshot?.HasPendingIntervention == true;
            bool hadPersistentIntervention = liveSnapshot?.IsInterventionPersistent == true;
            bool hadTokenControls = liveSnapshot?.HasTokenControls == true;
            bool hadPersistentTokenControls = liveSnapshot?.IsTokenControlsPersistent == true;
            liveSnapshot = snapshot;
            OnPropertyChanged(nameof(LiveSnapshot));
            HasLiveReasoningSession = true;
            IsLiveSessionCompleted = snapshot.ActiveBranch.IsCompleted;
            LiveContinuationText = snapshot.ActiveBranch.Text;
            LiveSessionSummary = snapshot.ActiveBranch.IsCompleted
                ? $"Branch {snapshot.ActiveBranch.Id}: {snapshot.ActiveBranch.GeneratedTokens.Count:N0} generated token(s), completed ({snapshot.ActiveBranch.StopReason ?? "completed"})."
                : $"Branch {snapshot.ActiveBranch.Id} of {snapshot.Branches.Count:N0}: {snapshot.ActiveBranch.GeneratedTokens.Count:N0} generated token(s), {snapshot.PromptTokenCount:N0} prompt token(s).";

            int layerCount = snapshot.LayerCount;
            if (layerCount > 0)
            {
                if (LiveLayerOptions.Count != layerCount)
                {
                    LiveLayerOptions.Clear();
                    for (int layer = 0; layer < layerCount; layer++) LiveLayerOptions.Add(layer);
                }
                if (selectedLiveLayer >= layerCount)
                {
                    selectedLiveLayer = layerCount - 1;
                    OnPropertyChanged(nameof(SelectedLiveLayer));
                }
            }
            else if (LiveLayerOptions.Count == 0)
            {
                LiveLayerOptions.Add(0);
            }
            int headCount = snapshot.HeadCount;
            if (headCount > 0 && LiveHeadGateRows.Count != headCount)
            {
                LiveHeadGateRows.Clear();
                for (int head = 0; head < headCount; head++) LiveHeadGateRows.Add(new LiveHeadGateRow(head));
            }

            PopulateLiveBranches(snapshot.Branches);
            SelectedLiveBranch = LiveBranches.FirstOrDefault(branch => branch.IsActive);
            if (previewBranchId is int previewId && snapshot.Branches.All(branch => branch.Id != previewId))
            {
                SetPreviewTracking(null, null);
            }

            if (snapshot.Distribution is { } distribution)
            {
                PopulateLiveCandidates(distribution, previousSelectedTokenId);
            }
            else
            {
                LiveCandidates.Clear();
                SelectedLiveCandidate = null;
            }
            LiveCandidateSearchStatus = "Showing the current step's top-K candidates.";

            if (snapshot.HasPendingIntervention)
            {
                LiveInterventionStatus = snapshot.IsInterventionPersistent
                    ? $"Intervention active persistently at layer {selectedLiveLayer} (cleared only when you clear it)."
                    : $"Intervention staged for the next forward at layer {selectedLiveLayer} (consumed after that step).";
            }
            else if (hadPendingIntervention && !hadPersistentIntervention)
            {
                LiveInterventionStatus = "Intervention applied and cleared after the last forward.";
            }
            else
            {
                LiveInterventionStatus = "No intervention staged.";
            }

            if (snapshot.HasTokenControls)
            {
                LiveTokenControlsStatus = snapshot.IsTokenControlsPersistent
                    ? $"Candidate controls active: {liveLogitBiases.Count} bias(es), {liveSuppressedTokens.Count} suppressed (persistent until cleared)."
                    : $"Candidate controls staged: {liveLogitBiases.Count} bias(es), {liveSuppressedTokens.Count} suppressed for the next committed token.";
            }
            else
            {
                LiveTokenControlsStatus = hadTokenControls && !hadPersistentTokenControls
                    ? "Candidate controls applied and cleared after the last commit."
                    : "No candidate token controls staged.";
                liveLogitBiases.Clear();
                liveSuppressedTokens.Clear();
            }

            LiveLayerTraceRows.Clear();
            if (snapshot.LastTrace is { } trace)
            {
                int traceLayers = Math.Min(trace.ResidualAfterAttention.Count, trace.ResidualAfterMlp.Count);
                for (int layer = 0; layer < traceLayers; layer++)
                {
                    LiveLayerTraceRows.Add(new LiveLayerTraceRow(
                        layer,
                        trace.ResidualAfterAttention[layer],
                        trace.ResidualAfterMlp[layer]));
                }
            }
            RebuildLiveHeadTraceRows();
            UpdateLiveTraceStatus();
            RebuildLiveReasoningProjection(snapshot);
            ApplyFilters();
            RaiseLiveCommandStates();
        }

        private void PopulateLiveBranches(IReadOnlyList<LiveReasoningBranchDto> branches)
        {
            LiveBranches.Clear();
            var byId = new Dictionary<int, LiveReasoningBranchDto>();
            foreach (LiveReasoningBranchDto branch in branches) byId.TryAdd(branch.Id, branch);
            foreach (LiveReasoningBranchDto branch in branches)
            {
                // Indent forks under their parent so the flat list reads as a tree. The depth is
                // capped at the branch count so a malformed saved file with a parent cycle stops.
                int depth = 0;
                int? parent = branch.ParentBranchId;
                while (parent is int parentId && depth < branches.Count &&
                       byId.TryGetValue(parentId, out LiveReasoningBranchDto? parentBranch))
                {
                    depth++;
                    parent = parentBranch.ParentBranchId;
                }
                string indent = depth > 0 ? new string(' ', depth * 2) + "\u2514 " : string.Empty;
                LiveBranches.Add(new LiveReasoningBranchItem(
                    branch.Id,
                    branch.ParentBranchId,
                    branch.GeneratedTokens.Count,
                    branch.IsActive,
                    branch.IsCompleted,
                    branch.Text,
                    indent + DescribeLiveBranch(branch)));
            }
        }

        private void DiffSelectedLiveBranch()
        {
            if (SelectedLiveBranch is not { } selected) return;
            IReadOnlyList<LiveReasoningBranchDto>? branches = liveSnapshot?.Branches ?? liveReplay?.Branches;
            int activeId = liveSnapshot?.ActiveBranch.Id ?? liveReplay?.ActiveBranchId ?? -1;
            if (branches is null) return;
            LiveReasoningBranchDto? branch = branches.FirstOrDefault(entry => entry.Id == selected.Id);
            LiveReasoningBranchDto? active = branches.FirstOrDefault(entry => entry.Id == activeId);
            if (branch is null || active is null) return;
            if (branch.Id == active.Id)
            {
                LiveBranchDiffStatus = $"Branch {branch.Id} is the active branch.";
                return;
            }
            int shared = 0;
            while (shared < branch.GeneratedTokens.Count && shared < active.GeneratedTokens.Count &&
                   branch.GeneratedTokens[shared].TokenId == active.GeneratedTokens[shared].TokenId)
            {
                shared++;
            }
            int textShared = 0;
            while (textShared < branch.Text.Length && textShared < active.Text.Length &&
                   branch.Text[textShared] == active.Text[textShared])
            {
                textShared++;
            }
            string commonText = SharedTextPrefix(branch.Text, active.Text, 24)
                .Replace("\r", "\\r", StringComparison.Ordinal)
                .Replace("\n", "\\n", StringComparison.Ordinal);
            LiveBranchDiffStatus =
                $"Branch {branch.Id} vs active {active.Id}: {shared:N0} shared token(s), " +
                $"{branch.GeneratedTokens.Count - shared:N0} only in {branch.Id}, " +
                $"{active.GeneratedTokens.Count - shared:N0} only in {active.Id}; " +
                $"text agrees for {textShared:N0} char(s)" +
                (commonText.Length > 0 ? $" ('{commonText}')" : string.Empty) + ".";
        }

        private static string SharedTextPrefix(string first, string second, int maximum)
        {
            int length = 0;
            while (length < maximum && length < first.Length && length < second.Length && first[length] == second[length])
            {
                length++;
            }
            return first.Substring(0, length);
        }

        private static string DescribeLiveBranch(LiveReasoningBranchDto branch)
        {
            var builder = new StringBuilder();
            builder.Append("Branch ").Append(branch.Id);
            if (branch.ParentBranchId is int parentId)
            {
                builder.Append(" (fork of ").Append(parentId).Append(')');
            }
            if (branch.IsActive) builder.Append(" [active]");
            builder.Append(" — ").Append(branch.GeneratedTokens.Count).Append(" tok");
            if (branch.IsCompleted) builder.Append(", completed: ").Append(branch.StopReason ?? "done");
            return builder.ToString();
        }

        private void RebuildLiveHeadTraceRows()
        {
            LiveHeadTraceRows.Clear();
            if (liveSnapshot is not { } snapshot || snapshot.LastTrace is not { } trace) return;
            int heads = snapshot.HeadCount;
            if (heads <= 0) return;
            int layer = Math.Clamp(selectedLiveLayer, 0, Math.Max(0, snapshot.LayerCount - 1));
            int baseIndex = layer * heads;
            for (int head = 0; head < heads; head++)
            {
                int index = baseIndex + head;
                double before = index < trace.HeadNormsBeforeGates.Count ? trace.HeadNormsBeforeGates[index] : 0.0;
                double after = index < trace.HeadNormsAfterGates.Count ? trace.HeadNormsAfterGates[index] : 0.0;
                double entropy = 0.0;
                string attended = string.Empty;
                if (trace.AttentionCapture is { } capture && capture.Layer == layer && head < capture.Heads.Count)
                {
                    LiveHeadAttentionDto headCapture = capture.Heads[head];
                    entropy = headCapture.Entropy;
                    attended = DescribeAttendedTokens(snapshot, headCapture);
                }
                LiveHeadTraceRows.Add(new LiveHeadTraceRow(head, before, after, entropy, attended));
            }
        }

        private void UpdateLiveTraceStatus()
        {
            if (liveSnapshot is not { } snapshot || snapshot.LastTrace is not { } trace)
            {
                LiveTraceStatus = "No step trace captured yet.";
                return;
            }
            string captureText = trace.AttentionCapture is { } capture
                ? $"attention weights captured at layer {capture.Layer}"
                : "norms only (no attention capture)";
            LiveTraceStatus =
                $"Last forward on branch {snapshot.ActiveBranch.Id}: {captureText}. Head rows show layer {selectedLiveLayer}.";
        }

        private static string DescribeAttendedTokens(LiveReasoningSnapshotDto snapshot, LiveHeadAttentionDto headCapture)
        {
            if (headCapture.TopPositions.Count == 0) return string.Empty;
            var parts = new List<string>(headCapture.TopPositions.Count);
            foreach (LiveAttentionHitDto hit in headCapture.TopPositions)
            {
                string tokenText = string.Empty;
                if (hit.Position >= 0 && hit.Position < snapshot.PromptTokenCount)
                {
                    if (hit.Position < snapshot.PromptTokenPieces.Count)
                    {
                        tokenText = snapshot.PromptTokenPieces[hit.Position].DisplayText;
                    }
                }
                else
                {
                    int generatedIndex = hit.Position - snapshot.PromptTokenCount;
                    if (generatedIndex >= 0 && generatedIndex < snapshot.ActiveBranch.GeneratedTokens.Count)
                    {
                        tokenText = snapshot.ActiveBranch.GeneratedTokens[generatedIndex].DisplayText;
                    }
                }
                if (tokenText.Length == 0) tokenText = $"pos {hit.Position}";
                parts.Add($"{tokenText}:{hit.Weight:F2}");
            }
            return string.Join(", ", parts);
        }

        private void ApplyLiveStepResult(LiveStepResultDto result, string actionText)
        {
            ApplyLiveSnapshot(result.Snapshot);
            if (result.IsCompleted)
            {
                LiveReasoningStatus =
                    $"{actionText} Branch completed ({result.StopReason ?? "completed"}) after {result.Snapshot.ActiveBranch.GeneratedTokens.Count:N0} generated token(s).";
            }
            else
            {
                int candidateCount = result.Snapshot.Distribution?.TopCandidates.Count ?? 0;
                LiveReasoningStatus =
                    $"{actionText} {result.Snapshot.ActiveBranch.GeneratedTokens.Count:N0} generated token(s); {candidateCount:N0} next candidate(s) shown.";
            }
            StatusMessage = LiveReasoningStatus;
        }

        private static bool TryParseFiniteDouble(string? text, out double value)
        {
            value = 0.0;
            return double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                   double.IsFinite(value);
        }

        private async Task StageLiveInterventionAsync(CancellationToken cancellationToken)
        {
            if (!HasLiveReasoningSession)
            {
                LiveInterventionStatus = "Start a live session first.";
                StatusMessage = LiveInterventionStatus;
                return;
            }
            if (!TryBuildLiveIntervention(out LiveReasoningInterventionDto? intervention, out string error))
            {
                LiveInterventionStatus = error;
                StatusMessage = error;
                return;
            }
            IsLiveReasoningBusy = true;
            try
            {
                LiveReasoningSnapshotDto snapshot = await engineService.ConfigureLiveReasoningInterventionAsync(
                    intervention, LiveInterventionPersistent, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    ApplyLiveSnapshot(snapshot, preserveCandidateSelection: true);
                    LiveInterventionStatus = snapshot.IsInterventionPersistent
                        ? $"Intervention staged persistently for layer {SelectedLiveLayer}; it remains active until cleared."
                        : $"Intervention staged for the next forward at layer {SelectedLiveLayer}; it is consumed after that step.";
                    StatusMessage = LiveInterventionStatus;
                });
            }
            catch (OperationCanceledException)
            {
                LiveInterventionStatus = "Staging intervention cancelled.";
                StatusMessage = LiveInterventionStatus;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveInterventionStatus = $"Staging intervention failed: {ex.Message}";
                    StatusMessage = LiveInterventionStatus;
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private bool TryBuildLiveIntervention(out LiveReasoningInterventionDto? intervention, out string error)
        {
            intervention = null;
            error = string.Empty;
            int layer = SelectedLiveLayer;
            if (layer < 0 || (liveSnapshot is { LayerCount: > 0 } snapshot && layer >= snapshot.LayerCount))
            {
                error = "Selected intervention layer is outside the loaded model.";
                return false;
            }
            if (!TryParseFiniteDouble(LiveAttentionScaleText, out double attentionScale) || attentionScale < 0.0)
            {
                error = "Attention scale must be a finite number >= 0.";
                return false;
            }
            if (!TryParseFiniteDouble(LiveMlpScaleText, out double mlpScale) || mlpScale < 0.0)
            {
                error = "MLP scale must be a finite number >= 0.";
                return false;
            }
            var headGates = new List<double>(LiveHeadGateRows.Count);
            foreach (LiveHeadGateRow row in LiveHeadGateRows)
            {
                if (!TryParseFiniteDouble(row.GateText, out double gate) || gate < 0.0)
                {
                    error = $"Head {row.Head} gate must be a finite number >= 0.";
                    return false;
                }
                headGates.Add(gate);
            }
            if (!TryParseFiniteDouble(LiveResidualStrengthText, out double residualStrength))
            {
                error = "Residual strength must be a finite number.";
                return false;
            }
            int? residualTokenId = null;
            if (residualStrength != 0.0)
            {
                if (!int.TryParse(LiveResidualTokenText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out int parsedTokenId) || parsedTokenId < 0)
                {
                    error = "Residual token id must be a non-negative integer when residual strength is non-zero.";
                    return false;
                }
                if (liveSnapshot is { VocabSize: > 0 } vocabulary && parsedTokenId >= vocabulary.VocabSize)
                {
                    error = $"Residual token id {parsedTokenId} is outside the loaded vocabulary.";
                    return false;
                }
                residualTokenId = parsedTokenId;
            }
            string site = string.Equals(SelectedLiveResidualSite, "PostMlp", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(SelectedLiveResidualSite, "Post-MLP", StringComparison.OrdinalIgnoreCase)
                ? "PostMlp"
                : "PostAttention";
            intervention = new LiveReasoningInterventionDto(
                layer,
                attentionScale,
                mlpScale,
                headGates,
                residualStrength,
                site,
                residualTokenId);
            return true;
        }

        private async Task ClearLiveInterventionAsync(CancellationToken cancellationToken)
        {
            if (!HasLiveReasoningSession) return;
            IsLiveReasoningBusy = true;
            try
            {
                LiveReasoningSnapshotDto snapshot = await engineService.ConfigureLiveReasoningInterventionAsync(
                    null, false, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    ApplyLiveSnapshot(snapshot, preserveCandidateSelection: true);
                    LiveInterventionStatus = "Intervention cleared.";
                    StatusMessage = LiveInterventionStatus;
                });
            }
            catch (OperationCanceledException)
            {
                LiveInterventionStatus = "Clearing intervention cancelled.";
                StatusMessage = LiveInterventionStatus;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveInterventionStatus = $"Clearing intervention failed: {ex.Message}";
                    StatusMessage = LiveInterventionStatus;
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private void ResetLiveHeadGates()
        {
            foreach (LiveHeadGateRow row in LiveHeadGateRows)
            {
                row.GateText = "1";
            }
        }

        private async Task BiasSelectedCandidateUpAsync(CancellationToken cancellationToken) =>
            await ApplySelectedCandidateBiasAsync(positive: true, cancellationToken);

        private async Task BiasSelectedCandidateDownAsync(CancellationToken cancellationToken) =>
            await ApplySelectedCandidateBiasAsync(positive: false, cancellationToken);

        private async Task ApplySelectedCandidateBiasAsync(bool positive, CancellationToken cancellationToken)
        {
            LiveReasoningCandidateRow? candidate = SelectedLiveCandidate;
            if (candidate is null)
            {
                LiveTokenControlsStatus = "Select a next-token candidate first.";
                StatusMessage = LiveTokenControlsStatus;
                return;
            }
            if (!TryParseFiniteDouble(LiveTokenBiasDeltaText, out double delta) || delta < 0.0)
            {
                LiveTokenControlsStatus = "Bias delta must be a finite number >= 0.";
                StatusMessage = LiveTokenControlsStatus;
                return;
            }
            Dictionary<int, double> previousBiases = new(liveLogitBiases);
            HashSet<int> previousSuppressed = new(liveSuppressedTokens);
            double signedDelta = positive ? delta : -delta;
            liveLogitBiases.TryGetValue(candidate.TokenId, out double currentBias);
            liveLogitBiases[candidate.TokenId] = currentBias + signedDelta;
            bool succeeded = await PushLiveTokenControlsAsync(
                $"Bias {(positive ? "+" : "-")}{delta:G} on token {candidate.TokenId} ({candidate.DisplayText}).",
                preserveSelection: true,
                cancellationToken);
            if (!succeeded) RestoreTokenControlMaps(previousBiases, previousSuppressed);
        }

        private async Task SuppressSelectedCandidateAsync(CancellationToken cancellationToken)
        {
            LiveReasoningCandidateRow? candidate = SelectedLiveCandidate;
            if (candidate is null)
            {
                LiveTokenControlsStatus = "Select a next-token candidate first.";
                StatusMessage = LiveTokenControlsStatus;
                return;
            }
            Dictionary<int, double> previousBiases = new(liveLogitBiases);
            HashSet<int> previousSuppressed = new(liveSuppressedTokens);
            liveSuppressedTokens.Add(candidate.TokenId);
            liveLogitBiases.Remove(candidate.TokenId);
            bool succeeded = await PushLiveTokenControlsAsync(
                $"Suppressed token {candidate.TokenId} ({candidate.DisplayText}).",
                preserveSelection: true,
                cancellationToken);
            if (!succeeded) RestoreTokenControlMaps(previousBiases, previousSuppressed);
        }

        private async Task ClearLiveTokenControlsAsync(CancellationToken cancellationToken)
        {
            if (!HasLiveReasoningSession) return;
            IsLiveReasoningBusy = true;
            try
            {
                LiveReasoningSnapshotDto snapshot = await engineService.ConfigureLiveReasoningTokenControlsAsync(
                    null, false, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    liveLogitBiases.Clear();
                    liveSuppressedTokens.Clear();
                    ApplyLiveSnapshot(snapshot, preserveCandidateSelection: true);
                    LiveTokenControlsStatus = "Candidate token controls cleared.";
                    StatusMessage = LiveTokenControlsStatus;
                });
            }
            catch (OperationCanceledException)
            {
                LiveTokenControlsStatus = "Clearing candidate controls cancelled.";
                StatusMessage = LiveTokenControlsStatus;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveTokenControlsStatus = $"Clearing candidate controls failed: {ex.Message}";
                    StatusMessage = LiveTokenControlsStatus;
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private async Task ApplyLiveSamplingAsync(CancellationToken cancellationToken)
        {
            if (!HasLiveReasoningSession) return;
            if (!TryParseLiveSampling(out double temperature, out double topP, out int topK))
            {
                return;
            }
            IsLiveReasoningBusy = true;
            try
            {
                LiveReasoningSnapshotDto snapshot = await engineService.ConfigureLiveReasoningSamplingAsync(
                    temperature, topP, topK, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    // The seed is fixed for the session, so the rebuilt distribution keeps the same sample state.
                    ApplyLiveSnapshot(snapshot, preserveCandidateSelection: true);
                    LiveReasoningStatus =
                        $"Sampling updated for the active session: temperature {snapshot.Temperature:G}, top-P {snapshot.TopP:G}, top-K {snapshot.TopK}.";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            catch (OperationCanceledException)
            {
                LiveReasoningStatus = "Applying sampling settings cancelled.";
                StatusMessage = LiveReasoningStatus;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveReasoningStatus = $"Applying sampling settings failed: {ex.Message}";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private async Task SearchLiveCandidatesAsync(CancellationToken cancellationToken)
        {
            if (!HasLiveReasoningSession) return;
            string query = LiveCandidateSearchText.Trim();
            if (query.Length == 0)
            {
                LiveCandidateSearchStatus = "Enter a token id or text to search.";
                return;
            }
            IsLiveReasoningBusy = true;
            try
            {
                IReadOnlyList<LiveTokenCandidateDto> matches = await engineService.SearchLiveReasoningCandidatesAsync(
                    query, 32, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveCandidates.Clear();
                    foreach (LiveTokenCandidateDto candidate in matches)
                    {
                        LiveCandidates.Add(ToLiveCandidateRow(candidate));
                    }
                    SelectedLiveCandidate = LiveCandidates.FirstOrDefault();
                    LiveCandidateSearchStatus = matches.Count == 0
                        ? $"No vocabulary token matches '{query}'."
                        : $"Showing {matches.Count:N0} full-vocabulary match(es) for '{query}'.";
                });
            }
            catch (OperationCanceledException)
            {
                LiveCandidateSearchStatus = "Candidate search cancelled.";
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveCandidateSearchStatus = $"Candidate search failed: {ex.Message}";
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private void ClearLiveCandidateSearch()
        {
            if (liveSnapshot?.Distribution is not { } distribution) return;
            PopulateLiveCandidates(distribution, SelectedLiveCandidate?.TokenId);
            LiveCandidateSearchStatus = "Showing the current step's top-K candidates.";
        }

        private void PopulateLiveCandidates(LiveDistributionDto distribution, int? selectedTokenId)
        {
            LiveCandidates.Clear();
            foreach (LiveTokenCandidateDto candidate in distribution.TopCandidates)
            {
                LiveCandidates.Add(ToLiveCandidateRow(candidate));
            }
            SelectedLiveCandidate = selectedTokenId is int id
                ? LiveCandidates.FirstOrDefault(row => row.TokenId == id)
                : null;
        }

        private static LiveReasoningCandidateRow ToLiveCandidateRow(LiveTokenCandidateDto candidate) =>
            new(candidate.TokenId,
                candidate.Rank,
                candidate.DecodedText,
                candidate.DisplayText,
                candidate.Logit,
                candidate.RawProbability,
                candidate.SamplingProbability,
                candidate.IncludedInSampling);

        private async Task ExportLiveSessionAsync(CancellationToken cancellationToken)
        {
            if (!HasLiveReasoningSession) return;
            string? path = dialogService.SaveFileDialog(
                "Live reasoning session (*.json)|*.json|All files (*.*)|*.*", ".json");
            if (string.IsNullOrWhiteSpace(path)) return;
            IsLiveReasoningBusy = true;
            try
            {
                LiveReasoningSessionExportDto export = await engineService.ExportLiveReasoningSessionAsync(cancellationToken);
                string json = JsonSerializer.Serialize(export, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(path, json, cancellationToken);
                LiveReasoningStatus = $"Saved live session ({export.Branches.Count:N0} branch(es)) to {path}.";
                StatusMessage = LiveReasoningStatus;
            }
            catch (OperationCanceledException)
            {
                LiveReasoningStatus = "Saving the live session cancelled.";
                StatusMessage = LiveReasoningStatus;
            }
            catch (Exception ex)
            {
                LiveReasoningStatus = $"Saving the live session failed: {ex.Message}";
                StatusMessage = LiveReasoningStatus;
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private async Task ReplayLiveSessionAsync(CancellationToken cancellationToken)
        {
            string? path = dialogService.OpenFileDialog(
                "Live reasoning session (*.json)|*.json|All files (*.*)|*.*", ".json");
            if (string.IsNullOrWhiteSpace(path)) return;
            IsLiveReasoningBusy = true;
            try
            {
                string json = await File.ReadAllTextAsync(path, cancellationToken);
                LiveReasoningSessionExportDto? export = JsonSerializer.Deserialize<LiveReasoningSessionExportDto>(
                    json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (export is null || export.SchemaVersion != 1)
                {
                    throw new InvalidDataException("The file is not a live reasoning session (expected schema 1).");
                }
                await dispatcherService.InvokeAsync(() => ApplyLiveReplay(export, path));
            }
            catch (OperationCanceledException)
            {
                LiveReasoningStatus = "Loading the saved session cancelled.";
                StatusMessage = LiveReasoningStatus;
            }
            catch (Exception ex)
            {
                LiveReasoningStatus = $"Loading the saved session failed: {ex.Message}";
                StatusMessage = LiveReasoningStatus;
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private void ApplyLiveReplay(LiveReasoningSessionExportDto export, string path)
        {
            if (engineService.HasActiveLiveReasoningSession || hasLiveReasoningSession)
            {
                LiveReasoningStatus = "Close the active live session before replaying a saved one.";
                StatusMessage = LiveReasoningStatus;
                return;
            }
            liveViewClosed = false;
            liveReplay = export;
            OnPropertyChanged(nameof(IsLiveReplayActive));
            liveSnapshot = null;
            OnPropertyChanged(nameof(LiveSnapshot));
            LiveCandidates.Clear();
            SelectedLiveCandidate = null;
            PopulateLiveBranches(export.Branches);
            SelectedLiveBranch = LiveBranches.FirstOrDefault(branch => branch.Id == export.ActiveBranchId)
                ?? LiveBranches.FirstOrDefault();
            HasLiveReasoningSession = false;
            IsLiveSessionCompleted = false;
            LiveContinuationText = SelectedLiveBranch?.Text ?? string.Empty;
            LiveSessionSummary =
                $"Replay of saved session: {export.Branches.Count:N0} branch(es), seed {export.Seed}, saved {export.ExportedUtc:u}.";
            LiveReasoningStatus = $"Replaying saved session {path} read-only. Start a new live session to continue generating.";
            StatusMessage = LiveReasoningStatus;
            RaiseLiveCommandStates();
        }

        private async Task<bool> PushLiveTokenControlsAsync(
            string actionText,
            bool preserveSelection,
            CancellationToken cancellationToken)
        {
            IsLiveReasoningBusy = true;
            try
            {
                var controls = liveLogitBiases.Count == 0 && liveSuppressedTokens.Count == 0
                    ? null
                    : new LiveReasoningTokenControlsDto(
                        liveLogitBiases.Count == 0 ? null : new Dictionary<int, double>(liveLogitBiases),
                        liveSuppressedTokens.Count == 0 ? null : liveSuppressedTokens.ToArray());
                LiveReasoningSnapshotDto snapshot = await engineService.ConfigureLiveReasoningTokenControlsAsync(
                    controls, LiveTokenControlsPersistent, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    ApplyLiveSnapshot(snapshot, preserveSelection);
                    LiveTokenControlsStatus = snapshot.HasTokenControls
                        ? $"{actionText} {(snapshot.IsTokenControlsPersistent ? "Controls are persistent until cleared." : "Controls apply to the next committed token.")} " +
                          $"{liveLogitBiases.Count} bias(es), {liveSuppressedTokens.Count} suppressed."
                        : "No candidate token controls staged.";
                    StatusMessage = LiveTokenControlsStatus;
                });
                return true;
            }
            catch (OperationCanceledException)
            {
                LiveTokenControlsStatus = "Candidate control update cancelled.";
                StatusMessage = LiveTokenControlsStatus;
                return false;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveTokenControlsStatus = $"Candidate control update failed: {ex.Message}";
                    StatusMessage = LiveTokenControlsStatus;
                });
                return false;
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private void RestoreTokenControlMaps(Dictionary<int, double> biases, HashSet<int> suppressed)
        {
            liveLogitBiases.Clear();
            foreach (KeyValuePair<int, double> pair in biases) liveLogitBiases[pair.Key] = pair.Value;
            liveSuppressedTokens.Clear();
            foreach (int tokenId in suppressed) liveSuppressedTokens.Add(tokenId);
        }

        private async Task PreviewSelectedCandidateAsync(CancellationToken cancellationToken)
        {
            LiveReasoningCandidateRow? candidate = SelectedLiveCandidate;
            if (candidate is null || liveSnapshot is null)
            {
                LiveReasoningStatus = "Select a next-token candidate first.";
                StatusMessage = LiveReasoningStatus;
                return;
            }
            if (HasPreviewBranch)
            {
                LiveReasoningStatus = "Adopt or discard the current preview branch before starting another preview.";
                StatusMessage = LiveReasoningStatus;
                return;
            }
            IsLiveReasoningBusy = true;
            try
            {
                await EnsureLiveTraceLayerAsync(cancellationToken);
                int parentId = liveSnapshot.ActiveBranch.Id;
                LiveReasoningSnapshotDto forkSnapshot = await engineService.ForkLiveReasoningBranchAsync(
                    activate: true, cancellationToken);
                int previewId = forkSnapshot.ActiveBranch.Id;
                try
                {
                    LiveStepResultDto result = await engineService.CommitLiveReasoningTokenAsync(
                        candidate.TokenId, cancellationToken);
                    await dispatcherService.InvokeAsync(() =>
                    {
                        SetPreviewTracking(previewId, parentId);
                        ApplyLiveStepResult(
                            result,
                            $"Previewing {result.ChosenDisplayText} (id {result.ChosenTokenId}) on branch {previewId}.");
                        LiveReasoningStatus =
                            $"Preview branch {previewId} (parent branch {parentId}): {LiveReasoningStatus}";
                        StatusMessage = LiveReasoningStatus;
                    });
                }
                catch
                {
                    try
                    {
                        LiveReasoningSnapshotDto restored = await engineService.ActivateLiveReasoningBranchAsync(
                            parentId, CancellationToken.None);
                        if (restored.Branches.Any(branch => branch.Id == previewId && !branch.IsActive))
                        {
                            restored = await engineService.DiscardLiveReasoningBranchAsync(previewId, CancellationToken.None);
                        }
                        await dispatcherService.InvokeAsync(() => ApplyLiveSnapshot(restored));
                    }
                    catch
                    {
                        // Rollback is best-effort; the original error is reported below.
                    }
                    throw;
                }
            }
            catch (OperationCanceledException)
            {
                LiveReasoningStatus = "Preview cancelled.";
                StatusMessage = LiveReasoningStatus;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveReasoningStatus = $"Preview failed: {ex.Message}";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private void AdoptPreviewBranch()
        {
            if (!HasPreviewBranch) return;
            int adoptedId = previewBranchId!.Value;
            SetPreviewTracking(null, null);
            LiveReasoningStatus = $"Adopted preview branch {adoptedId}. Other live branches remain selectable.";
            StatusMessage = LiveReasoningStatus;
            if (liveSnapshot is not null)
            {
                RebuildLiveReasoningProjection(liveSnapshot);
                ApplyFilters();
            }
            RaiseLiveCommandStates();
        }

        private async Task DiscardPreviewBranchAsync(CancellationToken cancellationToken)
        {
            if (!HasPreviewBranch || liveSnapshot is null) return;
            int previewId = previewBranchId!.Value;
            int? parentId = previewParentBranchId;
            IsLiveReasoningBusy = true;
            try
            {
                LiveReasoningSnapshotDto snapshot = liveSnapshot;
                bool parentAvailable = parentId is int pid && snapshot.Branches.Any(branch => branch.Id == pid);
                if (parentAvailable)
                {
                    snapshot = await engineService.ActivateLiveReasoningBranchAsync(parentId!.Value, cancellationToken);
                }
                bool previewIsActive = snapshot.Branches.Any(branch => branch.Id == previewId && branch.IsActive);
                if (!previewIsActive && snapshot.Branches.Any(branch => branch.Id == previewId))
                {
                    snapshot = await engineService.DiscardLiveReasoningBranchAsync(previewId, cancellationToken);
                }
                await dispatcherService.InvokeAsync(() =>
                {
                    SetPreviewTracking(null, null);
                    ApplyLiveSnapshot(snapshot);
                    int activeId = snapshot.ActiveBranch.Id;
                    LiveReasoningStatus = parentAvailable
                        ? $"Discarded preview branch {previewId}; returned to branch {activeId}."
                        : $"Parent branch is gone; preview branch {previewId} remains active and is no longer marked as a preview.";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            catch (OperationCanceledException)
            {
                LiveReasoningStatus = "Discarding preview cancelled.";
                StatusMessage = LiveReasoningStatus;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveReasoningStatus = $"Discarding preview failed: {ex.Message}";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private async Task ForkActiveBranchAsync(CancellationToken cancellationToken)
        {
            if (!HasLiveReasoningSession) return;
            IsLiveReasoningBusy = true;
            try
            {
                await EnsureLiveTraceLayerAsync(cancellationToken);
                int parentId = liveSnapshot?.ActiveBranch.Id ?? -1;
                LiveReasoningSnapshotDto snapshot = await engineService.ForkLiveReasoningBranchAsync(
                    activate: true, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    SetPreviewTracking(null, null);
                    ApplyLiveSnapshot(snapshot);
                    LiveReasoningStatus =
                        $"Forked branch {parentId} into new active branch {snapshot.ActiveBranch.Id}.";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            catch (OperationCanceledException)
            {
                LiveReasoningStatus = "Fork cancelled.";
                StatusMessage = LiveReasoningStatus;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveReasoningStatus = $"Fork failed: {ex.Message}";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private async Task ActivateSelectedLiveBranchAsync(CancellationToken cancellationToken)
        {
            LiveReasoningBranchItem? branch = SelectedLiveBranch;
            if (branch is null || branch.IsActive) return;
            IsLiveReasoningBusy = true;
            try
            {
                await EnsureLiveTraceLayerAsync(cancellationToken);
                LiveReasoningSnapshotDto snapshot = await engineService.ActivateLiveReasoningBranchAsync(
                    branch.Id, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    if (previewBranchId != branch.Id) SetPreviewTracking(null, null);
                    ApplyLiveSnapshot(snapshot);
                    LiveReasoningStatus = $"Activated live branch {snapshot.ActiveBranch.Id}.";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            catch (OperationCanceledException)
            {
                LiveReasoningStatus = "Branch activation cancelled.";
                StatusMessage = LiveReasoningStatus;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveReasoningStatus = $"Activating branch failed: {ex.Message}";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private async Task DiscardSelectedLiveBranchAsync(CancellationToken cancellationToken)
        {
            LiveReasoningBranchItem? branch = SelectedLiveBranch;
            if (branch is null || branch.IsActive) return;
            IsLiveReasoningBusy = true;
            try
            {
                LiveReasoningSnapshotDto snapshot = await engineService.DiscardLiveReasoningBranchAsync(
                    branch.Id, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    ApplyLiveSnapshot(snapshot);
                    LiveReasoningStatus =
                        $"Discarded live branch {branch.Id}. Active branch is {snapshot.ActiveBranch.Id}.";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            catch (OperationCanceledException)
            {
                LiveReasoningStatus = "Discarding branch cancelled.";
                StatusMessage = LiveReasoningStatus;
            }
            catch (Exception ex)
            {
                await dispatcherService.InvokeAsync(() =>
                {
                    LiveReasoningStatus = $"Discarding branch failed: {ex.Message}";
                    StatusMessage = LiveReasoningStatus;
                });
            }
            finally
            {
                IsLiveReasoningBusy = false;
            }
        }

        private void SetPreviewTracking(int? previewId, int? parentId)
        {
            previewBranchId = previewId;
            previewParentBranchId = parentId;
            OnPropertyChanged(nameof(HasPreviewBranch));
            OnPropertyChanged(nameof(PreviewBranchId));
            OnPropertyChanged(nameof(PreviewParentBranchId));
            LivePreviewSummary = previewId is int pid
                ? $"Preview branch {pid} (parent branch {parentId}) is active. Adopt to keep it or discard to return to branch {parentId}."
                : "No unadopted preview branch.";
            RaiseLiveCommandStates();
        }

        private void RebuildLiveReasoningProjection(LiveReasoningSnapshotDto snapshot)
        {
            liveNodes.Clear();
            liveLinks.Clear();
            LiveReasoningBranchDto branch = snapshot.ActiveBranch;
            int branchId = branch.Id;
            int historyCount = branch.GeneratedTokens.Count;
            bool isPreviewActive = previewBranchId == branchId;
            const double HistorySpacing = 2.4;
            Guid? currentId = null;
            string currentLabel = string.Empty;
            for (int index = 0; index < historyCount; index++)
            {
                LiveTokenPieceDto piece = branch.GeneratedTokens[index];
                bool isCurrent = index == historyCount - 1;
                double x = -(historyCount - 1 - index) * HistorySpacing;
                double y = index % 2 == 0 ? 0.0 : 0.35 * ((index % 3) - 1);
                Guid nodeId = VirtualId($"live:{branchId}:history:{index}:{piece.TokenId}");
                string summary = isCurrent
                    ? $"{(isPreviewActive ? "Preview branch" : "Active branch")} {branchId} | current token | id {piece.TokenId} | decoded '{EscapeForSummary(piece.DecodedText)}' | continuation position {index + 1} | {historyCount} generated token(s)."
                    : $"Branch {branchId} | committed token {index + 1} | id {piece.TokenId} | decoded '{EscapeForSummary(piece.DecodedText)}' | {historyCount} generated token(s).";
                byte currentRed = isPreviewActive ? (byte)90 : (byte)255;
                byte currentGreen = isPreviewActive ? (byte)220 : (byte)210;
                byte currentBlue = isPreviewActive ? (byte)255 : (byte)90;
                byte historyRed = isPreviewActive ? (byte)95 : (byte)130;
                byte historyGreen = isPreviewActive ? (byte)170 : (byte)160;
                byte historyBlue = isPreviewActive ? (byte)195 : (byte)215;
                liveNodes.Add(CreateLiveTokenNode(
                    nodeId,
                    piece.DisplayText,
                    isCurrent ? "LiveCurrentToken" : "LiveHistoryToken",
                    x,
                    y,
                    0.0,
                    isCurrent ? 2.4 : 1.25,
                    isCurrent ? currentRed : historyRed,
                    isCurrent ? currentGreen : historyGreen,
                    isCurrent ? currentBlue : historyBlue,
                    isCurrent ? 1.0 : 0.45,
                    summary,
                    piece.TokenId));
                if (index > 0)
                {
                    LiveTokenPieceDto previous = branch.GeneratedTokens[index - 1];
                    Guid previousId = VirtualId($"live:{branchId}:history:{index - 1}:{previous.TokenId}");
                    liveLinks.Add(CreateLiveLink(
                        previousId,
                        nodeId,
                        "LiveHistory",
                        1.0,
                        $"live-link:{branchId}:history:{index}",
                        previous.DisplayText,
                        piece.DisplayText,
                        "committed"));
                }
                if (isCurrent)
                {
                    currentId = nodeId;
                    currentLabel = piece.DisplayText;
                }
            }

            if (currentId is null)
            {
                LiveTokenPieceDto? promptTail = snapshot.PromptTailToken;
                Guid promptNodeId = VirtualId($"live:{branchId}:prompt:{promptTail?.TokenId ?? -1}");
                string label = promptTail is not null ? $"prompt {promptTail.DisplayText}" : "prompt";
                string summary = promptTail is not null
                    ? $"Branch {branchId} prompt anchor | last prompt token id {promptTail.TokenId} | decoded '{EscapeForSummary(promptTail.DecodedText)}' | {snapshot.PromptTokenCount:N0} prompt token(s)."
                    : $"Branch {branchId} prompt anchor | {snapshot.PromptTokenCount:N0} prompt token(s).";
                liveNodes.Add(CreateLiveTokenNode(
                    promptNodeId,
                    label,
                    "LivePromptToken",
                    0.0,
                    0.0,
                    0.0,
                    2.0,
                    170,
                    185,
                    220,
                    0.55,
                    summary,
                    promptTail?.TokenId));
                currentId = promptNodeId;
                currentLabel = label;
            }

            LiveDistributionDto? distribution = snapshot.Distribution;
            if (distribution is not null)
            {
                IReadOnlyList<LiveTokenCandidateDto> candidates = distribution.TopCandidates;
                double maxProbability = candidates.Count == 0 ? 0.0 : candidates.Max(candidate => candidate.SamplingProbability);
                if (maxProbability <= 0.0) maxProbability = 1.0;
                int count = candidates.Count;
                double ringRadius = 3.0 + 0.35 * Math.Min(4, Math.Max(0, count - 4));
                for (int index = 0; index < count; index++)
                {
                    LiveTokenCandidateDto candidate = candidates[index];
                    double normalized = Math.Clamp(candidate.SamplingProbability / maxProbability, 0.0, 1.0);
                    double angle = count == 1 ? 0.0 : (2.0 * Math.PI * index) / count;
                    double x = 3.8 + 0.35 * Math.Cos(angle * 2.0);
                    double y = Math.Sin(angle) * ringRadius;
                    double z = Math.Cos(angle) * ringRadius;
                    Guid candidateId = VirtualId(
                        $"live:{branchId}:{branch.GeneratedTokens.Count}:candidate:{candidate.Rank}:{candidate.TokenId}");
                    byte red = (byte)Math.Clamp(70 + (int)(100.0 * (1.0 - normalized)), 0, 255);
                    byte green = (byte)Math.Clamp(150 + (int)(105.0 * normalized), 0, 255);
                    byte blue = (byte)Math.Clamp(230 - (int)(50.0 * normalized), 0, 255);
                    string summary =
                        $"Next-token candidate rank {candidate.Rank + 1} | branch {branchId} step {branch.GeneratedTokens.Count} | token id {candidate.TokenId} | decoded '{EscapeForSummary(candidate.DecodedText)}' | " +
                        $"logit {candidate.Logit:F4} | raw p {candidate.RawProbability:P3} | sampling p {candidate.SamplingProbability:P3}" +
                        (candidate.IncludedInSampling ? " | inside top-p" : " | outside top-p");
                    liveNodes.Add(CreateLiveTokenNode(
                        candidateId,
                        candidate.DisplayText,
                        "LiveNextToken",
                        x,
                        y,
                        z,
                        0.75 + 2.0 * normalized,
                        red,
                        green,
                        blue,
                        candidate.SamplingProbability,
                        summary,
                        candidate.TokenId));
                    liveLinks.Add(CreateLiveLink(
                        currentId.Value,
                        candidateId,
                        "LiveNextToken",
                        Math.Clamp(candidate.SamplingProbability, 0.0, 1.0),
                        $"live-link:{branchId}:{branch.GeneratedTokens.Count}:candidate:{candidate.Rank}:{candidate.TokenId}",
                        currentLabel,
                        candidate.DisplayText,
                        $"p={candidate.SamplingProbability:P2}"));
                }
                if (distribution.TailSamplingProbability > 1e-6)
                {
                    Guid tailId = VirtualId($"live:{branchId}:{branch.GeneratedTokens.Count}:tail");
                    string tailLabel = $"tail {distribution.TailSamplingProbability:P1}";
                    string summary =
                        $"Remaining sampling mass across {Math.Max(0, distribution.VocabSize - candidates.Count):N0} tokens outside the top-{candidates.Count:N0} | " +
                        $"tail sampling p {distribution.TailSamplingProbability:P3}.";
                    liveNodes.Add(CreateLiveTokenNode(
                        tailId,
                        tailLabel,
                        "LiveTailMass",
                        6.2,
                        0.0,
                        0.0,
                        0.8 + 1.5 * distribution.TailSamplingProbability,
                        120,
                        125,
                        140,
                        distribution.TailSamplingProbability,
                        summary,
                        null));
                    liveLinks.Add(CreateLiveLink(
                        currentId.Value,
                        tailId,
                        "LiveTailMass",
                        Math.Clamp(distribution.TailSamplingProbability, 0.0, 1.0),
                        $"live-link:{branchId}:{branch.GeneratedTokens.Count}:tail",
                        currentLabel,
                        tailLabel,
                        $"tail={distribution.TailSamplingProbability:P2}"));
                }
            }
            int lane = 1;
            foreach (LiveReasoningBranchDto inactive in snapshot.Branches
                         .Where(candidateBranch => !candidateBranch.IsActive)
                         .OrderBy(candidateBranch => candidateBranch.Id)
                         .Take(MaximumLiveBranchLanes))
            {
                RenderInactiveLiveBranchLane(inactive, lane);
                lane++;
            }
        }

        private void RenderInactiveLiveBranchLane(LiveReasoningBranchDto branch, int lane)
        {
            int branchId = branch.Id;
            int historyCount = branch.GeneratedTokens.Count;
            double laneZ = -4.5 * lane;
            byte red = (byte)Math.Clamp(115 + lane * 15, 0, 255);
            byte green = (byte)Math.Clamp(135 + lane * 10, 0, 255);
            byte blue = 205;
            string laneTag = branch.ParentBranchId is int parentId ? $"fork of branch {parentId}" : "root";
            if (historyCount == 0)
            {
                Guid promptId = VirtualId($"live-lane:{branchId}:prompt");
                liveNodes.Add(CreateLiveTokenNode(
                    promptId,
                    $"branch {branchId} prompt",
                    "LiveBranchPromptToken",
                    0.0,
                    0.0,
                    laneZ,
                    1.3,
                    red,
                    green,
                    blue,
                    0.25,
                    $"Inactive branch {branchId} ({laneTag}) prompt anchor | {historyCount} generated token(s).",
                    null));
                return;
            }
            for (int index = 0; index < historyCount; index++)
            {
                LiveTokenPieceDto piece = branch.GeneratedTokens[index];
                double x = -(historyCount - 1 - index) * 2.4;
                double y = index % 2 == 0 ? 0.0 : 0.2 * ((index % 3) - 1);
                Guid nodeId = VirtualId($"live-lane:{branchId}:history:{index}:{piece.TokenId}");
                string summary =
                    $"Inactive branch {branchId} ({laneTag}) | token {index + 1} | id {piece.TokenId} | decoded '{EscapeForSummary(piece.DecodedText)}' | {historyCount} generated token(s).";
                liveNodes.Add(CreateLiveTokenNode(
                    nodeId,
                    piece.DisplayText,
                    "LiveBranchToken",
                    x,
                    y,
                    laneZ,
                    1.0,
                    red,
                    green,
                    blue,
                    0.35,
                    summary,
                    piece.TokenId));
                if (index > 0)
                {
                    LiveTokenPieceDto previous = branch.GeneratedTokens[index - 1];
                    Guid previousId = VirtualId($"live-lane:{branchId}:history:{index - 1}:{previous.TokenId}");
                    liveLinks.Add(CreateLiveLink(
                        previousId,
                        nodeId,
                        "LiveBranchHistory",
                        1.0,
                        $"live-lane-link:{branchId}:history:{index}",
                        previous.DisplayText,
                        piece.DisplayText,
                        $"branch {branchId}"));
                }
            }
        }

        private static VisualizerNodeDto CreateLiveTokenNode(
            Guid id,
            string label,
            string targetKind,
            double x,
            double y,
            double z,
            double size,
            byte red,
            byte green,
            byte blue,
            double weight,
            string summary,
            int? modelTokenId) =>
            new VisualizerNodeDto(
                id,
                label,
                targetKind,
                x,
                y,
                z,
                size,
                1.0,
                red,
                green,
                blue,
                TargetId: Guid.Empty,
                IsTrusted: true,
                Class: "LiveReasoning",
                Weight: Math.Clamp(weight, 0.0, 1.0),
                Summary: summary,
                LayoutBucketKey: "LiveReasoning",
                PartOfSpeech: "LiveToken",
                IsVirtual: true,
                ModelTokenId: modelTokenId);

        private static VisualizerLinkDto CreateLiveLink(
            Guid sourceId,
            Guid targetId,
            string relationType,
            double confidence,
            string key,
            string sourceLabel,
            string targetLabel,
            string? label) =>
            new VisualizerLinkDto(
                sourceId,
                targetId,
                relationType,
                confidence,
                VirtualId(key),
                sourceLabel,
                targetLabel,
                label,
                "LiveReasoning",
                "LiveStepSession",
                IsVisualOnly: true);

        private static string EscapeForSummary(string text)
        {
            if (string.IsNullOrEmpty(text)) return "<empty>";
            var builder = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                switch (c)
                {
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (char.IsControl(c)) builder.Append('?');
                        else builder.Append(c);
                        break;
                }
            }
            return builder.ToString();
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
            MinWeightThreshold = 0.0;
            InvertMouseX = true;
            InvertMouseY = false;
            LabelMode = "Focused";
            ShowLabels = true;
            ShowLayoutOverlay = false;
            ShowStagedContainmentLinks = false;
            ViewMode = StandardViewMode;
        }
    }
}
