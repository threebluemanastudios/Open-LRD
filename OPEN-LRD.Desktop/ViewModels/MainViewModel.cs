using System;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.ViewModels
{
    /// <summary>
    /// ViewModel for the main application launcher window and engine status telemetry.
    /// </summary>
    public class MainViewModel : ObservableObject
    {
        private readonly ICoreEngineService engineService;
        private readonly INavigationService navigationService;
        private readonly IDialogService dialogService;
        private readonly IDispatcherService dispatcherService;

        private string statusMessage = "Welcome to OPEN-LRD, the Open-Source Large Relational Database Model";
        private bool isInitialized;
        private bool enableOutputGate = true;
        private long graphEpoch;
        private int trustedNodeCount;
        private int untrustedNodeCount;
        private int trustedLinkCount;
        private string storageMode = "Uninitialized";
        private string outputGateStatus = "Not Loaded";
        private string loadedModelStatus = "No .a12 model loaded";
        private int storeWarningsCount;
        private bool isBusy;

        /// <summary>Gets the current status message displayed on the welcome banner.</summary>
        public string StatusMessage
        {
            get => statusMessage;
            private set => SetProperty(ref statusMessage, value);
        }

        /// <summary>Gets whether the core engine is initialized and ready.</summary>
        public bool IsInitialized
        {
            get => isInitialized;
            private set
            {
                if (SetProperty(ref isInitialized, value))
                {
                    NotifyCommandsCanExecuteChanged();
                }
            }
        }

        /// <summary>
        /// Gets or sets whether Launch Core automatically computes and verifies <c>output-gate.json</c>
        /// so <c>OutputGate</c> is active by default, or falls back to un-gated initialization when unchecked.
        /// </summary>
        public bool EnableOutputGate
        {
            get => enableOutputGate;
            set => SetProperty(ref enableOutputGate, value);
        }

        /// <summary>Gets the current graph epoch sequence number.</summary>
        public long GraphEpoch
        {
            get => graphEpoch;
            private set => SetProperty(ref graphEpoch, value);
        }

        /// <summary>Gets the total count of trusted nodes.</summary>
        public int TrustedNodeCount
        {
            get => trustedNodeCount;
            private set => SetProperty(ref trustedNodeCount, value);
        }

        /// <summary>Gets the total count of untrusted staged nodes.</summary>
        public int UntrustedNodeCount
        {
            get => untrustedNodeCount;
            private set => SetProperty(ref untrustedNodeCount, value);
        }

        /// <summary>Gets the total count of trusted links.</summary>
        public int TrustedLinkCount
        {
            get => trustedLinkCount;
            private set => SetProperty(ref trustedLinkCount, value);
        }

        /// <summary>Gets the current core storage mode (Uninitialized, In-Memory Mutable, Disk-Paged Read-Only, Legacy v1 Read-Only).</summary>
        public string StorageMode
        {
            get => storageMode;
            private set => SetProperty(ref storageMode, value);
        }

        /// <summary>Gets the human-readable status of the reasoning output safety gate.</summary>
        public string OutputGateStatus
        {
            get => outputGateStatus;
            private set => SetProperty(ref outputGateStatus, value);
        }

        /// <summary>Gets the human-readable status of any loaded local .a12 model.</summary>
        public string LoadedModelStatus
        {
            get => loadedModelStatus;
            private set => SetProperty(ref loadedModelStatus, value);
        }

        /// <summary>Gets the count of active warnings from the persistence store.</summary>
        public int StoreWarningsCount
        {
            get => storeWarningsCount;
            private set => SetProperty(ref storeWarningsCount, value);
        }

        /// <summary>Gets whether a background engine lifecycle task is executing.</summary>
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value))
                {
                    NotifyCommandsCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the command to initialize the core engine.</summary>
        public AsyncRelayCommand LaunchCoreCommand { get; }

        /// <summary>Gets the command to reset the core engine state.</summary>
        public AsyncRelayCommand ResetCoreCommand { get; }

        /// <summary>Gets the command to open the Tools window.</summary>
        public RelayCommand OpenToolsCommand { get; }

        /// <summary>Gets the command to open the 3D Graph Visualizer.</summary>
        public RelayCommand OpenVisualizerCommand { get; }

        /// <summary>Gets the command to open the decoupled Graph Lattice snapshot viewer.</summary>
        public RelayCommand OpenGraphLatticeViewerCommand { get; }

        /// <summary>Gets the command to open the NLP &amp; Reasoning Workbench.</summary>
        public RelayCommand OpenWorkbenchCommand { get; }

        /// <summary>Gets the command to refresh engine telemetry metrics.</summary>
        public RelayCommand RefreshTelemetryCommand { get; }

        /// <summary>Creates a new instance of <see cref="MainViewModel"/>.</summary>
        public MainViewModel(
            ICoreEngineService engineService,
            INavigationService navigationService,
            IDialogService dialogService,
            IDispatcherService dispatcherService)
        {
            this.engineService = engineService ?? throw new ArgumentNullException(nameof(engineService));
            this.navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            this.dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));

            LaunchCoreCommand = new AsyncRelayCommand(LaunchCoreAsync, () => !IsInitialized && !IsBusy);
            ResetCoreCommand = new AsyncRelayCommand(ResetCoreAsync, () => IsInitialized && !IsBusy);

            OpenToolsCommand = new RelayCommand(
                () =>
                {
                    this.navigationService.OpenToolsWindow();
                    RefreshTelemetry();
                },
                () => IsInitialized && !IsBusy);

            OpenVisualizerCommand = new RelayCommand(
                () => this.navigationService.OpenVisualizerWindow(),
                () => IsInitialized && !IsBusy);

            OpenGraphLatticeViewerCommand = new RelayCommand(
                () => this.navigationService.OpenGraphLatticeViewerWindow(),
                () => IsInitialized && !IsBusy);

            OpenWorkbenchCommand = new RelayCommand(
                () => this.navigationService.OpenWorkbenchWindow(),
                () => IsInitialized && !IsBusy);

            RefreshTelemetryCommand = new RelayCommand(RefreshTelemetry);

            this.engineService.StateChanged += () =>
            {
                if (!IsBusy)
                {
                    this.dispatcherService.Invoke(RefreshTelemetry);
                }
            };

            RefreshTelemetry();
        }

        private async Task LaunchCoreAsync(CancellationToken cancellationToken)
        {
            IsBusy = true;
            StatusMessage = EnableOutputGate
                ? "Initializing Core Engine & Verifying Output Safety Gate..."
                : "Initializing Core Engine (Un-gated Fallback Mode)...";

            try
            {
                await engineService.InitializeCoreAsync(EnableOutputGate, null, cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    StatusMessage = "Core Running";
                });
            }
            catch (Exception ex)
            {
                StatusMessage = $"Core Initialization Failed: {ex.Message}";
                dialogService.ShowError($"Error initializing core engine: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
                RefreshTelemetry();
                NotifyCommandsCanExecuteChanged();
            }
        }

        private async Task ResetCoreAsync(CancellationToken cancellationToken)
        {
            bool confirm = dialogService.ShowConfirmation(
                "Resetting the Core will clear all registries, graph indexes, OutputGate state, and uncommitted staging data. Are you sure?",
                "Confirm Core Reset");

            if (!confirm)
            {
                return;
            }

            IsBusy = true;
            StatusMessage = "Resetting Core Engine...";

            try
            {
                await engineService.ResetCoreAsync(cancellationToken);
                await dispatcherService.InvokeAsync(() =>
                {
                    StatusMessage = "Core Reset Complete. Ready to launch.";
                });
            }
            catch (Exception ex)
            {
                StatusMessage = $"Reset Failed: {ex.Message}";
                dialogService.ShowError($"Error resetting core: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
                RefreshTelemetry();
                NotifyCommandsCanExecuteChanged();
            }
        }

        private void NotifyCommandsCanExecuteChanged()
        {
            LaunchCoreCommand?.RaiseCanExecuteChanged();
            ResetCoreCommand?.RaiseCanExecuteChanged();
            OpenToolsCommand?.RaiseCanExecuteChanged();
            OpenVisualizerCommand?.RaiseCanExecuteChanged();
            OpenGraphLatticeViewerCommand?.RaiseCanExecuteChanged();
            OpenWorkbenchCommand?.RaiseCanExecuteChanged();
        }

        /// <summary>Updates telemetry properties from the engine service.</summary>
        public void RefreshTelemetry()
        {
            IsInitialized = engineService.IsInitialized;
            GraphEpoch = engineService.CurrentGraphEpoch;
            TrustedNodeCount = engineService.TrustedNodeCount;
            UntrustedNodeCount = engineService.UntrustedNodeCount;
            TrustedLinkCount = engineService.TrustedLinkCount;
            StorageMode = engineService.StorageMode;
            OutputGateStatus = engineService.OutputGateLoaded
                ? "Active (Verified)"
                : (IsInitialized ? "Fallback (Un-gated)" : "Not Loaded");
            LoadedModelStatus = engineService.LoadedModelSummary;
            StoreWarningsCount = engineService.StoreWarnings.Count;
        }
    }
}
