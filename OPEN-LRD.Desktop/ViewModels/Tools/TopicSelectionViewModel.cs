using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.ViewModels.Tools
{
    /// <summary>
    /// Supported provenance and topic selection modes aligned with rebuilt LRD_Core foundations.
    /// </summary>
    public enum TopicMode
    {
        /// <summary>Base or no topic override.</summary>
        Base,
        /// <summary>Explicit non-empty GUID topic/target.</summary>
        Guid,
        /// <summary>Select from registered trusted SourceBox catalog.</summary>
        SourceBox,
        /// <summary>Select from registered trusted GroupBox catalog.</summary>
        GroupBox,
        /// <summary>Match an existing Sense node.</summary>
        Sense,
        /// <summary>Match an existing node by label/summary.</summary>
        NodeLabel,
        /// <summary>Retain previously resolved topic.</summary>
        CurrentTopic
    }

    /// <summary>
    /// ViewModel for managing shared provenance (SourceBox / GroupBox) and topic attribution across ingestion workflows.
    /// </summary>
    public class TopicSelectionViewModel : ObservableObject
    {
        private readonly ICoreEngineService? engineService;
        private TopicMode selectedMode = TopicMode.Base;
        private string topicValue = string.Empty;
        private SourceSummaryDto? selectedSource;
        private GroupSummaryDto? selectedGroup;
        private Guid? resolvedTopicId;
        private Guid? resolvedGroupId;
        private string validationError = string.Empty;
        private string statusText = "No provenance override (Base/None).";

        /// <summary>Gets available topic selection modes.</summary>
        public ObservableCollection<TopicMode> AvailableModes { get; } = new(Enum.GetValues<TopicMode>());

        /// <summary>Gets registered trusted SourceBoxes from Core.</summary>
        public ObservableCollection<SourceSummaryDto> AvailableSources { get; } = new();

        /// <summary>Gets GroupBoxes owned by the currently selected SourceBox.</summary>
        public ObservableCollection<GroupSummaryDto> AvailableGroups { get; } = new();

        /// <summary>Gets or sets the selected topic mode.</summary>
        public TopicMode SelectedMode
        {
            get => selectedMode;
            set
            {
                if (SetProperty(ref selectedMode, value))
                {
                    ValidateTopic();
                }
            }
        }

        /// <summary>Gets or sets the text value input (GUID or label).</summary>
        public string TopicValue
        {
            get => topicValue;
            set
            {
                if (SetProperty(ref topicValue, value))
                {
                    ValidateTopic();
                }
            }
        }

        /// <summary>Gets or sets the selected trusted SourceBox.</summary>
        public SourceSummaryDto? SelectedSource
        {
            get => selectedSource;
            set
            {
                if (SetProperty(ref selectedSource, value))
                {
                    AvailableGroups.Clear();
                    if (value is not null)
                    {
                        foreach (var g in value.Groups)
                        {
                            AvailableGroups.Add(g);
                        }
                    }
                    SelectedGroup = AvailableGroups.FirstOrDefault();
                    ValidateTopic();
                }
            }
        }

        /// <summary>Gets or sets the selected trusted GroupBox.</summary>
        public GroupSummaryDto? SelectedGroup
        {
            get => selectedGroup;
            set
            {
                if (SetProperty(ref selectedGroup, value))
                {
                    ValidateTopic();
                }
            }
        }

        /// <summary>Gets the resolved Topic/Source GUID, or null if Base/None.</summary>
        public Guid? ResolvedTopicId
        {
            get => resolvedTopicId;
            private set => SetProperty(ref resolvedTopicId, value);
        }

        /// <summary>Gets the resolved GroupBox GUID for conversation attachment, if any.</summary>
        public Guid? ResolvedGroupId
        {
            get => resolvedGroupId;
            private set => SetProperty(ref resolvedGroupId, value);
        }

        /// <summary>Gets validation errors, if any.</summary>
        public string ValidationError
        {
            get => validationError;
            private set => SetProperty(ref validationError, value);
        }

        /// <summary>Gets human-readable provenance selection status.</summary>
        public string StatusText
        {
            get => statusText;
            private set => SetProperty(ref statusText, value);
        }

        /// <summary>Gets command to reload SourceBox/GroupBox catalog from Core.</summary>
        public AsyncRelayCommand RefreshCatalogCommand { get; }

        /// <summary>Creates a standalone topic selection ViewModel.</summary>
        public TopicSelectionViewModel(ICoreEngineService? engineService = null)
        {
            this.engineService = engineService;
            RefreshCatalogCommand = new AsyncRelayCommand(RefreshCatalogAsync);
        }

        /// <summary>Reloads trusted SourceBoxes and GroupBoxes from the engine.</summary>
        public async Task RefreshCatalogAsync(CancellationToken cancellationToken = default)
        {
            if (engineService is null || !engineService.IsInitialized)
            {
                return;
            }

            var catalog = await engineService.GetProvenanceCatalogAsync(cancellationToken);
            AvailableSources.Clear();
            foreach (var src in catalog)
            {
                AvailableSources.Add(src);
            }
            SelectedSource = AvailableSources.FirstOrDefault();
        }

        /// <summary>Validates the current topic input and updates <see cref="ResolvedTopicId"/> and <see cref="ResolvedGroupId"/>.</summary>
        public bool ValidateTopic()
        {
            ValidationError = string.Empty;

            switch (SelectedMode)
            {
                case TopicMode.Base:
                    ResolvedTopicId = null;
                    ResolvedGroupId = null;
                    StatusText = "No provenance override (Base/None).";
                    return true;

                case TopicMode.Guid:
                    ResolvedGroupId = null;
                    if (string.IsNullOrWhiteSpace(TopicValue))
                    {
                        ResolvedTopicId = null;
                        StatusText = "Blank GUID: using Base/None.";
                        return true;
                    }

                    if (Guid.TryParse(TopicValue.Trim(), out Guid parsedGuid) && parsedGuid != Guid.Empty)
                    {
                        ResolvedTopicId = parsedGuid;
                        StatusText = $"Explicit GUID: {parsedGuid}";
                        return true;
                    }

                    ValidationError = "Topic ID must be a non-empty GUID, or blank.";
                    ResolvedTopicId = null;
                    StatusText = ValidationError;
                    return false;

                case TopicMode.SourceBox:
                    ResolvedTopicId = SelectedSource?.SourceId;
                    ResolvedGroupId = SelectedGroup?.GroupId;
                    StatusText = SelectedSource is not null
                        ? $"Source '{SelectedSource.Name}' ({SelectedSource.SourceId})"
                        : "Select a trusted SourceBox.";
                    return true;

                case TopicMode.GroupBox:
                    ResolvedTopicId = SelectedGroup?.GroupId ?? SelectedSource?.SourceId;
                    ResolvedGroupId = SelectedGroup?.GroupId;
                    StatusText = SelectedGroup is not null
                        ? $"Group '{SelectedGroup.Name}' ({SelectedGroup.GroupId})"
                        : "Select a trusted GroupBox.";
                    return true;

                case TopicMode.CurrentTopic:
                    StatusText = ResolvedTopicId.HasValue
                        ? $"Retaining topic {ResolvedTopicId}"
                        : "Current topic is Base/None.";
                    return true;

                case TopicMode.Sense:
                case TopicMode.NodeLabel:
                    ResolvedGroupId = null;
                    if (string.IsNullOrWhiteSpace(TopicValue))
                    {
                        ResolvedTopicId = null;
                        StatusText = $"Enter {SelectedMode} query or leave blank.";
                        return true;
                    }

                    if (engineService is not null && engineService.IsInitialized)
                    {
                        string? kindFilter = SelectedMode == TopicMode.Sense ? "Sense" : "All";
                        var matches = engineService.SearchNodesAsync(TopicValue.Trim(), kindFilter, includeUntrusted: true, limit: 1)
                            .GetAwaiter().GetResult();
                        if (matches.Count > 0)
                        {
                            ResolvedTopicId = matches[0].NodeId;
                            StatusText = $"Matched {matches[0].TargetKind} '{matches[0].Label}' ({matches[0].NodeId})";
                            return true;
                        }

                        ValidationError = $"No {SelectedMode} node matching '{TopicValue.Trim()}' was found in Core.";
                        ResolvedTopicId = null;
                        StatusText = ValidationError;
                        return false;
                    }

                    ResolvedTopicId = null;
                    return true;

                default:
                    ResolvedTopicId = null;
                    ResolvedGroupId = null;
                    return true;
            }
        }
    }
}
