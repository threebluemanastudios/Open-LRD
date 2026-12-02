using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.ViewModels.Tools
{
    /// <summary>UI-free staged SentenceBox, WordBox, and SymbolBox review and promotion workflow.</summary>
    public sealed class StagingReviewViewModel : ObservableObject
    {
        private readonly ICoreEngineService engineService;
        private readonly TopicSelectionViewModel topicSelection;
        private readonly List<StagedItemDto> allStagedItems = new();
        private string filterText = string.Empty;
        private string selectedKindFilter = "All";
        private StagedItemDto? selectedItem;
        private TrustedSenseDto? selectedSense;
        private TrustedUsageDto? selectedUsage;
        private string selectedPartOfSpeech = "Unknown";
        private StagedSenseMetricsDto? calculatedMetrics;
        private string statusMessage = "Refresh to inspect staged items.";
        private bool isBusy;

        /// <summary>Gets every PartOfSpeech value, including placeholder and structural classifications.</summary>
        public static IReadOnlyList<string> PartOfSpeechValues { get; } = new[]
        {
            "Noun", "Verb", "Adjective", "Adverb", "Pronoun", "Preposition", "Conjunction", "Interjection",
            "Function", "Value", "Unknown", "Whitespace", "Image", "Audio", "Video", "Model", "Punctuation"
        };

        /// <summary>Gets all POS values through an instance property for XAML binding.</summary>
        public IReadOnlyList<string> PartOfSpeechOptions => PartOfSpeechValues;

        /// <summary>Gets the supported staged-item kind filters.</summary>
        public IReadOnlyList<string> KindFilters { get; } = new[] { "All", "Sentence", "Word", "Symbol" };

        /// <summary>Gets filtered staged browser rows.</summary>
        public ObservableCollection<StagedItemDto> StagedItems { get; } = new();

        /// <summary>Gets tokens for the selected staged sentence.</summary>
        public ObservableCollection<StagingTokenViewModel> Tokens { get; } = new();

        /// <summary>Gets trusted SenseBox choices.</summary>
        public ObservableCollection<TrustedSenseDto> Senses { get; } = new();

        /// <summary>Gets trusted UsageBox choices.</summary>
        public ObservableCollection<TrustedUsageDto> Usages { get; } = new();

        /// <summary>Action invoked with workflow report lines.</summary>
        public Action<string>? OnLogOutput { get; set; }

        /// <summary>Gets or sets case-insensitive text, ID, kind, or diagnostic filtering.</summary>
        public string FilterText
        {
            get => filterText;
            set
            {
                if (SetProperty(ref filterText, value ?? string.Empty)) ApplyFilter();
            }
        }

        /// <summary>Gets or sets the Sentence, Word, Symbol, or All filter.</summary>
        public string SelectedKindFilter
        {
            get => selectedKindFilter;
            set
            {
                if (SetProperty(ref selectedKindFilter, value)) ApplyFilter();
            }
        }

        /// <summary>Gets the number of rows currently visible after filtering.</summary>
        public int VisibleItemCount => StagedItems.Count;

        /// <summary>Gets the total staged item count before filtering.</summary>
        public int TotalItemCount => allStagedItems.Count;

        /// <summary>Gets or sets the staged item being reviewed.</summary>
        public StagedItemDto? SelectedItem
        {
            get => selectedItem;
            set
            {
                if (SetProperty(ref selectedItem, value))
                {
                    CalculatedMetrics = null;
                    OnPropertyChanged(nameof(ReconstructedText));
                    OnPropertyChanged(nameof(Diagnostics));
                    OnPropertyChanged(nameof(CanEditPartOfSpeech));
                    SelectClassification(value);
                    _ = LoadTokensAsync(value);
                    NotifyCommandsChanged();
                }
            }
        }

        /// <summary>Gets the selected item's reconstructed text.</summary>
        public string ReconstructedText => SelectedItem?.ReconstructedText ?? string.Empty;

        /// <summary>Gets promotion-readiness diagnostics for the selected item.</summary>
        public string Diagnostics => SelectedItem?.Diagnostics ?? "Select a staged item.";

        /// <summary>Gets or sets the trusted sense applied to the selected item's placeholders.</summary>
        public TrustedSenseDto? SelectedSense
        {
            get => selectedSense;
            set => SetProperty(ref selectedSense, value);
        }

        /// <summary>Gets or sets the trusted usage applied to a selected word's placeholder.</summary>
        public TrustedUsageDto? SelectedUsage
        {
            get => selectedUsage;
            set => SetProperty(ref selectedUsage, value);
        }

        /// <summary>Gets or sets the part of speech applied to a selected word's placeholder.</summary>
        public string SelectedPartOfSpeech
        {
            get => selectedPartOfSpeech;
            set => SetProperty(ref selectedPartOfSpeech, value);
        }

        /// <summary>Gets whether the selected item is a word with a POS editor.</summary>
        public bool CanEditPartOfSpeech => SelectedItem?.Kind == "Word";

        /// <summary>Gets the most recently calculated occurrence metrics.</summary>
        public StagedSenseMetricsDto? CalculatedMetrics
        {
            get => calculatedMetrics;
            private set
            {
                if (SetProperty(ref calculatedMetrics, value)) OnPropertyChanged(nameof(MetricsSummary));
            }
        }

        /// <summary>Gets a formatted metric summary.</summary>
        public string MetricsSummary => CalculatedMetrics?.Summary ?? "No metrics calculated for this item.";

        /// <summary>Gets workflow status or validation errors.</summary>
        public string StatusMessage
        {
            get => statusMessage;
            private set => SetProperty(ref statusMessage, value);
        }

        /// <summary>Gets whether a staging service operation is running.</summary>
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value)) NotifyCommandsChanged();
            }
        }

        /// <summary>Gets the command that reloads staged rows and trusted catalogs.</summary>
        public AsyncRelayCommand RefreshCommand { get; }
        /// <summary>Gets the command that calculates selected-target occurrence metrics.</summary>
        public AsyncRelayCommand CalculateMetricsCommand { get; }
        /// <summary>Gets the command that calculates metrics and creates a trusted SenseBox.</summary>
        public AsyncRelayCommand CreateSenseCommand { get; }
        /// <summary>Gets the command that creates a trusted UsageBox.</summary>
        public AsyncRelayCommand CreateUsageCommand { get; }
        /// <summary>Gets the command that applies classification placeholder edits.</summary>
        public AsyncRelayCommand ApplyEditsCommand { get; }
        /// <summary>Gets the command that promotes a sentence into the selected trusted group.</summary>
        public AsyncRelayCommand PromoteCommand { get; }

        /// <summary>Creates a staging review bound to the shared topic/group selection.</summary>
        public StagingReviewViewModel(ICoreEngineService engineService, TopicSelectionViewModel topicSelection)
        {
            this.engineService = engineService ?? throw new ArgumentNullException(nameof(engineService));
            this.topicSelection = topicSelection ?? throw new ArgumentNullException(nameof(topicSelection));
            RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
            CalculateMetricsCommand = new AsyncRelayCommand(CalculateMetricsAsync, () => SelectedItem is not null && !IsBusy);
            CreateSenseCommand = new AsyncRelayCommand(CreateSenseAsync, () => SelectedItem is not null && !IsBusy);
            CreateUsageCommand = new AsyncRelayCommand(CreateUsageAsync, () => !IsBusy);
            ApplyEditsCommand = new AsyncRelayCommand(ApplyEditsAsync, () => SelectedItem is not null && !IsBusy);
            PromoteCommand = new AsyncRelayCommand(PromoteAsync, () => SelectedItem?.Kind == "Sentence" && !IsBusy);
        }

        /// <summary>Reloads staged rows and trusted catalogs.</summary>
        public async Task RefreshAsync(CancellationToken cancellationToken = default)
        {
            if (!engineService.IsInitialized)
            {
                allStagedItems.Clear();
                StagedItems.Clear();
                Tokens.Clear();
                Senses.Clear();
                Usages.Clear();
                SelectedItem = null;
                StatusMessage = "Initialize Core before reviewing staged items.";
                OnPropertyChanged(nameof(TotalItemCount));
                OnPropertyChanged(nameof(VisibleItemCount));
                return;
            }

            Guid? selectedId = SelectedItem?.Id;
            Guid? selectedSenseId = SelectedSense?.SenseId;
            Guid? selectedUsageId = SelectedUsage?.UsageId;
            IsBusy = true;
            try
            {
                var itemsTask = engineService.GetStagedItemsAsync(cancellationToken);
                var catalogTask = engineService.GetStagingCatalogAsync(cancellationToken);
                await Task.WhenAll(itemsTask, catalogTask);
                ReplaceCatalog(Senses, catalogTask.Result.Senses);
                ReplaceCatalog(Usages, catalogTask.Result.Usages);
                SelectedSense = Senses.FirstOrDefault(s => s.SenseId == selectedSenseId) ?? Senses.FirstOrDefault(s => !s.IsPlaceholder) ?? Senses.FirstOrDefault();
                SelectedUsage = Usages.FirstOrDefault(u => u.UsageId == selectedUsageId) ?? Usages.FirstOrDefault(u => !u.IsPlaceholder) ?? Usages.FirstOrDefault();

                allStagedItems.Clear();
                foreach (var item in itemsTask.Result) allStagedItems.Add(item);
                ApplyFilter();
                SelectedItem = StagedItems.FirstOrDefault(item => item.Id == selectedId) ?? StagedItems.FirstOrDefault();
                StatusMessage = $"Loaded {TotalItemCount} staged item(s); {VisibleItemCount} visible.";
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "Staging refresh cancelled.";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Staging refresh failed: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>Calculates metrics for the selected staged target without creating trusted state.</summary>
        public async Task CalculateMetricsAsync(CancellationToken cancellationToken = default)
        {
            if (SelectedItem is null) return;
            IsBusy = true;
            try
            {
                CalculatedMetrics = await engineService.CalculateStagedSenseMetricsAsync(SelectedItem.Id, SelectedItem.Kind, cancellationToken);
                StatusMessage = $"Calculated metrics for staged {SelectedItem.Kind} {SelectedItem.Id}.";
            }
            catch (OperationCanceledException) { StatusMessage = "Metric calculation cancelled."; }
            catch (Exception ex) { StatusMessage = $"Metric calculation failed: {ex.Message}"; }
            finally { IsBusy = false; }
        }

        private async Task CreateSenseAsync(CancellationToken cancellationToken)
        {
            if (SelectedItem is null) return;
            IsBusy = true;
            try
            {
                var created = await engineService.CreateTrustedSenseFromStagedAsync(SelectedItem.Id, SelectedItem.Kind, cancellationToken);
                await LoadCatalogAsync(created.SenseId, SelectedUsage?.UsageId, cancellationToken);
                CalculatedMetrics = new StagedSenseMetricsDto(0, 0, created.AverageWordPosition, created.AverageSentencePosition, created.AverageSpread);
                StatusMessage = $"Created trusted SenseBox {created.SenseId} from staged occurrence metrics.";
                OnLogOutput?.Invoke(StatusMessage);
            }
            catch (OperationCanceledException) { StatusMessage = "Sense creation cancelled."; }
            catch (Exception ex) { StatusMessage = $"Sense creation failed: {ex.Message}"; }
            finally { IsBusy = false; }
        }

        private async Task CreateUsageAsync(CancellationToken cancellationToken)
        {
            IsBusy = true;
            try
            {
                var created = await engineService.CreateTrustedUsageAsync(cancellationToken);
                await LoadCatalogAsync(SelectedSense?.SenseId, created.UsageId, cancellationToken);
                StatusMessage = $"Created trusted UsageBox {created.UsageId}.";
                OnLogOutput?.Invoke(StatusMessage);
            }
            catch (OperationCanceledException) { StatusMessage = "Usage creation cancelled."; }
            catch (Exception ex) { StatusMessage = $"Usage creation failed: {ex.Message}"; }
            finally { IsBusy = false; }
        }

        private async Task ApplyEditsAsync(CancellationToken cancellationToken)
        {
            StagedItemDto? item = SelectedItem;
            if (item is null) return;
            IsBusy = true;
            int updateCount = 0;
            try
            {
                switch (item.Kind)
                {
                    case "Sentence":
                        if (item.HasSensePlaceholder)
                        {
                            await engineService.UpdateUntrustedSentenceAsync(item.Id, RequireSense(SelectedSense).SenseId, cancellationToken);
                            updateCount++;
                        }
                        foreach (var token in Tokens)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (!token.NeedsUpdate) continue;
                            await engineService.UpdateUntrustedWordAsync(
                                token.WordId,
                                RequireSense(token.SelectedSense).SenseId,
                                RequireUsage(token.SelectedUsage).UsageId,
                                RequirePartOfSpeech(token.SelectedPartOfSpeech),
                                cancellationToken);
                            updateCount++;
                        }
                        break;
                    case "Word":
                        if (item.HasSensePlaceholder || item.HasUsagePlaceholder || item.HasPartOfSpeechPlaceholder)
                        {
                            await engineService.UpdateUntrustedWordAsync(
                                item.Id,
                                RequireSense(SelectedSense).SenseId,
                                RequireUsage(SelectedUsage).UsageId,
                                RequirePartOfSpeech(SelectedPartOfSpeech),
                                cancellationToken);
                            updateCount++;
                        }
                        break;
                    case "Symbol":
                        if (item.HasSensePlaceholder)
                        {
                            await engineService.UpdateUntrustedSymbolAsync(item.Id, RequireSense(SelectedSense).SenseId, cancellationToken);
                            updateCount++;
                        }
                        break;
                    default:
                        throw new InvalidOperationException($"Unsupported staged kind '{item.Kind}'.");
                }

                StatusMessage = updateCount == 0 ? "No placeholder edits were required." : $"Applied {updateCount} staged classification edit(s).";
                OnLogOutput?.Invoke(StatusMessage);
                await ReloadAfterMutationAsync(item.Id, cancellationToken);
            }
            catch (OperationCanceledException) { StatusMessage = "Applying staged edits cancelled."; }
            catch (Exception ex)
            {
                StatusMessage = $"Applying staged edits failed after {updateCount} update(s): {ex.Message}. Refresh before retrying.";
                try { await ReloadAfterMutationAsync(item.Id, CancellationToken.None); } catch { /* Preserve the original error. */ }
            }
            finally { IsBusy = false; }
        }

        private async Task PromoteAsync(CancellationToken cancellationToken)
        {
            StagedItemDto? item = SelectedItem;
            if (item?.Kind != "Sentence") return;
            Guid? groupId = topicSelection.ResolvedGroupId;
            if (!groupId.HasValue || groupId.Value == Guid.Empty)
            {
                StatusMessage = "Select a trusted SourceBox/GroupBox destination above before promotion.";
                return;
            }

            IsBusy = true;
            try
            {
                var result = await engineService.PromoteStagedSentenceToGroupAsync(item.Id, groupId.Value, cancellationToken);
                StatusMessage = result.Summary;
                OnLogOutput?.Invoke(result.Summary);
                await ReloadAfterMutationAsync(null, cancellationToken);
            }
            catch (OperationCanceledException) { StatusMessage = "Sentence promotion cancelled."; }
            catch (Exception ex) { StatusMessage = $"Sentence promotion failed: {ex.Message}"; }
            finally { IsBusy = false; }
        }

        private async Task LoadCatalogAsync(Guid? senseId, Guid? usageId, CancellationToken cancellationToken)
        {
            var catalog = await engineService.GetStagingCatalogAsync(cancellationToken);
            ReplaceCatalog(Senses, catalog.Senses);
            ReplaceCatalog(Usages, catalog.Usages);
            SelectedSense = Senses.FirstOrDefault(s => s.SenseId == senseId) ?? Senses.FirstOrDefault(s => !s.IsPlaceholder) ?? Senses.FirstOrDefault();
            SelectedUsage = Usages.FirstOrDefault(u => u.UsageId == usageId) ?? Usages.FirstOrDefault(u => !u.IsPlaceholder) ?? Usages.FirstOrDefault();
            foreach (var token in Tokens) token.UpdateCatalogs(Senses, Usages);
        }

        private async Task ReloadAfterMutationAsync(Guid? selectedId, CancellationToken cancellationToken)
        {
            var items = await engineService.GetStagedItemsAsync(cancellationToken);
            allStagedItems.Clear();
            foreach (var row in items) allStagedItems.Add(row);
            ApplyFilter();
            SelectedItem = StagedItems.FirstOrDefault(row => row.Id == selectedId) ?? StagedItems.FirstOrDefault();
        }

        private async Task LoadTokensAsync(StagedItemDto? item)
        {
            Tokens.Clear();
            if (item?.Kind != "Sentence") return;
            try
            {
                var tokens = await engineService.GetStagedSentenceTokensAsync(item.Id);
                foreach (var token in tokens) Tokens.Add(new StagingTokenViewModel(token, Senses, Usages));
            }
            catch (Exception ex)
            {
                StatusMessage = $"Loading sentence tokens failed: {ex.Message}";
            }
        }

        private void SelectClassification(StagedItemDto? item)
        {
            if (item is null) return;
            SelectedSense = Senses.FirstOrDefault(s => s.SenseId == item.SenseId && !s.IsPlaceholder) ?? SelectedSense ?? Senses.FirstOrDefault(s => !s.IsPlaceholder);
            SelectedUsage = Usages.FirstOrDefault(u => u.UsageId == item.UsageId && !u.IsPlaceholder) ?? SelectedUsage ?? Usages.FirstOrDefault(u => !u.IsPlaceholder);
            if (item.Kind == "Word")
            {
                SelectedPartOfSpeech = !string.IsNullOrWhiteSpace(item.PartOfSpeech) && item.PartOfSpeech != "Unknown"
                    ? item.PartOfSpeech!
                    : SuggestPartOfSpeech(item.ReconstructedText);
            }
        }

        private void ApplyFilter()
        {
            string query = FilterText.Trim();
            var filtered = allStagedItems.Where(item =>
                (SelectedKindFilter == "All" || string.Equals(item.Kind, SelectedKindFilter, StringComparison.OrdinalIgnoreCase)) &&
                (query.Length == 0 ||
                 item.ReconstructedText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                 item.Id.ToString().Contains(query, StringComparison.OrdinalIgnoreCase) ||
                 item.Kind.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                 item.Diagnostics.Contains(query, StringComparison.OrdinalIgnoreCase)));
            StagedItems.Clear();
            foreach (var item in filtered) StagedItems.Add(item);
            OnPropertyChanged(nameof(VisibleItemCount));
            OnPropertyChanged(nameof(TotalItemCount));
        }

        private void NotifyCommandsChanged()
        {
            RefreshCommand?.RaiseCanExecuteChanged();
            CalculateMetricsCommand?.RaiseCanExecuteChanged();
            CreateSenseCommand?.RaiseCanExecuteChanged();
            CreateUsageCommand?.RaiseCanExecuteChanged();
            ApplyEditsCommand?.RaiseCanExecuteChanged();
            PromoteCommand?.RaiseCanExecuteChanged();
        }

        private static TrustedSenseDto RequireSense(TrustedSenseDto? sense) => sense is null || sense.IsPlaceholder
            ? throw new InvalidOperationException("Select or create a non-default trusted SenseBox.")
            : sense;

        private static TrustedUsageDto RequireUsage(TrustedUsageDto? usage) => usage is null || usage.IsPlaceholder
            ? throw new InvalidOperationException("Select or create a non-default trusted UsageBox.")
            : usage;

        private static string RequirePartOfSpeech(string? partOfSpeech)
        {
            if (string.IsNullOrWhiteSpace(partOfSpeech) || partOfSpeech == "Unknown" || !PartOfSpeechValues.Contains(partOfSpeech))
                throw new InvalidOperationException("Select a non-Unknown part of speech for every edited word token.");
            return partOfSpeech;
        }

        private static string SuggestPartOfSpeech(string text)
        {
            if (text.Length > 0 && text.All(char.IsWhiteSpace)) return "Whitespace";
            if (text.Length > 0 && text.All(c => c is '+' or '-' or '*' or '/' or '^' or '=')) return "Function";
            if (text.Length > 0 && text.All(char.IsPunctuation)) return "Punctuation";
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return "Value";
            return "Unknown";
        }

        private static void ReplaceCatalog<T>(ObservableCollection<T> target, IEnumerable<T> source)
        {
            target.Clear();
            foreach (T item in source) target.Add(item);
        }
    }

    /// <summary>UI-free inline word-token editor with pre-suggested classification.</summary>
    public sealed class StagingTokenViewModel : ObservableObject
    {
        private TrustedSenseDto? selectedSense;
        private TrustedUsageDto? selectedUsage;
        private string selectedPartOfSpeech;

        internal StagingTokenViewModel(StagedTokenDto token, IEnumerable<TrustedSenseDto> senses, IEnumerable<TrustedUsageDto> usages)
        {
            WordId = token.WordId;
            TokenIndex = token.TokenIndex;
            ReconstructedText = token.ReconstructedText;
            SuggestedPartOfSpeech = token.SuggestedPartOfSpeech;
            NeedsUpdate = token.SenseId is null || token.UsageId is null || string.IsNullOrWhiteSpace(token.PartOfSpeech) || token.PartOfSpeech == "Unknown" ||
                          senses.FirstOrDefault(s => s.SenseId == token.SenseId)?.IsPlaceholder != false ||
                          usages.FirstOrDefault(u => u.UsageId == token.UsageId)?.IsPlaceholder != false;
            SenseOptions = new ObservableCollection<TrustedSenseDto>(senses);
            UsageOptions = new ObservableCollection<TrustedUsageDto>(usages);
            selectedSense = SenseOptions.FirstOrDefault(s => s.SenseId == token.SenseId && !s.IsPlaceholder) ?? SenseOptions.FirstOrDefault(s => !s.IsPlaceholder);
            selectedUsage = UsageOptions.FirstOrDefault(u => u.UsageId == token.UsageId && !u.IsPlaceholder) ?? UsageOptions.FirstOrDefault(u => !u.IsPlaceholder);
            selectedPartOfSpeech = !string.IsNullOrWhiteSpace(token.PartOfSpeech) && token.PartOfSpeech != "Unknown"
                ? token.PartOfSpeech!
                : token.SuggestedPartOfSpeech;
            ApplySuggestionCommand = new RelayCommand(() => SelectedPartOfSpeech = SuggestedPartOfSpeech, () => SuggestedPartOfSpeech != "Unknown");
        }

        /// <summary>Gets the staged or already-trusted word identifier.</summary>
        public Guid WordId { get; }
        /// <summary>Gets the zero-based sentence token position.</summary>
        public int TokenIndex { get; }
        /// <summary>Gets exactly reconstructed token text.</summary>
        public string ReconstructedText { get; }
        /// <summary>Gets the suggested whitespace, punctuation, value, function, or unknown POS.</summary>
        public string SuggestedPartOfSpeech { get; }
        /// <summary>Gets whether this token still has one or more classification placeholders.</summary>
        public bool NeedsUpdate { get; }
        /// <summary>Gets trusted senses available to this token.</summary>
        public ObservableCollection<TrustedSenseDto> SenseOptions { get; }
        /// <summary>Gets trusted usages available to this token.</summary>
        public ObservableCollection<TrustedUsageDto> UsageOptions { get; }
        /// <summary>Gets all 17 POS options.</summary>
        public IReadOnlyList<string> PartOfSpeechOptions => StagingReviewViewModel.PartOfSpeechValues;
        /// <summary>Gets the command that applies the suggested POS.</summary>
        public RelayCommand ApplySuggestionCommand { get; }

        /// <summary>Gets or sets this token's trusted sense.</summary>
        public TrustedSenseDto? SelectedSense
        {
            get => selectedSense;
            set => SetProperty(ref selectedSense, value);
        }

        /// <summary>Gets or sets this token's trusted usage.</summary>
        public TrustedUsageDto? SelectedUsage
        {
            get => selectedUsage;
            set => SetProperty(ref selectedUsage, value);
        }

        /// <summary>Gets or sets this token's part of speech.</summary>
        public string SelectedPartOfSpeech
        {
            get => selectedPartOfSpeech;
            set => SetProperty(ref selectedPartOfSpeech, value);
        }

        internal void UpdateCatalogs(IEnumerable<TrustedSenseDto> senses, IEnumerable<TrustedUsageDto> usages)
        {
            Guid? senseId = SelectedSense?.SenseId;
            Guid? usageId = SelectedUsage?.UsageId;
            SenseOptions.Clear();
            foreach (var sense in senses) SenseOptions.Add(sense);
            UsageOptions.Clear();
            foreach (var usage in usages) UsageOptions.Add(usage);
            SelectedSense = SenseOptions.FirstOrDefault(s => s.SenseId == senseId) ?? SenseOptions.FirstOrDefault(s => !s.IsPlaceholder);
            SelectedUsage = UsageOptions.FirstOrDefault(u => u.UsageId == usageId) ?? UsageOptions.FirstOrDefault(u => !u.IsPlaceholder);
        }
    }
}
