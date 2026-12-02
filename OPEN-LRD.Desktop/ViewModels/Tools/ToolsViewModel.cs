using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.ViewModels.Tools
{
    /// <summary>
    /// Master ViewModel for the Tools window, orchestrating provenance attribution, file import, direct staging, and v4 checkpoints.
    /// </summary>
    public class ToolsViewModel : ObservableObject
    {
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

        /// <summary>Creates a new instance of <see cref="ToolsViewModel"/>.</summary>
        public ToolsViewModel(
            ICoreEngineService engineService,
            IDialogService dialogService,
            IDispatcherService dispatcherService)
        {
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
    }
}
