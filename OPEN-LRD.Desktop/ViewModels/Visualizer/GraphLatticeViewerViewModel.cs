using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;
using OPEN_LRD.PhysicsSim;
using OPEN_LRD.PhysicsSim.Output;

namespace OPEN_LRD.Desktop.ViewModels.Visualizer
{
    /// <summary>One toggleable internal vector component in the graph-lattice viewer solo/mute filter.</summary>
    public sealed class GraphLatticeComponentOption : ObservableObject
    {
        private readonly Action changed;
        private bool isEnabled = true;

        internal GraphLatticeComponentOption(int index, Action changed)
        {
            Index = index;
            this.changed = changed ?? throw new ArgumentNullException(nameof(changed));
        }

        /// <summary>Zero-based internal vector component index.</summary>
        public int Index { get; }

        /// <summary>Short display label for the component.</summary>
        public string Label => "C" + Index.ToString(CultureInfo.InvariantCulture);

        /// <summary>True when this component participates in the rendered saturation, color, and flux filters.</summary>
        public bool IsEnabled
        {
            get => isEnabled;
            set
            {
                if (SetProperty(ref isEnabled, value)) changed();
            }
        }

        internal void SetEnabledSilently(bool value)
        {
            if (isEnabled == value) return;
            isEnabled = value;
            OnPropertyChanged(nameof(IsEnabled));
        }
    }

    /// <summary>
    /// ViewModel for the decoupled Graph Lattice snapshot viewer. Supports replay-file loading, scrubbing,
    /// play/pause, single-step playback, fixed/projected routing-cost embedding modes, S_min thresholding,
    /// top-flux edge selection, dimensional solo/mute component filters, a 2D XY slice view, bounded active-node
    /// budget, and node-probe details. It never mutates the physics solver.
    /// </summary>
    public class GraphLatticeViewerViewModel : ObservableObject, IDisposable
    {
        private readonly IDialogService dialogService;
        private readonly List<GraphLatticeSnapshot> snapshots = new List<GraphLatticeSnapshot>();
        private int currentIndex = -1;
        private double scrubPosition;
        private GraphLatticeSnapshot? currentSnapshot;
        private GraphLatticeCostEmbedding? embedding;
        private string selectedEmbeddingMode = "Fixed projection";
        private double minSaturation = 0.05;
        private double topFluxFraction = 0.05;
        private bool isPlaying;
        private double framesPerSecond = 10.0;
        private int selectedNodeIndex = -1;
        private string selectedNodeDetails = "Open a replay file, then click a node to inspect its vector and incident edges.";
        private string statusMessage = "No replay loaded. Open a graphlattice <run>.snapshots.bin file.";
        private string frameStatusText = "Frame 0 / 0";
        private string emergenceStatusText = string.Empty;
        private string emergenceClassification = string.Empty;
        private readonly List<(long Step, double OrderParameter, int ClusterCount, double FrontSpeed)> emergenceFrames =
            new List<(long, double, int, double)>();
        private readonly ObservableCollection<GraphLatticeComponentOption> componentFilters =
            new ObservableCollection<GraphLatticeComponentOption>();
        private ulong componentMask = ulong.MaxValue;
        private bool isSliceView2D;
        private int activeNodeBudget = 4000;

        /// <summary>Creates the viewer view model.</summary>
        /// <param name="dialogService">Dialog service used to choose replay files and report load errors.</param>
        public GraphLatticeViewerViewModel(IDialogService dialogService)
        {
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            EmbeddingModeOptions = new[] { "Fixed projection", "Routing-cost springs" };
            OpenReplayCommand = new RelayCommand(OpenReplay);
            PlayPauseCommand = new RelayCommand(
                () =>
                {
                    if (!HasSnapshots) return;
                    IsPlaying = !IsPlaying;
                    StatusMessage = IsPlaying ? "Playing replay." : "Paused.";
                },
                () => HasSnapshots);
            StepForwardCommand = new RelayCommand(() => StepFrame(1), () => HasSnapshots);
            StepBackwardCommand = new RelayCommand(() => StepFrame(-1), () => HasSnapshots);
            FirstFrameCommand = new RelayCommand(() => SetSnapshotIndex(0), () => HasSnapshots);
            LastFrameCommand = new RelayCommand(() => SetSnapshotIndex(snapshots.Count - 1), () => HasSnapshots);
            ResetEmbeddingCommand = new RelayCommand(ResetEmbedding, () => HasSnapshots);
            SelectNodeCommand = new RelayCommand<int>(SelectNode);
            SoloComponentCommand = new RelayCommand<int>(SoloComponent);
            ShowAllComponentsCommand = new RelayCommand(ShowAllComponents);
        }

        /// <summary>Available 3D projection embedding modes.</summary>
        public IReadOnlyList<string> EmbeddingModeOptions { get; }

        /// <summary>Selected embedding mode. Switching modes rebuilds the projection from the current snapshot.</summary>
        public string SelectedEmbeddingMode
        {
            get => selectedEmbeddingMode;
            set
            {
                if (value is null || !((IList<string>)EmbeddingModeOptions).Contains(value)) return;
                if (!SetProperty(ref selectedEmbeddingMode, value)) return;
                if (currentSnapshot is not null)
                {
                    RebuildEmbedding();
                    StatusMessage = "Embedding mode: " + selectedEmbeddingMode + ".";
                }
            }
        }

        /// <summary>Current replay snapshot, or null before a replay is loaded.</summary>
        public GraphLatticeSnapshot? CurrentSnapshot
        {
            get => currentSnapshot;
            private set => SetProperty(ref currentSnapshot, value);
        }

        /// <summary>Current visualization embedding for <see cref="CurrentSnapshot"/>.</summary>
        public GraphLatticeCostEmbedding? Embedding
        {
            get => embedding;
            private set => SetProperty(ref embedding, value);
        }

        /// <summary>Number of loaded replay snapshots.</summary>
        public int SnapshotCount => snapshots.Count;

        /// <summary>True when at least one replay snapshot is loaded.</summary>
        public bool HasSnapshots => snapshots.Count > 0;

        /// <summary>Highest valid snapshot index (zero when empty).</summary>
        public int MaxIndex => snapshots.Count > 0 ? snapshots.Count - 1 : 0;

        /// <summary>Current snapshot index, or -1 before a replay is loaded.</summary>
        public int CurrentIndex
        {
            get => currentIndex;
            set => SetSnapshotIndex(value);
        }

        /// <summary>Two-way scrubbing position bound to a frame slider.</summary>
        public double ScrubPosition
        {
            get => scrubPosition;
            set
            {
                if (snapshots.Count == 0) return;
                int index = (int)Math.Round(value, MidpointRounding.AwayFromZero);
                SetSnapshotIndex(index);
            }
        }

        /// <summary>True while replay playback is running.</summary>
        public bool IsPlaying
        {
            get => isPlaying;
            private set
            {
                if (SetProperty(ref isPlaying, value)) OnPropertyChanged(nameof(PlayPauseLabel));
            }
        }

        /// <summary>Play/Pause button label.</summary>
        public string PlayPauseLabel => IsPlaying ? "Pause" : "Play";

        /// <summary>Replay playback rate in frames per second, clamped to [1, 60].</summary>
        public double FramesPerSecond
        {
            get => framesPerSecond;
            set
            {
                double clamped = Math.Clamp(value, 1.0, 60.0);
                SetProperty(ref framesPerSecond, clamped);
            }
        }

        /// <summary>Live minimum-saturation threshold S_min for culling vacuum nodes, clamped to [0, 1].</summary>
        public double MinSaturation
        {
            get => minSaturation;
            set => SetProperty(ref minSaturation, Math.Clamp(value, 0.0, 1.0));
        }

        /// <summary>Fraction of highest-flux edges rendered (default 0.05 = top 5%), clamped to [0, 1].</summary>
        public double TopFluxFraction
        {
            get => topFluxFraction;
            set => SetProperty(ref topFluxFraction, Math.Clamp(value, 0.0, 1.0));
        }

        /// <summary>Selected node index for probing, or -1 when none is selected.</summary>
        public int SelectedNodeIndex
        {
            get => selectedNodeIndex;
            private set => SetProperty(ref selectedNodeIndex, value);
        }

        /// <summary>Text details for the selected node probe.</summary>
        public string SelectedNodeDetails
        {
            get => selectedNodeDetails;
            private set => SetProperty(ref selectedNodeDetails, value);
        }

        /// <summary>Human-readable status/error message.</summary>
        public string StatusMessage
        {
            get => statusMessage;
            private set => SetProperty(ref statusMessage, value);
        }

        /// <summary>Current frame/tick summary text.</summary>
        public string FrameStatusText
        {
            get => frameStatusText;
            private set => SetProperty(ref frameStatusText, value);
        }

        /// <summary>
        /// Conservative emergence classification loaded from the sibling <c>&lt;run&gt;.meta.json</c> sidecar
        /// ("none", "stable-structure", "traveling-front", "cyclic", or "mixed"); empty when no sidecar exists.
        /// </summary>
        public string EmergenceClassification
        {
            get => emergenceClassification;
            private set => SetProperty(ref emergenceClassification, value);
        }

        /// <summary>
        /// Per-frame emergence readout for the current snapshot (classification, cluster count, order parameter,
        /// front speed) loaded from the sibling <c>&lt;run&gt;.emergence.csv</c> trace; empty when none exists.
        /// </summary>
        public string EmergenceStatusText
        {
            get => emergenceStatusText;
            private set => SetProperty(ref emergenceStatusText, value);
        }

        /// <summary>Command to pick and load a snapshot replay file.</summary>
        public RelayCommand OpenReplayCommand { get; }

        /// <summary>Command to toggle replay playback.</summary>
        public RelayCommand PlayPauseCommand { get; }

        /// <summary>Command to advance one replay frame.</summary>
        public RelayCommand StepForwardCommand { get; }

        /// <summary>Command to step back one replay frame.</summary>
        public RelayCommand StepBackwardCommand { get; }

        /// <summary>Command to jump to the first replay frame.</summary>
        public RelayCommand FirstFrameCommand { get; }

        /// <summary>Command to jump to the last replay frame.</summary>
        public RelayCommand LastFrameCommand { get; }

        /// <summary>Command to rebuild the current embedding.</summary>
        public RelayCommand ResetEmbeddingCommand { get; }

        /// <summary>Command invoked with a node index to probe a node.</summary>
        public RelayCommand<int> SelectNodeCommand { get; }

        /// <summary>Toggleable internal component options for the dimensional solo/mute filter.</summary>
        public ObservableCollection<GraphLatticeComponentOption> ComponentFilters => componentFilters;

        /// <summary>Enabled component bitmask (bit 0 = component 0) after solo/mute toggles.</summary>
        public ulong ComponentMask
        {
            get => componentMask;
            private set => SetProperty(ref componentMask, value);
        }

        /// <summary>
        /// True to render an orthographic 2D slice over the projected embedding's XY plane without 3D occlusion;
        /// false for the orbiting 3D perspective view.
        /// </summary>
        public bool IsSliceView2D
        {
            get => isSliceView2D;
            set => SetProperty(ref isSliceView2D, value);
        }

        /// <summary>Bounded active-node rendering budget, clamped to [1, 100000].</summary>
        public int ActiveNodeBudget
        {
            get => activeNodeBudget;
            set => SetProperty(ref activeNodeBudget, Math.Clamp(value, 1, 100_000));
        }

        /// <summary>Command invoked with a component index to show only that component.</summary>
        public RelayCommand<int> SoloComponentCommand { get; }

        /// <summary>Command to enable all internal components.</summary>
        public RelayCommand ShowAllComponentsCommand { get; }

        /// <summary>Loads a replay file and selects its first snapshot.</summary>
        /// <param name="path">Path to a <c>.snapshots.bin</c> file.</param>
        /// <returns>True on success; false after reporting an error to the dialog service.</returns>
        public bool TryLoadReplay(string path)
        {
            if (path is null) throw new ArgumentNullException(nameof(path));
            try
            {
                List<GraphLatticeSnapshot> loaded = GraphLatticeSnapshotFile.ReadAll(path);
                if (loaded.Count == 0) throw new InvalidDataException("Replay file contains no snapshots.");
                snapshots.Clear();
                snapshots.AddRange(loaded);
                IsPlaying = false;
                SelectedNodeIndex = -1;
                SelectedNodeDetails = "Open a replay file, then click a node to inspect its vector and incident edges.";
                currentIndex = -1;
                scrubPosition = 0.0;
                embedding = null;
                ResetComponentFilters(loaded[0].Dimension);
                OnPropertyChanged(nameof(SnapshotCount));
                OnPropertyChanged(nameof(HasSnapshots));
                OnPropertyChanged(nameof(MaxIndex));
                RaiseFrameCommands();
                LoadEmergenceSidecars(path);
                SetSnapshotIndex(0);
                StatusMessage = $"Loaded {snapshots.Count} snapshot(s) from {Path.GetFileName(path)}.";
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                StatusMessage = "Replay load failed: " + ex.Message;
                dialogService.ShowError("Could not open graph-lattice replay: " + ex.Message, "Replay Error");
                return false;
            }
        }

        /// <summary>Advances playback by one frame when playing, wrapping at the end.</summary>
        public void AdvancePlaybackFrame()
        {
            if (!IsPlaying || snapshots.Count == 0) return;
            int next = currentIndex + 1;
            if (next >= snapshots.Count) next = 0;
            SetSnapshotIndex(next);
        }

        /// <summary>Selects a node for probing, or -1 to clear the selection.</summary>
        /// <param name="nodeIndex">Node index.</param>
        public void SelectNode(int nodeIndex)
        {
            if (currentSnapshot is null || nodeIndex < 0 || nodeIndex >= currentSnapshot.NodeCount)
            {
                SelectedNodeIndex = -1;
                SelectedNodeDetails = "No node selected.";
                return;
            }
            SelectedNodeIndex = nodeIndex;
            SelectedNodeDetails = BuildNodeProbeText(currentSnapshot, nodeIndex);
        }

        /// <summary>Stops playback and releases viewer state.</summary>
        public void Dispose()
        {
            IsPlaying = false;
        }

        private void ResetComponentFilters(int dimension)
        {
            componentFilters.Clear();
            int count = Math.Min(dimension, 64);
            for (int i = 0; i < count; i++)
                componentFilters.Add(new GraphLatticeComponentOption(i, UpdateComponentMask));
            if (count >= 64) ComponentMask = ulong.MaxValue;
            else ComponentMask = count == 0 ? 0UL : (1UL << count) - 1UL;
        }

        private void UpdateComponentMask()
        {
            ulong mask = 0;
            foreach (GraphLatticeComponentOption option in componentFilters)
            {
                if (option.IsEnabled && option.Index >= 0 && option.Index < 64) mask |= 1UL << option.Index;
            }
            ComponentMask = mask;
        }

        private void SoloComponent(int componentIndex)
        {
            foreach (GraphLatticeComponentOption option in componentFilters)
                option.SetEnabledSilently(option.Index == componentIndex);
            UpdateComponentMask();
            StatusMessage = "Solo component C" + componentIndex.ToString(CultureInfo.InvariantCulture) + ".";
        }

        private void ShowAllComponents()
        {
            foreach (GraphLatticeComponentOption option in componentFilters) option.SetEnabledSilently(true);
            UpdateComponentMask();
            StatusMessage = "All components enabled.";
        }

        private void OpenReplay()
        {
            string? path = dialogService.OpenFileDialog(
                "Graph lattice snapshots (*.snapshots.bin)|*.snapshots.bin|All files (*.*)|*.*", ".bin");
            if (!string.IsNullOrWhiteSpace(path)) TryLoadReplay(path);
        }

        private void LoadEmergenceSidecars(string snapshotPath)
        {
            emergenceFrames.Clear();
            EmergenceClassification = string.Empty;
            EmergenceStatusText = string.Empty;
            if (!snapshotPath.EndsWith(".snapshots.bin", StringComparison.OrdinalIgnoreCase)) return;
            string runBase = snapshotPath.Substring(0, snapshotPath.Length - ".snapshots.bin".Length);
            try
            {
                string metaPath = runBase + ".meta.json";
                if (File.Exists(metaPath))
                {
                    using JsonDocument meta = JsonDocument.Parse(File.ReadAllText(metaPath));
                    if (meta.RootElement.TryGetProperty("emergence", out JsonElement emergence) &&
                        emergence.TryGetProperty("classification", out JsonElement classification) &&
                        classification.ValueKind == JsonValueKind.String)
                        EmergenceClassification = classification.GetString() ?? string.Empty;
                }
                string tracePath = runBase + ".emergence.csv";
                if (File.Exists(tracePath))
                {
                    SimResultTable table = SimResultFile.ReadCsv(tracePath);
                    int stepColumn = ColumnIndex(table, "step");
                    int orderColumn = ColumnIndex(table, "orderParameter");
                    int clusterColumn = ColumnIndex(table, "clusterCount");
                    int frontColumn = ColumnIndex(table, "frontSpeed");
                    if (stepColumn >= 0 && orderColumn >= 0 && clusterColumn >= 0 && frontColumn >= 0)
                    {
                        foreach (double[] row in table.Rows)
                        {
                            emergenceFrames.Add(((long)row[stepColumn], row[orderColumn],
                                (int)row[clusterColumn], row[frontColumn]));
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                emergenceFrames.Clear();
                EmergenceClassification = string.Empty;
                EmergenceStatusText = "Emergence sidecar unreadable: " + ex.Message;
            }
        }

        private static int ColumnIndex(SimResultTable table, string name)
        {
            for (int i = 0; i < table.Columns.Count; i++)
                if (string.Equals(table.Columns[i], name, StringComparison.Ordinal)) return i;
            return -1;
        }

        private string BuildEmergenceStatusText(long tick)
        {
            if (emergenceFrames.Count == 0) return string.Empty;
            (long Step, double OrderParameter, int ClusterCount, double FrontSpeed) frame = emergenceFrames[0];
            foreach ((long Step, double OrderParameter, int ClusterCount, double FrontSpeed) row in emergenceFrames)
            {
                if (row.Step <= tick) frame = row;
                else break;
            }
            return string.Format(CultureInfo.InvariantCulture,
                "emergence: {0} | clusters {1} | order {2:F3} | front {3:F3}",
                string.IsNullOrEmpty(emergenceClassification) ? "unknown" : emergenceClassification,
                frame.ClusterCount, frame.OrderParameter, frame.FrontSpeed);
        }

        private void StepFrame(int delta)
        {
            if (snapshots.Count == 0) return;
            IsPlaying = false;
            SetSnapshotIndex(currentIndex + delta);
        }

        private void SetSnapshotIndex(int index)
        {
            if (snapshots.Count == 0) return;
            int clamped = Math.Clamp(index, 0, snapshots.Count - 1);
            currentIndex = clamped;
            GraphLatticeSnapshot snapshot = snapshots[clamped];
            GraphLatticeEmbeddingMode mode = ParseEmbeddingMode(selectedEmbeddingMode);
            if (embedding is null || embedding.Mode != mode || !embedding.MatchesTopology(snapshot))
                embedding = new GraphLatticeCostEmbedding(snapshot, mode, 2, 4);
            else
                embedding.Update(snapshot);
            currentSnapshot = snapshot;
            scrubPosition = clamped;
            OnPropertyChanged(nameof(CurrentIndex));
            OnPropertyChanged(nameof(ScrubPosition));
            OnPropertyChanged(nameof(CurrentSnapshot));
            OnPropertyChanged(nameof(Embedding));
            FrameStatusText = string.Format(CultureInfo.InvariantCulture,
                "Frame {0} / {1} | Tick {2} | t = {3:F3}", clamped + 1, snapshots.Count, snapshot.Tick, snapshot.Time);
            EmergenceStatusText = BuildEmergenceStatusText(snapshot.Tick);
            if (selectedNodeIndex >= 0 && selectedNodeIndex < snapshot.NodeCount)
                SelectedNodeDetails = BuildNodeProbeText(snapshot, selectedNodeIndex);
            else if (selectedNodeIndex >= snapshot.NodeCount)
            {
                SelectedNodeIndex = -1;
                SelectedNodeDetails = "No node selected.";
            }
        }

        private void RebuildEmbedding()
        {
            if (currentSnapshot is null) return;
            GraphLatticeEmbeddingMode mode = ParseEmbeddingMode(selectedEmbeddingMode);
            Embedding = new GraphLatticeCostEmbedding(currentSnapshot, mode, 2, 4);
        }

        private void ResetEmbedding()
        {
            if (currentSnapshot is null) return;
            RebuildEmbedding();
            StatusMessage = "Embedding reset (" + selectedEmbeddingMode + ").";
        }

        private static GraphLatticeEmbeddingMode ParseEmbeddingMode(string mode) =>
            mode == "Routing-cost springs" ? GraphLatticeEmbeddingMode.RoutingCostSprings : GraphLatticeEmbeddingMode.Fixed;

        private void RaiseFrameCommands()
        {
            PlayPauseCommand.RaiseCanExecuteChanged();
            StepForwardCommand.RaiseCanExecuteChanged();
            StepBackwardCommand.RaiseCanExecuteChanged();
            FirstFrameCommand.RaiseCanExecuteChanged();
            LastFrameCommand.RaiseCanExecuteChanged();
            ResetEmbeddingCommand.RaiseCanExecuteChanged();
        }

        private static string BuildNodeProbeText(GraphLatticeSnapshot snapshot, int node)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder builder = new StringBuilder();
            double saturation = snapshot.GetSaturation(node);
            builder.Append("Node ").Append(node.ToString(inv)).Append('\n');
            builder.Append("Saturation S = ").Append(saturation.ToString("R", inv))
                .Append(" (|S| = ").Append(Math.Abs(saturation).ToString("R", inv)).Append(")\n");
            builder.Append("Dominant component = ").Append(snapshot.GetDominantComponent(node).ToString(inv)).Append('\n');
            VecN state = snapshot.GetNodeState(node);
            builder.Append("Vector = [");
            for (int c = 0; c < state.Dimension; c++)
            {
                if (c > 0) builder.Append(", ");
                builder.Append(state[c].ToString("R", inv));
            }
            builder.Append("]\n");
            const int maxIncidentEdges = 12;
            int incident = 0;
            for (int edge = 0; edge < snapshot.EdgeCount; edge++)
            {
                int a = snapshot.EdgeA[edge];
                int b = snapshot.EdgeB[edge];
                bool isA = a == node;
                bool isB = b == node;
                if (!isA && !isB) continue;
                incident++;
                if (incident > maxIncidentEdges) continue;
                int neighbor = isA ? b : a;
                string direction = isA ? "out" : "in";
                builder.Append(direction).Append(" edge #").Append(edge.ToString(inv))
                    .Append(" -> node ").Append(neighbor.ToString(inv))
                    .Append(" cost ").Append(snapshot.GetEdgeCost(edge).ToString("R", inv))
                    .Append(" flux [");
                for (int c = 0; c < snapshot.Dimension; c++)
                {
                    if (c > 0) builder.Append(", ");
                    builder.Append(snapshot.GetEdgeFlux(edge, c).ToString("R", inv));
                }
                builder.Append("]\n");
            }
            if (incident > maxIncidentEdges)
                builder.Append("... ").Append((incident - maxIncidentEdges).ToString(inv)).Append(" more incident edge(s)\n");
            else if (incident == 0)
                builder.Append("No incident edges.\n");
            return builder.ToString().TrimEnd('\n');
        }
    }
}
