using System;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;
using OPEN_LRD.Gcide_Importer;
using OPEN_LRD.Model_Importer;

namespace OPEN_LRD.Desktop.ViewModels.Tools
{
    /// <summary>
    /// Master ViewModel for the Tools window, orchestrating provenance attribution, file import, direct staging, and v4 checkpoints.
    /// </summary>
    public class ToolsViewModel : ObservableObject, IDisposable
    {
        private readonly ICoreEngineService engineService;
        private readonly IDialogService dialogService;
        private readonly IDispatcherService dispatcherService;
        private readonly Action engineStateChangedHandler;
        private bool isVocabularyImportBusy;
        private string vocabularyImportStatus = "Load an .a12 model and initialize a mutable graph to import its vocabulary.";
        private double vocabularyImportProgressPercent;
        private bool vocabularyImportIsIndeterminate = true;
        private bool isCrossLinkBusy;
        private string crossLinkStatus = "Load an .a12 model with GCIDE words in a mutable graph to cross-link them.";
        private double crossLinkProgressPercent;
        private bool crossLinkIsIndeterminate = true;

        /// <summary>Gets the provenance and topic selection sub-view model.</summary>
        public TopicSelectionViewModel TopicSelection { get; }

        /// <summary>Gets the file and data ingestion sub-view model.</summary>
        public FileImportViewModel FileImport { get; }

        /// <summary>Gets the direct text ingestion sub-view model.</summary>
        public DirectIngestionViewModel DirectIngestion { get; }

        /// <summary>Gets the binary checkpoint and disk persistence sub-view model.</summary>
        public CheckpointViewModel Checkpoint { get; }

        /// <summary>Gets the untrusted staging review and trusted promotion sub-view model.</summary>
        public StagingReviewViewModel StagingReview { get; }

        /// <summary>Gets the run report and status log sub-view model.</summary>
        public StatusLogViewModel StatusLog { get; }

        /// <summary>Gets whether importing the loaded model vocabulary is active.</summary>
        public bool IsVocabularyImportBusy
        {
            get => isVocabularyImportBusy;
            private set
            {
                if (SetProperty(ref isVocabularyImportBusy, value))
                {
                    ImportVocabularyCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the vocabulary-import progress or completion message.</summary>
        public string VocabularyImportStatus
        {
            get => vocabularyImportStatus;
            private set => SetProperty(ref vocabularyImportStatus, value);
        }

        /// <summary>Gets the vocabulary-import percentage in the current phase.</summary>
        public double VocabularyImportProgressPercent
        {
            get => vocabularyImportProgressPercent;
            private set => SetProperty(ref vocabularyImportProgressPercent, value);
        }

        /// <summary>Gets whether the vocabulary-import phase has no countable total yet.</summary>
        public bool VocabularyImportIsIndeterminate
        {
            get => vocabularyImportIsIndeterminate;
            private set => SetProperty(ref vocabularyImportIsIndeterminate, value);
        }

        /// <summary>Gets whether the GCIDE cross-link pass is active.</summary>
        public bool IsCrossLinkBusy
        {
            get => isCrossLinkBusy;
            private set
            {
                if (SetProperty(ref isCrossLinkBusy, value)) CrossLinkGcideCommand.RaiseCanExecuteChanged();
            }
        }

        /// <summary>Gets the cross-link progress or completion message.</summary>
        public string CrossLinkStatus
        {
            get => crossLinkStatus;
            private set => SetProperty(ref crossLinkStatus, value);
        }

        /// <summary>Gets the cross-link percentage in the current phase.</summary>
        public double CrossLinkProgressPercent
        {
            get => crossLinkProgressPercent;
            private set => SetProperty(ref crossLinkProgressPercent, value);
        }

        /// <summary>Gets whether the cross-link phase has no countable total yet.</summary>
        public bool CrossLinkIsIndeterminate
        {
            get => crossLinkIsIndeterminate;
            private set => SetProperty(ref crossLinkIsIndeterminate, value);
        }

        /// <summary>Gets the command to import the loaded model vocabulary and BPE merges.</summary>
        public AsyncRelayCommand ImportVocabularyCommand { get; }

        /// <summary>Gets the command to cross-link trusted GCIDE words to the loaded vocabulary.</summary>
        public AsyncRelayCommand CrossLinkGcideCommand { get; }

        /// <summary>Creates a new instance of <see cref="ToolsViewModel"/>.</summary>
        public ToolsViewModel(
            ICoreEngineService engineService,
            IDialogService dialogService,
            IDispatcherService dispatcherService)
        {
            this.engineService = engineService ?? throw new ArgumentNullException(nameof(engineService));
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            this.dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));

            ImportVocabularyCommand = new AsyncRelayCommand(
                ImportVocabularyAsync,
                () => !IsVocabularyImportBusy && this.engineService.IsModelLoaded && this.engineService.IsMutableStorage);
            CrossLinkGcideCommand = new AsyncRelayCommand(
                CrossLinkGcideAsync,
                () => !IsCrossLinkBusy && !IsVocabularyImportBusy && this.engineService.IsModelLoaded && this.engineService.IsMutableStorage);
            engineStateChangedHandler = () =>
                this.dispatcherService.Invoke(() =>
                {
                    ImportVocabularyCommand.RaiseCanExecuteChanged();
                    CrossLinkGcideCommand.RaiseCanExecuteChanged();
                });
            this.engineService.StateChanged += engineStateChangedHandler;

            StatusLog = new StatusLogViewModel(dialogService);
            TopicSelection = new TopicSelectionViewModel(engineService);
            _ = TopicSelection.RefreshCatalogAsync();

            FileImport = new FileImportViewModel(engineService, dialogService, dispatcherService, TopicSelection)
            {
                OnLogOutput = msg => StatusLog.Append(msg)
            };

            DirectIngestion = new DirectIngestionViewModel(engineService, dialogService, dispatcherService, TopicSelection)
            {
                OnLogOutput = msg => StatusLog.Append(msg)
            };

            Checkpoint = new CheckpointViewModel(engineService, dialogService, dispatcherService)
            {
                OnLogOutput = msg => StatusLog.Append(msg)
            };

            StagingReview = new StagingReviewViewModel(engineService, TopicSelection)
            {
                OnLogOutput = msg => StatusLog.Append(msg)
            };
            _ = StagingReview.RefreshAsync();
        }

        /// <summary>Detaches service event handlers when the Tools window closes.</summary>
        public void Dispose()
        {
            engineService.StateChanged -= engineStateChangedHandler;
            GC.SuppressFinalize(this);
        }

        private async Task ImportVocabularyAsync(CancellationToken cancellationToken)
        {
            IsVocabularyImportBusy = true;
            VocabularyImportStatus = "Importing loaded .a12 vocabulary and BPE merges...";
            VocabularyImportProgressPercent = 0;
            VocabularyImportIsIndeterminate = true;
            bool activeOperation = true;
            var progress = new Progress<A12VocabImportProgress>(report =>
            {
                dispatcherService.Invoke(() =>
                {
                    if (activeOperation)
                    {
                        string total = report.Total > 0 ? $"/{report.Total:N0}" : string.Empty;
                        VocabularyImportStatus = $"Importing {report.Phase}: {report.Completed:N0}{total}...";
                        VocabularyImportIsIndeterminate = report.Total <= 0;
                        if (report.Total > 0)
                            VocabularyImportProgressPercent = Math.Clamp(100.0 * report.Completed / report.Total, 0, 100);
                    }
                });
            });

            try
            {
                A12VocabImportResult result = await engineService.ImportLoadedModelVocabularyAsync(progress, cancellationToken);
                activeOperation = false;
                await dispatcherService.InvokeAsync(() =>
                {
                    VocabularyImportStatus = $"Imported {result.TokenCount:N0} tokens " +
                                             $"({result.TokensAdded:N0} added, {result.TokensReused:N0} reused), " +
                                             $"{result.MergeCount:N0} merges ({result.LinksAdded:N0} links added, " +
                                             $"{result.LinksSkipped:N0} skipped).";
                    VocabularyImportProgressPercent = 100;
                    VocabularyImportIsIndeterminate = false;
                    StatusLog.Append(VocabularyImportStatus);
                });
            }
            catch (OperationCanceledException)
            {
                activeOperation = false;
                VocabularyImportStatus = "Vocabulary import cancelled; completed graph additions remain and a rerun is safe.";
                throw;
            }
            catch (Exception ex)
            {
                activeOperation = false;
                VocabularyImportStatus = $"Vocabulary import failed: {ex.Message}";
                dialogService.ShowError(VocabularyImportStatus);
            }
            finally
            {
                IsVocabularyImportBusy = false;
                CrossLinkGcideCommand.RaiseCanExecuteChanged();
            }
        }

        private async Task CrossLinkGcideAsync(CancellationToken cancellationToken)
        {
            IsCrossLinkBusy = true;
            CrossLinkStatus = "Cross-linking GCIDE words to the loaded .a12 vocabulary...";
            CrossLinkProgressPercent = 0;
            CrossLinkIsIndeterminate = true;
            bool activeOperation = true;
            var progress = new Progress<GcideA12CrossLinkProgress>(report =>
            {
                dispatcherService.Invoke(() =>
                {
                    if (!activeOperation) return;
                    string total = report.Total > 0 ? $"/{report.Total:N0}" : string.Empty;
                    CrossLinkStatus = $"Cross-linking {report.Phase}: {report.Completed:N0}{total}...";
                    CrossLinkIsIndeterminate = report.Total <= 0;
                    if (report.Total > 0)
                        CrossLinkProgressPercent = Math.Clamp(100.0 * report.Completed / report.Total, 0, 100);
                });
            });

            try
            {
                GcideA12CrossLinkResult result = await engineService.CrossLinkGcideVocabularyAsync(progress, cancellationToken);
                activeOperation = false;
                await dispatcherService.InvokeAsync(() =>
                {
                    CrossLinkStatus = result.GcideWordCount == 0
                        ? "No trusted GCIDE words were found in the current graph."
                        : $"Cross-linked {result.GcideWordCount:N0} GCIDE words: " +
                          $"{result.ExactMatches:N0} exact, {result.VariantMatches:N0} variant, " +
                          $"{result.SubwordLinks:N0} subword links ({result.SkippedLinks:N0} skipped).";
                    CrossLinkProgressPercent = 100;
                    CrossLinkIsIndeterminate = false;
                    StatusLog.Append(CrossLinkStatus);
                });
            }
            catch (OperationCanceledException)
            {
                activeOperation = false;
                CrossLinkStatus = "GCIDE cross-link cancelled; completed graph additions remain and a rerun is safe.";
                throw;
            }
            catch (Exception ex)
            {
                activeOperation = false;
                CrossLinkStatus = $"GCIDE cross-link failed: {ex.Message}";
                dialogService.ShowError(CrossLinkStatus);
            }
            finally
            {
                IsCrossLinkBusy = false;
                ImportVocabularyCommand.RaiseCanExecuteChanged();
            }
        }
    }
}
