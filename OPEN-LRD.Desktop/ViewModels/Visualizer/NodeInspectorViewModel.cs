using System;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;

namespace OPEN_LRD.Desktop.ViewModels.Visualizer
{
    /// <summary>
    /// Unified ViewModel for inspecting details of a selected 3D graph Node OR Link.
    /// </summary>
    public class NodeInspectorViewModel : ObservableObject
    {
        private VisualizerNodeDto? selectedNode;
        private VisualizerLinkDto? selectedLink;

        /// <summary>Gets or sets the currently inspected node (clears any selected link when set to non-null).</summary>
        public VisualizerNodeDto? SelectedNode
        {
            get => selectedNode;
            set
            {
                if (SetProperty(ref selectedNode, value))
                {
                    if (value is not null && selectedLink is not null)
                    {
                        selectedLink = null;
                        OnPropertyChanged(nameof(SelectedLink));
                    }
                    NotifyAllProperties();
                }
            }
        }

        /// <summary>Gets or sets the currently inspected link (clears any selected node when set to non-null).</summary>
        public VisualizerLinkDto? SelectedLink
        {
            get => selectedLink;
            set
            {
                if (SetProperty(ref selectedLink, value))
                {
                    if (value is not null && selectedNode is not null)
                    {
                        selectedNode = null;
                        OnPropertyChanged(nameof(SelectedNode));
                    }
                    NotifyAllProperties();
                }
            }
        }

        /// <summary>Gets whether either a node or a link is currently selected.</summary>
        public bool HasSelection => SelectedNode is not null || SelectedLink is not null;

        /// <summary>Gets whether a node is currently selected.</summary>
        public bool HasNodeSelection => SelectedNode is not null;

        /// <summary>Gets whether a link is currently selected.</summary>
        public bool HasLinkSelection => SelectedLink is not null;

        /// <summary>Gets the header title for the active inspection target.</summary>
        public string InspectionKindTitle => SelectedNode is not null
            ? "SELECTED NODE"
            : (SelectedLink is not null ? "SELECTED LINK" : "NO SELECTION");

        /// <summary>Gets the selected node identifier.</summary>
        public Guid? NodeId => SelectedNode?.Id;

        /// <summary>Gets the selected node target box identifier.</summary>
        public Guid? TargetId => SelectedNode?.TargetId;

        /// <summary>Gets the selected node or link primary display label.</summary>
        public string Label => SelectedNode is not null
            ? SelectedNode.Label
            : (SelectedLink is not null ? $"{SelectedLink.SourceLabel} -> {SelectedLink.TargetLabel}" : "None");

        /// <summary>Gets the selected node target kind.</summary>
        public string TargetKind => SelectedNode?.TargetKind ?? "None";

        /// <summary>Gets the trust state label (Trusted / Untrusted).</summary>
        public string TrustState => SelectedNode is not null
            ? (SelectedNode.IsVirtual ? "Virtual Model Metadata" : (SelectedNode.IsTrusted ? "Trusted" : "Untrusted (Staged)"))
            : "None";

        /// <summary>Gets the selected node summary text.</summary>
        public string Summary => SelectedNode?.Summary ?? string.Empty;

        /// <summary>Gets the derived class from the node's incident relations.</summary>
        public string Class => SelectedNode?.Class ?? "None";

        /// <summary>Gets the formatted 3D position vector string.</summary>
        public string PositionText => SelectedNode is not null
            ? $"({SelectedNode.X:F2}, {SelectedNode.Y:F2}, {SelectedNode.Z:F2})"
            : "(0.00, 0.00, 0.00)";

        /// <summary>Gets the stored presentation size of the node.</summary>
        public double Size => SelectedNode?.Size ?? 1.0;

        /// <summary>Gets the derived trust rating of the node [0, 1].</summary>
        public double TrustRating => SelectedNode?.TrustRating ?? 0.0;

        /// <summary>Gets the derived confidence weight of the node [0, 1].</summary>
        public double NodeWeight => SelectedNode?.Weight ?? 0.0;

        /// <summary>Gets formatted reference and incident link counts.</summary>
        public string ReferencesText => SelectedNode is not null
            ? $"Verified: {SelectedNode.VerifiedReferences} | Invalid: {SelectedNode.InvalidReferences} | Incident Links: {SelectedNode.IncidentLinkCount}"
            : string.Empty;

        /// <summary>Gets the selected link assertion ID.</summary>
        public Guid? AssertionId => SelectedLink?.AssertionId;

        /// <summary>Gets the selected link relation type.</summary>
        public string LinkRelationType => SelectedLink?.RelationType ?? "None";

        /// <summary>Gets the selected link confidence weight.</summary>
        public double LinkConfidence => SelectedLink?.Confidence ?? 0.0;

        /// <summary>Gets the selected link optional label.</summary>
        public string LinkLabel => SelectedLink?.Label ?? "(unlabeled)";

        /// <summary>Gets the selected link provenance origin and author.</summary>
        public string LinkProvenanceText => SelectedLink is not null
            ? $"Origin: {SelectedLink.Origin} | Author: {SelectedLink.Author ?? "(none)"}"
            : string.Empty;

        /// <summary>Gets formatted LinkCost base and penalty values.</summary>
        public string LinkCostText => SelectedLink is not null
            ? $"Base Cost: {SelectedLink.BaseCost:F3} | Penalty: {SelectedLink.PenaltyCost:F3}"
            : string.Empty;

        /// <summary>Gets formatted link endpoint GUIDs.</summary>
        public string LinkEndpointsText => SelectedLink is not null
            ? $"Source: {SelectedLink.SourceId}\nTarget: {SelectedLink.TargetId}"
            : string.Empty;

        /// <summary>Clears any active node or link selection.</summary>
        public void Clear()
        {
            selectedNode = null;
            selectedLink = null;
            OnPropertyChanged(nameof(SelectedNode));
            OnPropertyChanged(nameof(SelectedLink));
            NotifyAllProperties();
        }

        private void NotifyAllProperties()
        {
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(HasNodeSelection));
            OnPropertyChanged(nameof(HasLinkSelection));
            OnPropertyChanged(nameof(InspectionKindTitle));
            OnPropertyChanged(nameof(NodeId));
            OnPropertyChanged(nameof(TargetId));
            OnPropertyChanged(nameof(Label));
            OnPropertyChanged(nameof(TargetKind));
            OnPropertyChanged(nameof(TrustState));
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(Class));
            OnPropertyChanged(nameof(PositionText));
            OnPropertyChanged(nameof(Size));
            OnPropertyChanged(nameof(TrustRating));
            OnPropertyChanged(nameof(NodeWeight));
            OnPropertyChanged(nameof(ReferencesText));
            OnPropertyChanged(nameof(AssertionId));
            OnPropertyChanged(nameof(LinkRelationType));
            OnPropertyChanged(nameof(LinkConfidence));
            OnPropertyChanged(nameof(LinkLabel));
            OnPropertyChanged(nameof(LinkProvenanceText));
            OnPropertyChanged(nameof(LinkCostText));
            OnPropertyChanged(nameof(LinkEndpointsText));
        }
    }
}
