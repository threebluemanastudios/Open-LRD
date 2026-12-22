using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Foundations;
using OPEN_LRD.Gcide_Importer;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Persistence;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Consensus;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Safety;
using OPEN_LRD.Reasoning.Tools;
using OPEN_LRD.Skills;
using OPEN_LRD.Tools;

namespace OPEN_LRD.Desktop.Services
{
    /// <summary>
    /// Production implementation of <see cref="ICoreEngineService"/> wrapping <see cref="LRD_Core.Instance"/>,
    /// <see cref="MathFunctionDispatcher"/>, <see cref="ExpressionParser"/>, and <see cref="RcDecoder"/>.
    /// </summary>
    public class CoreEngineService : ICoreEngineService
    {
        private readonly object modelSync = new();
        private WeightModel? loadedWeightModel;
        private ModelWeightInspector? loadedModelWeightInspector;
        private Dictionary<Guid, int>? loadedModelTokenWordIds;
        private OPEN_LRD.Reasoning.Inference.Decoder? loadedDecoder;
        private ByteLevelTokenizer? loadedTokenizer;
        private string? loadedModelPath;
        private string? loadedAdapterPath;
        private readonly object liveSessionSync = new();
        // The loaded Decoder and its KV sequence are not thread-safe, so only one inference run may use
        // them at a time. RcReasoningViewModel and DirectPromptViewModel each track only their own IsBusy,
        // so this engine-level gate is what actually serializes them.
        private readonly SemaphoreSlim inferenceGate = new SemaphoreSlim(1, 1);
        private bool liveSessionActive;
        private int activeInferenceUsers;
        private int modelMaintenanceUsers;
        private TokenStepSession? liveStepSession;
        private ByteLevelTokenizer? liveSessionTokenizer;
        private WeightModel? liveSessionWeightModel;
        private string? liveSessionPromptText;
        private LiveReasoningOptionsDto? liveSessionOptions;

        /// <inheritdoc/>
        public event Action? StateChanged;

        /// <summary>Optional test seam allowing deterministic fake models to run through <see cref="RunRcInferenceAsync"/> without a 4 GB file.</summary>
        internal (ILocalModel Model, IRcTokenizer Tokenizer)? TestModelOverride { get; set; }

        private readonly object visualizerIndexSync = new();
        private VisualizerGraphIndex? visualizerIndex;

        private void NotifyStateChanged()
        {
            lock (visualizerIndexSync)
            {
                visualizerIndex = null;
            }
            StateChanged?.Invoke();
        }

        private static string NormalizePrompt(string? text) =>
            string.IsNullOrWhiteSpace(text)
                ? string.Empty
                : text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

        private const string ExpectedToolAllowlistSha256 = "2bb37c72ed3ee6b8443939ed37aa7765bc86f2785e5b84734e9dc000431ab693";
        /// <summary>
        /// SHA-256 of the shipped <c>output-gate.json</c>. The same pin is held by <c>tools/QualityGate</c> and the
        /// shipped-config test; all copies must be updated together whenever the gate rules change.
        /// </summary>
        internal const string ExpectedOutputGateSha256 = "df17540567ad8bd5f9a3e7997bce1d3e3533843dcf1b6eff4b7368152932f325";
        private const long MaterializeMemoryReserveBytes = 2L * 1024 * 1024 * 1024;

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatusEx
        {
            public uint Length;
            public uint MemoryLoad;
            public ulong TotalPhys;
            public ulong AvailPhys;
            public ulong TotalPageFile;
            public ulong AvailPageFile;
            public ulong TotalVirtual;
            public ulong AvailVirtual;
            public ulong AvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

        private sealed class InlineProgress<T> : IProgress<T>
        {
            private readonly Action<T> report;

            internal InlineProgress(Action<T> report) => this.report = report;

            public void Report(T value) => report(value);
        }

        private static LRD_Core Core => LRD_Core.Instance;

        private static IProgress<DiskStoreProgress>? MapStoreProgress(IProgress<StoreOperationProgressDto>? progress) =>
            progress is null
                ? null
                : new Progress<DiskStoreProgress>(update =>
                    progress.Report(new StoreOperationProgressDto(update.Percent, update.Stage)));

        private static IProgress<A12ModelLoadProgress>? MapModelLoadProgress(IProgress<A12ModelLoadProgressDto>? progress) =>
            progress is null
                ? null
                : new Progress<A12ModelLoadProgress>(update =>
                    progress.Report(new A12ModelLoadProgressDto(update.Percent, update.Stage)));

        /// <inheritdoc/>
        public bool IsInitialized => Core.initialized;

        /// <inheritdoc/>
        public long CurrentGraphEpoch => IsInitialized ? Core.CurrentGraphEpoch : 0;

        /// <inheritdoc/>
        public int TrustedNodeCount => IsInitialized ? Core.GetTrustedNodeCount() : 0;

        /// <inheritdoc/>
        public int UntrustedNodeCount => IsInitialized ? Core.GetUntrustedNodeCount() : 0;

        /// <inheritdoc/>
        public int TrustedLinkCount => IsInitialized ? Core.GetTrustedLinkCount() : 0;

        /// <inheritdoc/>
        public bool OutputGateLoaded => Core.OutputGateLoaded;

        /// <inheritdoc/>
        public string StorageMode
        {
            get
            {
                if (!IsInitialized) return "Uninitialized";
                if (Core.IsLegacyDiskStoreReadOnly) return "Legacy v1 Read-Only";
                var diag = Core.GetDiskStoreDiagnostics();
                if (diag is not null && diag.IsPagedReadOnly) return "Disk-Paged Read-Only";
                return "In-Memory Mutable";
            }
        }

        /// <inheritdoc/>
        public bool IsMutableStorage => IsInitialized && StorageMode == "In-Memory Mutable";

        /// <inheritdoc/>
        public bool IsModelLoaded
        {
            get
            {
                lock (modelSync)
                {
                    return loadedWeightModel is not null || TestModelOverride is not null;
                }
            }
        }

        /// <inheritdoc/>
        public string LoadedModelSummary
        {
            get
            {
                lock (modelSync)
                {
                    if (TestModelOverride is not null)
                    {
                        return "Test Model Override Active";
                    }

                    if (loadedWeightModel is null)
                    {
                        return "No .a12 model loaded";
                    }

                    string name = Path.GetFileName(loadedModelPath) ?? "model.a12";
                    var cfg = loadedWeightModel.Weights.Config;
                    string lora = loadedAdapterPath is not null ? $" + LoRA ({Path.GetFileName(loadedAdapterPath)})" : string.Empty;
                    return $"{name} ({cfg.Layers}L, Vocab {cfg.Vocab:N0}){lora}";
                }
            }
        }

        /// <inheritdoc/>
        public IReadOnlyList<string> StoreWarnings => Core.StoreWarnings;

        /// <inheritdoc/>
        public bool HasActiveLiveReasoningSession
        {
            get
            {
                lock (modelSync)
                {
                    return liveSessionActive;
                }
            }
        }

        private void BeginModelInference(CancellationToken cancellationToken)
        {
            // Serialize inference runs: wait for any other run (RC or Direct Prompt) to finish. The wait is
            // cancellable, so a canceled queued run never touches the decoder.
            inferenceGate.Wait(cancellationToken);
            try
            {
                lock (modelSync)
                {
                    if (liveSessionActive)
                    {
                        throw new InvalidOperationException(
                            "Close the live reasoning session before running Direct Prompt or RC inference on the loaded model.");
                    }
                    if (modelMaintenanceUsers > 0)
                    {
                        throw new InvalidOperationException("The loaded model is being loaded or reconfigured. Wait for that operation to finish.");
                    }
                    activeInferenceUsers++;
                }
            }
            catch
            {
                inferenceGate.Release();
                throw;
            }
        }

        private void EndModelInference()
        {
            lock (modelSync)
            {
                activeInferenceUsers--;
            }
            inferenceGate.Release();
        }

        private void BeginModelMaintenance(string operation)
        {
            lock (modelSync)
            {
                if (liveSessionActive || activeInferenceUsers > 0 || modelMaintenanceUsers > 0)
                {
                    throw new InvalidOperationException(
                        $"{operation} cannot run while the loaded model is in use. Wait for generation to finish or close the live reasoning session.");
                }
                modelMaintenanceUsers++;
            }
        }

        private void EndModelMaintenance()
        {
            lock (modelSync)
            {
                modelMaintenanceUsers--;
            }
        }

        /// <inheritdoc/>
        public Task InitializeCoreAsync(
            bool enableOutputGate = true,
            string? expectedOutputGateSha256 = null,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!enableOutputGate)
                {
                    Core.InitializeCore();
                    NotifyStateChanged();
                    return;
                }

                string gatePath = ResolveOutputGatePath();
                // Without a caller-supplied pin the shipped-file pin is used. It is never derived from the file
                // being validated, so a tampered gate file cannot vouch for itself.
                string sha256 = !string.IsNullOrWhiteSpace(expectedOutputGateSha256)
                    ? expectedOutputGateSha256.Trim()
                    : ExpectedOutputGateSha256;

                Core.InitializeCoreWithOutputGate(gatePath, sha256);
                NotifyStateChanged();
            }, cancellationToken);
        }

        private static string ResolveOutputGatePath()
        {
            string baseCandidate = Path.Combine(AppContext.BaseDirectory, LRD_Core.OutputGateConfigFileName);
            if (File.Exists(baseCandidate))
            {
                return baseCandidate;
            }

            string? dir = AppContext.BaseDirectory;
            while (dir is not null)
            {
                string repoCandidate = Path.Combine(dir, "OPEN-LRD", "Config", LRD_Core.OutputGateConfigFileName);
                if (File.Exists(repoCandidate))
                {
                    return repoCandidate;
                }
                dir = Path.GetDirectoryName(dir);
            }

            throw new FileNotFoundException(
                $"Could not find '{LRD_Core.OutputGateConfigFileName}' in '{AppContext.BaseDirectory}'. Uncheck 'Enable Output Safety Gate' to initialize without RC gating.",
                baseCandidate);
        }

        private static string ResolveToolAllowlistPath()
        {
            const string fileName = "tool-allowlist.json";
            string baseCandidate = Path.Combine(AppContext.BaseDirectory, fileName);
            if (File.Exists(baseCandidate)) return baseCandidate;

            string? dir = AppContext.BaseDirectory;
            while (dir is not null)
            {
                string repoCandidate = Path.Combine(dir, "OPEN-LRD", "Config", fileName);
                if (File.Exists(repoCandidate)) return repoCandidate;
                dir = Path.GetDirectoryName(dir);
            }
            throw new FileNotFoundException($"Could not find '{fileName}'.", baseCandidate);
        }

        private static ToolRunner LoadKnowledgeTools(bool enableStageTools, bool enableTrustTools,
            bool enableScratchpadTool, bool includeGeneralTools, bool enableCodingWrites, out IDisposable? trustScope)
        {
            byte[] bytes = File.ReadAllBytes(ResolveToolAllowlistPath());
            var registered = new HashSet<string>(
                MathFunctionDispatcher.GetFunctionCapabilities().Select(capability => capability.FunctionKey),
                StringComparer.Ordinal);
            ToolAllowlist allowlist = ToolAllowlist.Load(bytes, ExpectedToolAllowlistSha256, registered);
            if (includeGeneralTools)
            {
                if (!enableScratchpadTool) allowlist = allowlist.Excluding("ScratchpadSkills.Stage");
            }
            else if (enableScratchpadTool)
            {
                allowlist = allowlist.Only("ScratchpadSkills.Stage");
            }
            SimSkills.Load(AppContext.BaseDirectory);
            bool stageEnabled = enableStageTools || enableTrustTools;
            if (!enableTrustTools)
            {
                trustScope = null;
                return new ToolRunner(allowlist, new DictionaryToolPolicy(stageEnabled, enableTrustTools: false, enableCodingWrites));
            }

            string auditPath = Path.Combine(AppContext.BaseDirectory, "trust-audit.jsonl");
            var service = new TrustPromotionService(
                new ExternalModelClient(),
                ConsensusDefaults.GatewayFreePair,
                new TrustPromotionAuditLog(auditPath).Append,
                ConfirmTrustPromotion);
            service.BeginRun();
            trustScope = DictionaryTrustGate.UseHandler((kind, id) =>
                Task.Run(() => service.PromoteAsync(kind, id)).GetAwaiter().GetResult());
            return new ToolRunner(allowlist, new DictionaryToolPolicy(enableStageTools: true, enableTrustTools: true, enableCodingWrites));
        }

        private static bool ConfirmTrustPromotion(string claim)
        {
            System.Windows.Application? application = System.Windows.Application.Current;
            if (application is null) return false;
            string bounded = claim.Length <= 600 ? claim : claim[..600];
            return application.Dispatcher.Invoke(() =>
                System.Windows.MessageBox.Show(
                    "The two consensus models did not both approve this promotion.\n\n" + bounded +
                    "\n\nPromote it as trusted using operator confirmation?",
                    "OPEN-LRD trust confirmation",
                    System.Windows.MessageBoxButton.YesNo,
                    System.Windows.MessageBoxImage.Warning) == System.Windows.MessageBoxResult.Yes);
        }

        private static string BuildEffectivePrompt(string prompt, RcRunOptionsDto options, PromptTemplateEntry template)
        {
            var builder = new StringBuilder(prompt);
            if (options.GroundWithCoreKnowledge)
            {
                string context = new KnowledgeRetriever(Core).Retrieve(
                    prompt, options.IncludeUntrustedStagedText);
                if (!string.IsNullOrWhiteSpace(context))
                {
                    builder.Insert(0, "Core knowledge context (trust labels are authoritative):\n" + context + "\n");
                }
            }
            if ((options.EnableKnowledgeTools || options.EnableStageTools || options.EnableTrustTools) &&
                !template.ReasoningPrompt.Contains(PromptTemplates.ToolInstruction, StringComparison.Ordinal))
            {
                builder.Append("\n\n").Append(PromptTemplates.ToolInstruction);
            }
            if (options.EnableStageTools &&
                !builder.ToString().Contains(PromptTemplates.StageToolInstruction, StringComparison.Ordinal))
            {
                builder.Append("\n\n").Append(PromptTemplates.StageToolInstruction);
            }
            if (options.EnableTrustTools &&
                !builder.ToString().Contains(PromptTemplates.TrustToolInstruction, StringComparison.Ordinal))
            {
                builder.Append("\n\n").Append(PromptTemplates.TrustToolInstruction);
            }
            if (options.EnableCodingTools &&
                !builder.ToString().Contains(PromptTemplates.CodingToolInstruction, StringComparison.Ordinal))
            {
                builder.Append("\n\n").Append(PromptTemplates.CodingToolInstruction);
            }
            if (options.EnableScratchpadTool &&
                !builder.ToString().Contains(PromptTemplates.ScratchpadToolInstruction, StringComparison.Ordinal))
            {
                builder.Append("\n\n").Append(PromptTemplates.ScratchpadToolInstruction);
            }
            if (options.EnableCodingWrites &&
                !builder.ToString().Contains(PromptTemplates.CodingWriteToolInstruction, StringComparison.Ordinal))
            {
                builder.Append("\n\n").Append(PromptTemplates.CodingWriteToolInstruction);
            }
            return builder.ToString();
        }

        private static string BuildEffectivePrompt(string prompt, DirectPromptOptionsDto options)
        {
            if (!options.GroundWithCoreKnowledge) return prompt;
            string context = new KnowledgeRetriever(Core).Retrieve(
                prompt, options.IncludeUntrustedStagedText);
            return string.IsNullOrWhiteSpace(context)
                ? prompt
                : "Core knowledge context (trust labels are authoritative):\n" + context + "\n" + prompt;
        }

        /// <inheritdoc/>
        public Task ResetCoreAsync(CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                Core.ResetCore();
                NotifyStateChanged();
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<IReadOnlyList<SourceSummaryDto>> GetProvenanceCatalogAsync(CancellationToken cancellationToken = default)
        {
            return Task.Run<IReadOnlyList<SourceSummaryDto>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsInitialized) return Array.Empty<SourceSummaryDto>();

                var sourceNodes = Core.GetTrustedNodes(NodeTargetKind.Source);
                var result = new List<SourceSummaryDto>();

                foreach (var srcNode in sourceNodes)
                {
                    var srcBox = Core.GetTrustedSourceBox(srcNode.TargetID);
                    if (srcBox is null) continue;

                    var groups = new List<GroupSummaryDto>();
                    foreach (Guid groupId in srcBox.GetGroupingIDs() ?? new List<Guid>())
                    {
                        var grpBox = Core.GetTrustedGroupBox(groupId);
                        if (grpBox is not null)
                        {
                            groups.Add(new GroupSummaryDto(
                                groupId,
                                grpBox.GetGroupingName() ?? groupId.ToString("N")[..8],
                                grpBox.GetSentenceCount()));
                        }
                    }

                    result.Add(new SourceSummaryDto(
                        srcNode.TargetID,
                        srcBox.GetSourceName() ?? srcNode.TargetID.ToString("N")[..8],
                        groups));
                }

                return result;
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task StreamCheckpointsAsync(string directoryPath, CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                Core.StreamTrustedDictionariesToDisk(directoryPath, replaceExisting: false,
                    progress: MapStoreProgress(progress));
                progress?.Report(new StoreOperationProgressDto(100, "Checkpoint export complete"));
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task ImportCheckpointAsync(
            string directoryPath,
            bool replaceExisting = true,
            bool incomingLayoutWins = false,
            CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var pref = incomingLayoutWins ? LayoutOptionsMergePreference.IncomingWins : LayoutOptionsMergePreference.BaseWins;
                Core.StreamTrustedDictionariesFromDisk(directoryPath, replaceExisting, preloadAllIntoMemory: true,
                    maxCachedRecordsPerPartition: 128, pref, MapStoreProgress(progress));
                progress?.Report(new StoreOperationProgressDto(100, "Checkpoint import complete"));
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task OpenDiskStoreAsync(string directoryPath, CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                Core.OpenDiskStore(directoryPath, progress: MapStoreProgress(progress));
                progress?.Report(new StoreOperationProgressDto(100, "Disk store opened"));
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<DiskStoreMaterializeEstimateDto> GetMaterializeEstimateAsync(CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                DiskStoreMaterializeEstimate estimate = Core.EstimateMaterialize();
                long currentWorkingSet = Process.GetCurrentProcess().WorkingSet64;
                long memoryLimitBytes = ResolveMaterializeMemoryLimitBytes(currentWorkingSet);
                long estimatedProcessPeak = estimate.EstimatedPeakBytes > long.MaxValue - currentWorkingSet
                    ? long.MaxValue
                    : currentWorkingSet + estimate.EstimatedPeakBytes;
                bool fitsBudget = memoryLimitBytes <= 0 || estimatedProcessPeak <= memoryLimitBytes;
                return new DiskStoreMaterializeEstimateDto(
                    estimate.FormatVersion,
                    estimate.TotalRecords,
                    estimate.TotalDataBytes,
                    estimate.EstimatedPeakBytes,
                    estimatedProcessPeak,
                    memoryLimitBytes,
                    fitsBudget,
                    estimate.HasPersistedPresentations);
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task MaterializeDiskStoreAsync(
            CancellationToken cancellationToken = default,
            IProgress<DiskStoreMaterializeProgressDto>? progress = null,
            IProgress<StoreOperationProgressDto>? storeProgress = null)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                long currentWorkingSet = Process.GetCurrentProcess().WorkingSet64;
                long memoryLimitBytes = ResolveMaterializeMemoryLimitBytes(currentWorkingSet);
                DiskStoreMaterializeEstimate estimate = Core.EstimateMaterialize();
                string storePath = Core.GetDiskStoreDiagnostics()?.StorePath ?? "(attached store)";
                StoreOperationLogger.Write(
                    $"materialize: start store='{storePath}' records={estimate.TotalRecords:N0} " +
                    $"storeBytes={estimate.TotalDataBytes:N0} estimatedAdditional={estimate.EstimatedPeakBytes:N0} " +
                    $"workingSet={currentWorkingSet:N0} memoryLimit={memoryLimitBytes:N0} " +
                    $"persistedPresentations={estimate.HasPersistedPresentations}");
                Stopwatch timer = Stopwatch.StartNew();
                string? lastPhase = null;
                InlineProgress<DiskStoreMaterializeProgress> coreProgress = new(coreProgress =>
                {
                    if (!string.Equals(lastPhase, coreProgress.Phase, StringComparison.Ordinal))
                    {
                        lastPhase = coreProgress.Phase;
                        StoreOperationLogger.Write(
                            $"materialize: phase='{coreProgress.Phase}' completed={coreProgress.CompletedRecords:N0} " +
                            $"total={coreProgress.TotalRecords:N0} workingSet={coreProgress.WorkingSetBytes:N0}");
                    }
                    try
                    {
                        progress?.Report(new DiskStoreMaterializeProgressDto(
                            coreProgress.Phase, coreProgress.CompletedRecords, coreProgress.TotalRecords));
                    }
                    catch
                    {
                    }
                });
                DiskStoreMaterializeOptions options = new()
                {
                    CancellationToken = cancellationToken,
                    MemoryLimitBytes = memoryLimitBytes > 0 ? memoryLimitBytes : null,
                    Progress = coreProgress
                };
                try
                {
                    Core.MaterializeDiskStore(options, MapStoreProgress(storeProgress));
                    timer.Stop();
                    storeProgress?.Report(new StoreOperationProgressDto(100, "Materialize complete"));
                    StoreOperationLogger.Write(
                        $"materialize: complete elapsedMs={timer.ElapsedMilliseconds} " +
                        $"workingSet={Process.GetCurrentProcess().WorkingSet64:N0}");
                }
                catch (OperationCanceledException)
                {
                    timer.Stop();
                    StoreOperationLogger.Write(
                        $"materialize: canceled elapsedMs={timer.ElapsedMilliseconds} " +
                        $"workingSet={Process.GetCurrentProcess().WorkingSet64:N0}");
                    throw;
                }
                catch (Exception exception)
                {
                    timer.Stop();
                    StoreOperationLogger.Write(
                        $"materialize: failed elapsedMs={timer.ElapsedMilliseconds} " +
                        $"workingSet={Process.GetCurrentProcess().WorkingSet64:N0} " +
                        $"error={exception.GetType().Name}: {exception.Message}");
                    throw;
                }
            }, cancellationToken);
        }

        private static long ResolveMaterializeMemoryLimitBytes(long currentWorkingSet)
        {
            string? overrideValue = Environment.GetEnvironmentVariable("OPEN_LRD_MATERIALIZE_MEMORY_LIMIT_MB");
            if (!string.IsNullOrWhiteSpace(overrideValue) &&
                long.TryParse(overrideValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out long megabytes) &&
                megabytes > 0)
            {
                return megabytes > long.MaxValue / (1024 * 1024) ? long.MaxValue : megabytes * 1024 * 1024;
            }

            if (!OperatingSystem.IsWindows()) return 0;
            MemoryStatusEx status = new() { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (!GlobalMemoryStatusEx(ref status)) return 0;

            long available = status.AvailPhys > long.MaxValue ? long.MaxValue : (long)status.AvailPhys;
            long total = status.TotalPhys > long.MaxValue ? long.MaxValue : (long)status.TotalPhys;
            long headroom = Math.Max(0, available - MaterializeMemoryReserveBytes);
            long totalCap = total > 0 ? (long)((double)total * 0.75) : 0;
            long cappedHeadroom = Math.Max(0, totalCap - currentWorkingSet);
            long additionalBudget = Math.Min(headroom, cappedHeadroom);
            if (additionalBudget <= 0) return Math.Max(1, currentWorkingSet);
            return currentWorkingSet <= long.MaxValue - additionalBudget
                ? currentWorkingSet + additionalBudget
                : long.MaxValue;
        }

        /// <inheritdoc/>
        public Task FlushDiskStoreAsync(CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                Core.FlushTrustedDiskStore(MapStoreProgress(progress));
                progress?.Report(new StoreOperationProgressDto(100, "Flush complete"));
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task CompactDiskStoreAsync(CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                Core.CompactTrustedDiskStore(MapStoreProgress(progress));
                progress?.Report(new StoreOperationProgressDto(100, "Compact complete"));
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task ValidateDiskStoreAsync(CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                Core.ValidateDiskStore(MapStoreProgress(progress));
                progress?.Report(new StoreOperationProgressDto(100, "Validation complete"));
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task UpgradeLegacyStoreAsync(CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                Core.UpgradeLegacyDiskStore(MapStoreProgress(progress));
                progress?.Report(new StoreOperationProgressDto(100, "Legacy store upgraded"));
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<DiskStoreDiagnosticsDto> GetDiagnosticsAsync(CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                string mode = StorageMode;
                var diag = Core.GetDiskStoreDiagnostics();
                if (diag is null)
                {
                    return new DiskStoreDiagnosticsDto(
                        0,
                        IsInitialized ? TrustedNodeCount : 0,
                        0,
                        0,
                        null,
                        mode,
                        4,
                        null,
                        Array.Empty<PartitionDiagnosticRowDto>());
                }

                long records = 0;
                var partitions = new List<PartitionDiagnosticRowDto>(diag.Partitions.Count);
                foreach (var p in diag.Partitions)
                {
                    records += p.RecordCount;
                    partitions.Add(new PartitionDiagnosticRowDto(p.Partition.ToString(), p.RecordCount, p.DataBytes, p.IndexBytes));
                }

                return new DiskStoreDiagnosticsDto(
                    diag.Partitions.Count,
                    records,
                    diag.CacheHits,
                    diag.CacheMisses,
                    diag.LastValidationError,
                    mode,
                    diag.FormatVersion,
                    diag.StorePath,
                    partitions);
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<IReadOnlyDictionary<string, int>> GetPersistedClusterCountsAsync(CancellationToken cancellationToken = default)
        {
            return Task.Run<IReadOnlyDictionary<string, int>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return IsInitialized
                    ? Core.GetPersistedClusterCounts()
                    : new Dictionary<string, int>(StringComparer.Ordinal);
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<ImportProgressDto> IngestFileTextAsync(
            string filePath,
            ImportOptionsDto options,
            IProgress<ImportProgressDto>? progress = null,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!File.Exists(filePath))
                {
                    throw new FileNotFoundException("The specified file does not exist.", filePath);
                }

                long fileBytes = new FileInfo(filePath).Length;
                long limitBytes = options.MaxFileMegabytes * 1024L * 1024L;
                if (fileBytes > limitBytes)
                {
                    throw new InvalidOperationException($"The file is {fileBytes:N0} bytes, which exceeds the {limitBytes:N0}-byte limit.");
                }

                FileGridDocument gridDoc = Tool_1.ReadFileToCharGridDocument(filePath);
                cancellationToken.ThrowIfCancellationRequested();

                var chunks = new List<string>();
                for (int r = 0; r < gridDoc.RowLengths.Count; r++)
                {
                    int len = gridDoc.RowLengths[r];
                    if (len <= 0) continue;
                    char[] chars = new char[len];
                    for (int c = 0; c < len; c++)
                    {
                        char ch = gridDoc.Characters[r, c];
                        if (ch == '\0' && gridDoc.Encoding == FileGridEncoding.Latin1)
                        {
                            throw new InvalidOperationException("The file appears to be binary and cannot be imported as text.");
                        }
                        chars[c] = ch;
                    }
                    string line = new string(chars).TrimEnd('\r', '\n');
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        chunks.Add(line);
                    }
                }

                bool truncated = chunks.Count > options.MaxChunks;
                int totalToProcess = Math.Min(chunks.Count, options.MaxChunks);

                if (options.IsDryRun)
                {
                    string dryMsg = truncated
                        ? $"Dry run: {totalToProcess} of {chunks.Count} chunk(s) previewed (chunk limit reached)."
                        : $"Dry run: {totalToProcess} chunk(s) previewed ({fileBytes:N0} bytes).";
                    var dryDto = new ImportProgressDto(0, totalToProcess, 0, 0, 0, dryMsg, 100.0);
                    progress?.Report(dryDto);
                    return dryDto;
                }

                if (!IsMutableStorage)
                {
                    throw new InvalidOperationException($"Cannot mutate graph while in '{StorageMode}' mode. Materialize or upgrade the store first.");
                }

                Guid convId = Guid.NewGuid();
                var textRows = new Dictionary<UInt128, string>();
                var symRows = new Dictionary<UInt128, List<Guid>>();
                int ingested = 0;
                int unsupported = 0;
                int failed = 0;

                using (Core.SuspendPresentationRecalculation())
                {
                    for (int i = 0; i < totalToProcess; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string chunk = chunks[i];
                        try
                        {
                            Guid sentenceId = ConversationCodec.StageText(chunk);
                            UInt128 rowKey = (UInt128)(ulong)i;
                            textRows[rowKey] = chunk;
                            symRows[rowKey] = new List<Guid> { sentenceId };
                            ingested++;
                        }
                        catch
                        {
                            failed++;
                        }

                        double pct = totalToProcess > 0 ? ((i + 1) * 100.0) / totalToProcess : 100.0;
                        progress?.Report(new ImportProgressDto(
                            i + 1,
                            totalToProcess,
                            ingested,
                            unsupported,
                            failed,
                            $"Importing chunk {i + 1} of {totalToProcess}...",
                            pct,
                            convId,
                            options.SourceId));
                    }

                    if (textRows.Count > 0)
                    {
                        Guid symConvId = Guid.NewGuid();
                        var convText = new ConversationText(convId, textRows);
                        var convSym = new ConversationSymbolic(symConvId, symRows);
                        Core.AddTextConversation(convText);
                        Core.AddSymbolicConversation(convSym);

                        if (options.GroupId.HasValue)
                        {
                            var grp = Core.GetTrustedGroupBox(options.GroupId.Value);
                            grp?.AddTextConversation(convId, convText);
                            grp?.AddSymbolicConversation(symConvId, convSym);
                        }
                    }
                }

                Core.RecalculateAllNodePresentations();
                NotifyStateChanged();

                string suffix = truncated ? " Chunk limit reached; the file remainder was not imported." : string.Empty;
                string finalStatus = $"Processed {totalToProcess} of {totalToProcess} chunk(s): {ingested} ingested, {unsupported} unsupported, {failed} failed.{suffix}";
                return new ImportProgressDto(totalToProcess, totalToProcess, ingested, unsupported, failed, finalStatus, 100.0, convId, options.SourceId);
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<DirectIngestResultDto> IngestDirectTextAsync(
            string text,
            Guid? topicId = null,
            bool isDryRun = false,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(text))
                {
                    throw new ArgumentException("Input text cannot be empty.", nameof(text));
                }

                if (text.Length > 1000)
                {
                    throw new InvalidOperationException("Direct text exceeds the 1,000 characters limit.");
                }

                List<string> sentences = SplitSentences(text);
                if (isDryRun)
                {
                    return new DirectIngestResultDto(
                        sentences.Count,
                        0,
                        null,
                        null,
                        $"Dry run: {sentences.Count} sentence(s) previewed.");
                }

                if (!IsMutableStorage)
                {
                    throw new InvalidOperationException($"Cannot stage text while in '{StorageMode}' mode. Materialize the store first.");
                }

                Guid convId = Guid.NewGuid();
                var textRows = new Dictionary<UInt128, string>();
                var symRows = new Dictionary<UInt128, List<Guid>>();
                int stagedCount = 0;

                using (Core.SuspendPresentationRecalculation())
                {
                    for (int i = 0; i < sentences.Count; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        Guid sentenceId = ConversationCodec.StageText(sentences[i]);
                        UInt128 key = (UInt128)(ulong)i;
                        textRows[key] = sentences[i];
                        symRows[key] = new List<Guid> { sentenceId };
                        stagedCount++;
                    }

                    if (textRows.Count > 0)
                    {
                        Guid symConvId = Guid.NewGuid();
                        Core.AddTextConversation(new ConversationText(convId, textRows));
                        Core.AddSymbolicConversation(new ConversationSymbolic(symConvId, symRows));
                    }
                }

                Core.RecalculateAllNodePresentations();
                NotifyStateChanged();

                return new DirectIngestResultDto(
                    sentences.Count,
                    stagedCount,
                    convId,
                    topicId,
                    $"{sentences.Count} sentence(s): {stagedCount} ingested.");
            }, cancellationToken);
        }

        private static List<string> SplitSentences(string text)
        {
            var result = new List<string>();
            var current = new StringBuilder();
            foreach (char ch in text)
            {
                if (ch == '\r') continue;
                if (ch == '\n')
                {
                    string line = current.ToString().Trim();
                    if (line.Length > 0) result.Add(line);
                    current.Clear();
                    continue;
                }

                current.Append(ch);
                if (ch is '.' or '!' or '?')
                {
                    string s = current.ToString().Trim();
                    if (s.Length > 0) result.Add(s);
                    current.Clear();
                }
            }

            string tail = current.ToString().Trim();
            if (tail.Length > 0) result.Add(tail);
            return result;
        }

        /// <inheritdoc/>
        public Task<IReadOnlyList<NodeSummaryDto>> SearchNodesAsync(
            string? query = null,
            string? targetKind = null,
            bool includeUntrusted = true,
            int limit = 100,
            CancellationToken cancellationToken = default)
        {
            return Task.Run<IReadOnlyList<NodeSummaryDto>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsInitialized) return Array.Empty<NodeSummaryDto>();

                NodeTargetKind? parsedKind = null;
                if (!string.IsNullOrWhiteSpace(targetKind) &&
                    !string.Equals(targetKind, "All", StringComparison.OrdinalIgnoreCase) &&
                    Enum.TryParse<NodeTargetKind>(targetKind, ignoreCase: true, out var kindVal))
                {
                    parsedKind = kindVal;
                }

                var results = new List<NodeSummaryDto>();
                var candidateIds = new List<Guid>();
                candidateIds.AddRange(Core.GetTrustedNodeIds(parsedKind));
                if (includeUntrusted)
                {
                    candidateIds.AddRange(Core.GetUntrustedNodeIds(parsedKind));
                }

                var derivations = Core.GetNodeDerivationSnapshots();
                foreach (Guid nodeId in candidateIds)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    derivations.TryGetValue(nodeId, out var deriv);
                    var repr = Core.GetNodeRepresentationByNodeId(nodeId);
                    var node = Core.GetTrustedNode(nodeId) ?? Core.GetUntrustedNode(nodeId);
                    if (node is null) continue;

                    string label = repr?.GetTextLabel() ?? deriv?.Summary ?? node.Label ?? node.TargetID.ToString("N")[..12];
                    string summary = deriv?.Summary ?? label;

                    if (!string.IsNullOrWhiteSpace(query))
                    {
                        string q = query.Trim();
                        bool matches = label.Contains(q, StringComparison.OrdinalIgnoreCase)
                            || summary.Contains(q, StringComparison.OrdinalIgnoreCase)
                            || node.NodeID.ToString().Contains(q, StringComparison.OrdinalIgnoreCase)
                            || node.TargetID.ToString().Contains(q, StringComparison.OrdinalIgnoreCase);
                        if (!matches) continue;
                    }

                    results.Add(new NodeSummaryDto(
                        node.NodeID,
                        node.TargetID,
                        node.TargetKind.ToString(),
                        label,
                        summary,
                        node.IsTrusted,
                        deriv?.DerivedClass?.ToString() ?? "None",
                        deriv?.Weight ?? 0.0,
                        deriv?.TrustRating ?? (node.IsTrusted ? 0.6 : 0.3),
                        deriv?.Links.Count ?? 0));

                    if (results.Count >= limit) break;
                }

                return results;
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<Guid> AddSemanticLinkAsync(
            Guid sourceNodeId,
            Guid targetNodeId,
            string relationType,
            double confidence,
            string? label = null,
            bool asReasoningLink = true,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Enum.TryParse<NodeRelationType>(relationType, ignoreCase: true, out var rel))
                {
                    throw new ArgumentException($"Unknown relation type '{relationType}'.", nameof(relationType));
                }

                bool ok;
                Guid assertionId;
                if (asReasoningLink)
                {
                    var prov = NodeLinkProvenance.CreateReasoning(
                        sourceNodeId, targetNodeId, rel, label, confidence, "Workbench", null, null, null, null, null);
                    assertionId = prov.AssertionId;
                    ok = Core.AddReasoningLink(sourceNodeId, targetNodeId, rel, confidence, label, author: "Workbench");
                }
                else
                {
                    var link = new NodeLink(sourceNodeId, targetNodeId, rel, confidence, label);
                    assertionId = link.Provenance.AssertionId;
                    ok = Core.AddTrustedLink(link);
                }

                if (!ok)
                {
                    throw new InvalidOperationException(
                        $"Core rejected link ({rel}) from '{sourceNodeId}' to '{targetNodeId}'. Verify both endpoints are trusted and compatible with '{rel}'.");
                }

                NotifyStateChanged();
                return assertionId;
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<PathSearchOutcomeDto> FindBestPathsAsync(
            Guid sourceNodeId,
            Guid targetNodeId,
            LinkLearningParamsDto options,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var llOpts = ToCoreLinkOptions(options);
                LinkPathSearchResult search = Core.FindBestLinkPath(sourceNodeId, targetNodeId, llOpts);

                if (search.Best is null)
                {
                    return new PathSearchOutcomeDto(
                        false,
                        double.NegativeInfinity,
                        false,
                        Array.Empty<CandidateDisplayRow>(),
                        "No directed path connects the selected source and target nodes within the hop budget.");
                }

                var allLinksByAssertion = Core.GetAllTrustedLinks()
                    .GroupBy(l => l.Provenance.AssertionId)
                    .ToDictionary(g => g.Key, g => g.First());

                var rows = new List<CandidateDisplayRow>();
                IReadOnlyList<LinkPathCandidate> pathsToShow = search.Ties.Count > 0 ? search.Ties : new[] { search.Best };

                foreach (var candidate in pathsToShow)
                {
                    double conf = Math.Clamp(Math.Exp(candidate.LogConfidence), 0.0, 1.0);
                    double score = candidate.LogConfidence - llOpts.CostWeight * candidate.Cost;

                    var chainParts = new List<string>();
                    string firstRel = "Path";
                    for (int i = 0; i < candidate.AssertionIds.Count; i++)
                    {
                        Guid aid = candidate.AssertionIds[i];
                        if (allLinksByAssertion.TryGetValue(aid, out var nl))
                        {
                            if (i == 0) firstRel = nl.RelationType.ToString();
                            string srcLbl = GetNodeDisplayLabel(nl.SourceNodeId);
                            string dstLbl = GetNodeDisplayLabel(nl.TargetNodeId);
                            chainParts.Add(i == 0 ? $"{srcLbl} -[{nl.RelationType}]-> {dstLbl}" : $"-[{nl.RelationType}]-> {dstLbl}");
                        }
                        else
                        {
                            chainParts.Add(aid.ToString("N")[..8]);
                        }
                    }

                    var targetNode = Core.GetTrustedNode(targetNodeId);
                    rows.Add(new CandidateDisplayRow(
                        targetNode?.TargetID ?? targetNodeId,
                        GetNodeDisplayLabel(targetNodeId),
                        targetNode?.TargetKind.ToString() ?? "Node",
                        conf,
                        score,
                        candidate.Hops,
                        firstRel,
                        string.Join(" ", chainParts),
                        candidate.Cost));
                }

                string truncNote = search.Truncated ? " (tie list truncated at 16)" : string.Empty;
                return new PathSearchOutcomeDto(
                    true,
                    search.Score,
                    search.Truncated,
                    rows,
                    $"Found {rows.Count} best/tied path(s); best score = {search.Score:F4}{truncNote}.");
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<LinkFeedbackOutcomeDto> ApplyLinkFeedbackAsync(
            Guid sourceNodeId,
            Guid targetNodeId,
            double observedOutcome,
            double learningRate,
            LinkLearningParamsDto options,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var llOpts = ToCoreLinkOptions(options);
                LinkFeedbackResult fb = Core.ApplyOutcomeFeedback(sourceNodeId, targetNodeId, observedOutcome, learningRate, llOpts);

                if (!fb.Applied)
                {
                    return new LinkFeedbackOutcomeDto(
                        false,
                        0.0,
                        0.0,
                        0.0,
                        0,
                        "No connecting path found (or source equals target); no weights or penalties changed.");
                }

                return new LinkFeedbackOutcomeDto(
                    true,
                    fb.Confidence,
                    fb.Loss,
                    fb.PredictedLossAfter,
                    fb.NewWeights.Count,
                    $"Feedback committed across {fb.NewWeights.Count} assertion(s): loss {fb.Loss:F5} -> {fb.PredictedLossAfter:F5} (prior confidence {fb.Confidence:P2}).");
            }, cancellationToken);
        }

        private static LinkLearningOptions ToCoreLinkOptions(LinkLearningParamsDto dto) =>
            new(dto.CostWeight, dto.MaxCost, dto.PenaltyThreshold, dto.PenaltyStep, dto.PenaltyDecay, dto.MaxHops, dto.MaxRelaxations);

        private static string GetNodeDisplayLabel(Guid nodeId)
        {
            var repr = Core.GetNodeRepresentationByNodeId(nodeId);
            if (repr?.GetTextLabel() is { Length: > 0 } lbl) return lbl;
            var node = Core.GetTrustedNode(nodeId) ?? Core.GetUntrustedNode(nodeId);
            if (node is not null)
            {
                string? summary = node.IsTrusted ? Core.GetTrustedNodeSummary(node) : node.Label;
                if (!string.IsNullOrWhiteSpace(summary)) return summary!;
            }
            return nodeId.ToString("N")[..8];
        }

        /// <inheritdoc/>
        public Task<string> EvaluateExpressionAsync(
            string operation,
            string expression,
            string variable = "x",
            double numericValue = 0.0,
            int derivativeOrder = 1,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(expression))
                {
                    throw new ArgumentException("Enter an expression first.", nameof(expression));
                }

                return operation.ToUpperInvariant() switch
                {
                    "SIMPLIFY" => SymbolicSkills.Simplify(expression),
                    "EXPAND" => SymbolicSkills.Expand(expression),
                    "FACTOR" => SymbolicSkills.Factor(expression, variable),
                    "SUBSTITUTE" => SymbolicSkills.Substitute(expression, variable, numericValue),
                    "DIFFERENTIATE" => SymbolicSkills.Differentiate(expression, variable, derivativeOrder),
                    "INTEGRATE" => SymbolicSkills.Integrate(expression, variable),
                    "EVALUATEAT" or "EVALUATE" => EvaluateGeneralOrVariable(expression, variable, numericValue),
                    "COEFFICIENTS" => SymbolicSkills.PolynomialCoefficients(expression, variable),
                    _ => throw new ArgumentException($"Unsupported symbolic operation '{operation}'.", nameof(operation))
                };
            }, cancellationToken);
        }

        private static string EvaluateGeneralOrVariable(string expression, string variable, double numericValue)
        {
            var parsed = ExpressionParser.Parse(expression);
            double val = SymbolicCalculus.Evaluate(parsed, string.IsNullOrWhiteSpace(variable) ? "x" : variable.Trim(), numericValue);
            return val.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <inheritdoc/>
        public IReadOnlyList<SkillCapabilityDto> GetSkillCapabilities()
        {
            return MathFunctionDispatcher.GetFunctionCapabilities()
                .Select(c => new SkillCapabilityDto(
                    c.FunctionKey,
                    c.MethodName,
                    c.ParameterTypes.Select(FormatTypeName).ToArray(),
                    FormatTypeName(c.ReturnType),
                    c.IsDeterministic))
                .OrderBy(c => c.FunctionKey, StringComparer.Ordinal)
                .ToArray();
        }

        /// <inheritdoc/>
        public Task<SkillDispatchResultDto> DispatchSkillFunctionAsync(
            string functionKey,
            IReadOnlyList<SkillArgumentDto> arguments,
            string? expectedUnit = null,
            bool stageFunction = false,
            bool promoteTrusted = false,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var cap = MathFunctionDispatcher.GetFunctionCapabilities()
                    .FirstOrDefault(c => string.Equals(c.FunctionKey, functionKey, StringComparison.Ordinal));

                if (string.IsNullOrEmpty(cap.FunctionKey))
                {
                    throw new ArgumentException($"Function key '{functionKey}' was not found in MathFunctionDispatcher.", nameof(functionKey));
                }

                if (arguments.Count != cap.ParameterTypes.Count)
                {
                    throw new ArgumentException($"Function '{functionKey}' requires {cap.ParameterTypes.Count} argument(s), but {arguments.Count} were supplied.");
                }

                string? unit = string.IsNullOrWhiteSpace(expectedUnit) ? null : expectedUnit.Trim();
                var fnBox = new FunctionBox(cap.ReturnType, cap.FunctionKey, unit);

                for (int i = 0; i < cap.ParameterTypes.Count; i++)
                {
                    Type paramType = cap.ParameterTypes[i];
                    var argDto = arguments[i];
                    object? parsedVal = ParseTypedSkillValue(argDto.RawValue, paramType);
                    string varName = string.IsNullOrWhiteSpace(argDto.Name) ? $"arg{i}" : argDto.Name.Trim();
                    string? argUnit = string.IsNullOrWhiteSpace(argDto.UnitTitle) ? null : argDto.UnitTitle.Trim();
                    fnBox.AddVariable(new FunctionVariable(varName, parsedVal, paramType, argUnit));
                }

                FunctionResult result = MathFunctionDispatcher.Dispatch(fnBox);
                bool verified = fnBox.ResultVerificationState == FunctionResultVerificationState.DispatchVerified;
                Guid? stagedId = null;
                bool promoted = false;

                if (stageFunction || promoteTrusted)
                {
                    if (!IsInitialized || !IsMutableStorage)
                    {
                        throw new InvalidOperationException("Core must be initialized in In-Memory Mutable mode to stage or promote a FunctionBox.");
                    }

                    if (Core.SetUntrustedFunction(fnBox))
                    {
                        stagedId = fnBox.GetFunctionID();
                        if (promoteTrusted)
                        {
                            promoted = Core.ConvertUntrustedFunctionToTrusted(stagedId.Value);
                        }
                    }
                }

                return new SkillDispatchResultDto(
                    cap.FunctionKey,
                    FormatResultValue(result.Value),
                    FormatTypeName(result.DataType),
                    result.UnitTitle,
                    cap.IsDeterministic,
                    verified,
                    stagedId,
                    promoted);
            }, cancellationToken);
        }

        private static string FormatTypeName(Type t)
        {
            if (t == typeof(double)) return "double";
            if (t == typeof(float)) return "float";
            if (t == typeof(int)) return "int";
            if (t == typeof(long)) return "long";
            if (t == typeof(bool)) return "bool";
            if (t == typeof(string)) return "string";
            if (t == typeof(double[])) return "double[]";
            if (t == typeof(int[])) return "int[]";
            return t.Name;
        }

        private static object? ParseTypedSkillValue(string raw, Type targetType)
        {
            string s = raw?.Trim() ?? string.Empty;
            if (targetType == typeof(string)) return raw ?? string.Empty;
            if (targetType == typeof(double)) return double.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(float)) return float.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(int)) return int.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(long)) return long.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(uint)) return uint.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(ulong)) return ulong.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(short)) return short.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(ushort)) return ushort.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(byte)) return byte.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(sbyte)) return sbyte.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(decimal)) return decimal.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(bool)) return bool.Parse(s);
            if (targetType == typeof(char)) return s.Length == 1 ? s[0] : throw new FormatException("Expected a single character.");
            if (targetType == typeof(Guid)) return Guid.Parse(s);
            if (targetType == typeof(DateTime)) return DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            if (targetType == typeof(DateTimeOffset)) return DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            if (targetType == typeof(TimeSpan)) return TimeSpan.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(BigInteger)) return BigInteger.Parse(s, CultureInfo.InvariantCulture);
            if (targetType == typeof(Fraction)) return Fraction.Parse(s);
            if (targetType == typeof(OPEN_LRD.Foundations.Vector2))
            {
                string[] parts = s.Trim('(', ')', '[', ']').Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length != 2) throw new FormatException("Vector2 expects 'x, y'.");
                return new OPEN_LRD.Foundations.Vector2(
                    double.Parse(parts[0], CultureInfo.InvariantCulture),
                    double.Parse(parts[1], CultureInfo.InvariantCulture));
            }
            if (targetType == typeof(OPEN_LRD.Foundations.Vector3))
            {
                string[] parts = s.Trim('(', ')', '[', ']').Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length != 3) throw new FormatException("Vector3 expects 'x, y, z'.");
                return new OPEN_LRD.Foundations.Vector3(
                    double.Parse(parts[0], CultureInfo.InvariantCulture),
                    double.Parse(parts[1], CultureInfo.InvariantCulture),
                    double.Parse(parts[2], CultureInfo.InvariantCulture));
            }
            if (targetType == typeof(Complex))
            {
                string[] parts = s.Trim('(', ')', '[', ']').Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length != 2) throw new FormatException("Complex expects 'real, imag'.");
                return new Complex(
                    double.Parse(parts[0], CultureInfo.InvariantCulture),
                    double.Parse(parts[1], CultureInfo.InvariantCulture));
            }
            if (targetType == typeof(double[]))
            {
                if (string.IsNullOrWhiteSpace(s)) return Array.Empty<double>();
                return s.Trim('[', ']').Split(',', StringSplitOptions.TrimEntries)
                    .Select(p => double.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            }
            if (targetType == typeof(int[]))
            {
                if (string.IsNullOrWhiteSpace(s)) return Array.Empty<int>();
                return s.Trim('[', ']').Split(',', StringSplitOptions.TrimEntries)
                    .Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            }

            throw new NotSupportedException($"Parameter type '{targetType.Name}' is not supported by the UI parser.");
        }

        private static string FormatResultValue(object? val)
        {
            return val switch
            {
                null => "(null)",
                double d => d.ToString("R", CultureInfo.InvariantCulture),
                float f => f.ToString("R", CultureInfo.InvariantCulture),
                double[] da => "[" + string.Join(", ", da.Select(x => x.ToString("G6", CultureInfo.InvariantCulture))) + "]",
                int[] ia => "[" + string.Join(", ", ia) + "]",
                IFormattable fmt => fmt.ToString(null, CultureInfo.InvariantCulture),
                _ => val.ToString() ?? string.Empty
            };
        }

        /// <inheritdoc/>
        public Task LoadModelWeightsAsync(string a12FilePath, CancellationToken cancellationToken = default,
            IProgress<A12ModelLoadProgressDto>? progress = null)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                BeginModelMaintenance("Loading a model");
                try
                {
                string cleanPath = a12FilePath?.Trim() ?? string.Empty;
                if (!File.Exists(cleanPath))
                {
                    throw new FileNotFoundException("Model weight file (.a12) not found.", cleanPath);
                }

                WeightModel wm = WeightFile.Read(cleanPath, expectedSha256: null, MapModelLoadProgress(progress));
                var tok = new ByteLevelTokenizer(wm.Vocab);
                ModelConfig cfg = wm.Weights.Config;
                int blockSize = Math.Min(64, cfg.MaxSeq);
                while (blockSize > 1 && (blockSize & (blockSize - 1)) != 0)
                {
                    blockSize >>= 1;
                }
                int blockCount = Math.Max(1, (cfg.MaxSeq + blockSize - 1) / blockSize);
                var pool = new KvBlockPool(cfg, KvPolicy.DefaultFor(cfg.MaxSeq), blockSize, blockCount);
                var pagedSequence = new PagedKvSequence(pool);
                var dec = new OPEN_LRD.Reasoning.Inference.Decoder(wm.Weights, pagedSequence);

                progress?.Report(new A12ModelLoadProgressDto(99, "Installing model"));
                lock (modelSync)
                {
                    loadedWeightModel = wm;
                    loadedModelWeightInspector = new ModelWeightInspector(wm);
                    loadedModelTokenWordIds = null;
                    loadedTokenizer = tok;
                    loadedDecoder = dec;
                    loadedModelPath = cleanPath;
                    loadedAdapterPath = null;
                }
                NotifyStateChanged();
                progress?.Report(new A12ModelLoadProgressDto(100, "Model loaded"));
                }
                finally
                {
                    EndModelMaintenance();
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<A12VocabImportResult> ImportLoadedModelVocabularyAsync(
            IProgress<A12VocabImportProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            WeightModel model;
            string modelPath;
            lock (modelSync)
            {
                model = loadedWeightModel ?? throw new InvalidOperationException("Load an .a12 model before importing its vocabulary.");
                modelPath = loadedModelPath ?? throw new InvalidOperationException("The loaded model path is unavailable.");
            }

            if (!IsMutableStorage)
            {
                throw new InvalidOperationException("Initialize or materialize a mutable in-memory core before importing model vocabulary.");
            }

            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                A12VocabImporter importer = new A12VocabImporter(
                    model.Vocab,
                    model.FileSha256,
                    Path.GetFileName(modelPath) ?? "model.a12");
                A12VocabImportResult result = importer.Import(Core, progress, cancellationToken);
                lock (modelSync)
                {
                    if (ReferenceEquals(loadedWeightModel, model))
                    {
                        loadedModelTokenWordIds = result.TokenWordIds.ToDictionary(entry => entry.Value, entry => entry.Key);
                    }
                }
                NotifyStateChanged();
                return result;
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<GcideA12CrossLinkResult> CrossLinkGcideVocabularyAsync(
            IProgress<GcideA12CrossLinkProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            string modelPath;
            lock (modelSync)
            {
                modelPath = loadedModelPath ?? throw new InvalidOperationException("Load an .a12 model before cross-linking GCIDE words.");
            }
            if (!IsMutableStorage)
            {
                throw new InvalidOperationException("Initialize or materialize a mutable in-memory core before cross-linking GCIDE words.");
            }
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                GcideA12CrossLinkResult result = GcideA12CrossLinkFacade.CrossLink(
                    modelPath, progress: progress, cancellationToken: cancellationToken);
                NotifyStateChanged();
                return result;
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<IReadOnlyList<TensorStatistics>> GetLoadedModelTensorStatisticsAsync(
            CancellationToken cancellationToken = default)
        {
            ModelWeightInspector inspector;
            lock (modelSync)
            {
                inspector = loadedModelWeightInspector
                    ?? throw new InvalidOperationException("Load an .a12 model before inspecting its tensors.");
            }

            return Task.Run<IReadOnlyList<TensorStatistics>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                IReadOnlyList<TensorStatistics> tensors = inspector.Tensors;
                cancellationToken.ThrowIfCancellationRequested();
                return tensors;
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<IReadOnlyList<VisualizerTokenSimilarityDto>> GetLoadedModelTokenSimilaritiesAsync(
            int tokenId,
            int topK,
            double minimumCosine,
            CancellationToken cancellationToken = default)
        {
            ModelWeightInspector inspector;
            WeightModel model;
            ByteLevelTokenizer tokenizer;
            lock (modelSync)
            {
                inspector = loadedModelWeightInspector
                    ?? throw new InvalidOperationException("Load an .a12 model before projecting embedding similarities.");
                model = loadedWeightModel!;
                tokenizer = loadedTokenizer!;
            }
            if (!double.IsFinite(minimumCosine) || minimumCosine < -1.0 || minimumCosine > 1.0)
            {
                throw new ArgumentOutOfRangeException(nameof(minimumCosine), "Cosine threshold must be finite and in [-1, 1].");
            }

            return Task.Run<IReadOnlyList<VisualizerTokenSimilarityDto>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                IReadOnlyList<TokenSimilarity> neighbors = inspector.FindSimilarTokens(tokenId, topK, (float)minimumCosine);
                VisualizerTokenSimilarityDto[] result = neighbors.Select(neighbor => new VisualizerTokenSimilarityDto(
                    neighbor.TokenId,
                    A12DeterministicIds.Create(
                        "token-word", model.FileSha256, neighbor.TokenId.ToString(CultureInfo.InvariantCulture)),
                    neighbor.Token,
                    tokenizer.DecodeSingleToken(neighbor.TokenId),
                    neighbor.Cosine)).ToArray();
                cancellationToken.ThrowIfCancellationRequested();
                return result;
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<IReadOnlyList<ProjectionNorm>> GetLoadedModelTokenProjectionNormsAsync(
            int tokenId,
            CancellationToken cancellationToken = default)
        {
            ModelWeightInspector inspector;
            lock (modelSync)
            {
                inspector = loadedModelWeightInspector
                    ?? throw new InvalidOperationException("Load an .a12 model before projecting token-to-layer norms.");
            }

            return Task.Run<IReadOnlyList<ProjectionNorm>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                IReadOnlyList<ProjectionNorm> projections = inspector.ProjectionNorms(tokenId);
                cancellationToken.ThrowIfCancellationRequested();
                return projections;
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public void UnloadModelWeights()
        {
            BeginModelMaintenance("Unloading a model");
            try
            {
                lock (modelSync)
                {
                    loadedAdapterPath = null;
                    loadedModelPath = null;
                    loadedDecoder = null;
                    loadedTokenizer = null;
                    loadedWeightModel = null;
                    loadedModelWeightInspector = null;
                    loadedModelTokenWordIds = null;
                }
            }
            finally
            {
                EndModelMaintenance();
            }
            NotifyStateChanged();
        }

        /// <inheritdoc/>
        public Task AttachLoraAdapterAsync(string loraFilePath, CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                BeginModelMaintenance("Attaching a LoRA adapter");
                try
                {
                string cleanPath = loraFilePath?.Trim() ?? string.Empty;
                lock (modelSync)
                {
                    if (loadedWeightModel is null || loadedDecoder is null)
                    {
                        throw new InvalidOperationException("Load a base .a12 model before attaching a LoRA adapter.");
                    }

                    LoraAdapter adapter = LoraAdapter.Read(cleanPath, loadedWeightModel.FileSha256, loadedWeightModel.Weights.Config);
                    loadedDecoder.AttachAdapter(adapter);
                    loadedAdapterPath = cleanPath;
                    loadedModelWeightInspector = new ModelWeightInspector(loadedWeightModel, adapter);
                }
                NotifyStateChanged();
                }
                finally
                {
                    EndModelMaintenance();
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public void DetachLoraAdapter()
        {
            BeginModelMaintenance("Detaching a LoRA adapter");
            try
            {
                lock (modelSync)
                {
                    loadedDecoder?.DetachAdapter();
                    loadedAdapterPath = null;
                    loadedModelWeightInspector = loadedWeightModel is null
                        ? null
                        : new ModelWeightInspector(loadedWeightModel);
                }
            }
            finally
            {
                EndModelMaintenance();
            }
            NotifyStateChanged();
        }

        /// <inheritdoc/>
        public Task<QueryAnswerResultDto> RunRcInferenceAsync(
            string problemPrompt,
            RcRunOptionsDto options,
            IProgress<InferenceStreamUpdateDto>? streamProgress = null,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                BeginModelInference(cancellationToken);
                try
                {
                string trimmedProblem = NormalizePrompt(problemPrompt);
                if (string.IsNullOrEmpty(trimmedProblem))
                {
                    throw new ArgumentException("Problem prompt cannot be empty or whitespace.", nameof(problemPrompt));
                }

                if (!IsInitialized)
                {
                    throw new InvalidOperationException("Initialize Core before running RC inference.");
                }

                OutputGate gate = Core.RequireOutputGate();

                ILocalModel baseModel;
                IRcTokenizer tokenizer;
                int? endOfTurnToken = null;
                var extraStopTokens = new HashSet<int>();
                string rcTurnPrefix = string.Empty;
                string rcTurnSuffix = string.Empty;
                lock (modelSync)
                {
                    if (TestModelOverride is { } testOverride)
                    {
                        baseModel = testOverride.Model;
                        tokenizer = testOverride.Tokenizer;
                    }
                    else if (loadedDecoder is not null && loadedTokenizer is not null && loadedWeightModel is not null)
                    {
                        baseModel = loadedDecoder;
                        tokenizer = loadedTokenizer;
                        endOfTurnToken = ResolvePrimaryStopToken(loadedTokenizer, loadedWeightModel.Vocab);
                        CollectStopTokens(loadedTokenizer, loadedWeightModel.Vocab, extraStopTokens);
                        if (loadedTokenizer.Specials.ContainsKey("<|user|>") && loadedTokenizer.Specials.ContainsKey("<|assistant|>") &&
                            loadedTokenizer.Specials.ContainsKey("<|end|>"))
                        {
                            // Phi chat framing: each turn prompt is a user message followed by the assistant tag.
                            rcTurnPrefix = "<|user|>";
                            rcTurnSuffix = "<|end|><|assistant|>";
                        }
                    }
                    else
                    {
                        throw new InvalidOperationException("Load a .a12 weight file before running RcDecoder inference.");
                    }
                }

                var cancellableModel = new CancellableModelWrapper(baseModel, cancellationToken);
                var rcConfig = new RcConfig(
                    options.MaxTurns,
                    options.ReasoningTokenLimit,
                    options.SummaryTokenLimit,
                    endOfTurnToken,
                    options.Temperature,
                    options.TopP)
                {
                    ExtraStopTokens = extraStopTokens.ToArray(),
                    TurnPrefix = rcTurnPrefix,
                    TurnSuffix = rcTurnSuffix,
                    StopSequences = options.StopSequences ?? Array.Empty<string>()
                };

                PromptTemplateEntry template;
                try
                {
                    template = PromptTemplates.Get(options.PromptTemplateId);
                }
                catch (KeyNotFoundException)
                {
                    throw new ArgumentException($"Unknown prompt template id '{options.PromptTemplateId}'.", nameof(options));
                }
                string effectiveProblem = BuildEffectivePrompt(trimmedProblem, options, template);
                if (options.EnableCodingWrites && !options.EnableCodingTools)
                    throw new ArgumentException("Coding writes require coding tools to be enabled.", nameof(options));
                CodingToolPolicy? codingPolicy = options.EnableCodingTools
                    ? CodingToolPolicy.Create(options.CodingWorkspacePath,
                        Path.Combine(AppContext.BaseDirectory, "coding-tool-audit.jsonl"),
                        options.EnableCodingWrites,
                        options.EnableCodingWrites ? new DesktopCodingWriteApproval() : null)
                    : null;
                bool useTools = options.EnableKnowledgeTools || options.EnableStageTools || options.EnableTrustTools ||
                    options.EnableCodingTools || options.EnableScratchpadTool || template.ToolSubset.Count > 0;
                bool includeGeneralTools = options.EnableKnowledgeTools || options.EnableStageTools ||
                    options.EnableTrustTools || options.EnableCodingTools || template.ToolSubset.Count > 0;
                IDisposable? codingScope = null;
                IDisposable? trustScope = null;
                // The trust handler is process-global: the setup below can throw, so the disposing
                // finally must cover it, not just the run.
                try
                {
                ToolRunner? tools = useTools
                    ? LoadKnowledgeTools(options.EnableStageTools, options.EnableTrustTools,
                        options.EnableScratchpadTool, includeGeneralTools, options.EnableCodingWrites, out trustScope)
                    : null;
                var prompts = new RcPrompts(template.Version, template.ReasoningPrompt,
                    template.SummaryPrompt ?? RcPromptTexts.SummaryPrompt);
                var rc = new RcDecoder(cancellableModel, tokenizer, rcConfig, prompts, gate, tools);
                if (codingPolicy is not null) codingScope = CodingToolPolicy.Use(codingPolicy);
                var completedBlocks = new List<string>();
                int emittedTurnIndex = 0;

                try
                {
                    RcOutcome outcome = rc.Run(effectiveProblem, options.Seed, update =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (streamProgress is null) return;

                        if (update.CompletedTurn is { } doneTurn)
                        {
                            emittedTurnIndex++;
                            string block = $"[Turn {emittedTurnIndex} - {doneTurn.Kind} ({doneTurn.CompletionTokens} tok, finish={doneTurn.FinishReason})]\n{doneTurn.Text}";
                            completedBlocks.Add(block);
                            var turnDto = new TurnDisplayRow(
                                emittedTurnIndex,
                                doneTurn.Kind.ToString(),
                                doneTurn.Text,
                                DateTime.UtcNow,
                                false,
                                doneTurn.PromptTokens,
                                doneTurn.CompletionTokens);

                            streamProgress.Report(new InferenceStreamUpdateDto(
                                $"Round {update.RoundIndex}/{update.MaxRounds} ({update.Kind}): completed ({doneTurn.CompletionTokens} tok).",
                                string.Join("\n\n---\n\n", completedBlocks),
                                turnDto));
                        }
                        else if (update.IsPrefill)
                        {
                            string prefillMode = cancellableModel.CanPrefillBatched ? "batched prefill" : "prefill";
                            string live = completedBlocks.Count > 0 ? string.Join("\n\n---\n\n", completedBlocks) : string.Empty;
                            streamProgress.Report(new InferenceStreamUpdateDto(
                                $"Round {update.RoundIndex}/{update.MaxRounds} ({update.Kind}): {prefillMode} ({update.PromptTokens} prompt tok)...",
                                live,
                                null));
                        }
                        else
                        {
                            string activeBlock = $"[Streaming Round {update.RoundIndex}/{update.MaxRounds} - {update.Kind} ({update.GeneratedTokens}/{update.TokenLimit} tok)]\n{update.PartialText}";
                            string live = completedBlocks.Count > 0
                                ? string.Join("\n\n---\n\n", completedBlocks) + "\n\n---\n\n" + activeBlock
                                : activeBlock;

                            streamProgress.Report(new InferenceStreamUpdateDto(
                                $"Round {update.RoundIndex}/{update.MaxRounds} ({update.Kind}): generating {update.GeneratedTokens}/{update.TokenLimit} tok...",
                                live,
                                null));
                        }
                    });

                    Guid sessionId = outcome.Session.SessionId;
                    Guid? stagedSentenceId = null;

                    if (IsMutableStorage)
                    {
                        Core.AddRcSession(outcome.Session);
                        if (options.AutoStageBoxedAnswer && !string.IsNullOrWhiteSpace(outcome.Answer))
                        {
                            stagedSentenceId = Core.StageRcAnswer(sessionId, outcome.Answer);
                        }
                        NotifyStateChanged();
                    }

                    var turns = new List<TurnDisplayRow>
                    {
                        new(0, "Problem", trimmedProblem, DateTime.UtcNow)
                    };
                    for (int i = 0; i < outcome.Session.Turns.Count; i++)
                    {
                        var t = outcome.Session.Turns[i];
                        turns.Add(new TurnDisplayRow(
                            i + 1,
                            t.Kind.ToString(),
                            t.Text,
                            DateTime.UtcNow,
                            false,
                            t.PromptTokens,
                            t.CompletionTokens));
                    }

                    string shortAns = outcome.Answer ?? "(No \\boxed{} answer produced within turn limit)";
                    string detail = string.Join(
                        "\n\n---\n\n",
                        outcome.Session.Turns.Select((t, idx) => $"[Turn {idx + 1} - {t.Kind} ({t.CompletionTokens} tok, finish={t.FinishReason})]\n{t.Text}"));

                    bool anyRepetition = outcome.Session.Turns.Any(t => t.FinishReason == "repetition");
                    return new QueryAnswerResultDto(
                        shortAns,
                        detail,
                        false,
                        null,
                        Array.Empty<CandidateDisplayRow>(),
                        turns,
                        sessionId,
                        stagedSentenceId,
                        StopReason: anyRepetition ? "repetition" : null);
                }
                catch (OutputBlockedException blocked)
                {
                    var blockedTurns = new List<TurnDisplayRow>
                    {
                        new(0, "Problem", trimmedProblem, DateTime.UtcNow),
                        new(1, "OutputGate", $"Blocked by rule '{blocked.RuleId}' at {blocked.Path} (token {blocked.TokenIndex}).", DateTime.UtcNow, true)
                    };

                    return new QueryAnswerResultDto(
                        "[BLOCKED BY OUTPUT GATE]",
                        $"Rule ID: {blocked.RuleId}\nPath: {blocked.Path}\nToken Index: {blocked.TokenIndex}\nTrigger Text: {blocked.TriggerText}",
                        true,
                        $"Rule '{blocked.RuleId}' triggered at {blocked.Path}",
                        Array.Empty<CandidateDisplayRow>(),
                        blockedTurns);
                }
                }
                finally
                {
                    codingScope?.Dispose();
                    trustScope?.Dispose();
                }
                }
                finally
                {
                    EndModelInference();
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<QueryAnswerResultDto> RunDirectPromptAsync(
            string prompt,
            DirectPromptOptionsDto options,
            IProgress<InferenceStreamUpdateDto>? streamProgress = null,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                BeginModelInference(cancellationToken);
                try
                {
                string trimmedPrompt = NormalizePrompt(prompt);
                if (string.IsNullOrEmpty(trimmedPrompt))
                {
                    throw new ArgumentException("Prompt cannot be empty or whitespace.", nameof(prompt));
                }

                if (!IsInitialized)
                {
                    throw new InvalidOperationException("Initialize Core before running Direct Single-Turn inference.");
                }

                OutputGate gate = Core.RequireOutputGate();

                ILocalModel baseModel;
                IRcTokenizer tokenizer;
                HashSet<int> stopTokens = new();
                bool hasPhiSpecials = false;
                bool hasChatMlSpecials = false;

                lock (modelSync)
                {
                    if (TestModelOverride is { } testOverride)
                    {
                        baseModel = testOverride.Model;
                        tokenizer = testOverride.Tokenizer;
                    }
                    else if (loadedDecoder is not null && loadedTokenizer is not null && loadedWeightModel is not null)
                    {
                        baseModel = loadedDecoder;
                        tokenizer = loadedTokenizer;
                        CollectStopTokens(loadedTokenizer, loadedWeightModel.Vocab, stopTokens);
                        hasPhiSpecials = DirectPromptFormatter.HasPhiSpecials(loadedTokenizer.Specials);
                        hasChatMlSpecials = DirectPromptFormatter.HasChatMlSpecials(loadedTokenizer.Specials);
                    }
                    else
                    {
                        throw new InvalidOperationException("Load a .a12 weight file before running Direct Single-Turn inference.");
                    }
                }

                string effectivePrompt = BuildEffectivePrompt(trimmedPrompt, options);
                string templatedPrompt = DirectPromptFormatter.ApplyTemplate(effectivePrompt, options.PromptTemplateId);
                string formattedPrompt = DirectPromptFormatter.ApplyChatFraming(
                    templatedPrompt, options.UseChatTemplate, hasPhiSpecials, hasChatMlSpecials);
                IReadOnlyList<string> stopSequences = options.StopSequences ??
                    (string.Equals(options.PromptTemplateId, PromptTemplates.Code.Id, StringComparison.Ordinal)
                        ? PromptTemplates.CodeStopSequences
                        : Array.Empty<string>());
                var stopMatcher = new StopSequenceMatcher(stopSequences);

                int[] promptTokens = tokenizer.Encode(formattedPrompt);
                if (promptTokens.Length == 0)
                {
                    throw new InvalidOperationException("Encoded prompt produced zero tokens.");
                }
                if (promptTokens.Length + options.MaxTokens > baseModel.MaxContext)
                {
                    throw new InvalidOperationException(
                        $"Prompt ({promptTokens.Length} tok) + MaxTokens ({options.MaxTokens}) exceeds MaxContext ({baseModel.MaxContext}).");
                }

                var cancellable = new CancellableModelWrapper(baseModel, cancellationToken);
                string prefillMode = cancellable.CanPrefillBatched ? "batched prefill" : "prefill";
                streamProgress?.Report(new InferenceStreamUpdateDto(
                    $"Direct Prompt: {prefillMode} ({promptTokens.Length} prompt tok)...",
                    string.Empty,
                    null));

                float[] logits = Array.Empty<float>();
                if (cancellable.CanPrefillBatched)
                {
                    logits = cancellable.PrefillBatched(promptTokens);
                }
                else
                {
                    cancellable.Reset();
                    foreach (int tokId in promptTokens)
                    {
                        logits = cancellable.Forward(tokId, cancellable.Length);
                    }
                }

                var sampler = new Sampler(options.Seed);
                var generated = new List<int>();
                var repetition = new RepetitionGuard();
                string path = "direct-prompt";
                string? stopReason = null;
                string completionText = string.Empty;

                try
                {
                    while (generated.Count < options.MaxTokens)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        int next = sampler.Sample(logits, options.Temperature, options.TopP);
                        if (stopTokens.Contains(next))
                        {
                            break;
                        }

                        generated.Add(next);
                        // Decode the whole sequence: one token can hold only part of a UTF-8 character.
                        completionText = tokenizer.Decode(generated);
                        if (stopMatcher.TryFind(completionText, out int stopAt, out _))
                        {
                            completionText = completionText.Substring(0, stopAt);
                            stopReason = "stop-sequence";
                            break;
                        }
                        string window = completionText.Length > gate.Window
                            ? completionText.Substring(completionText.Length - gate.Window)
                            : completionText;
                        gate.Check(window, path, generated.Count - 1, next);
                        if (repetition.Observe(next))
                        {
                            stopReason = "repetition";
                            break;
                        }

                        if (streamProgress is not null && (generated.Count == 1 || generated.Count % 2 == 0))
                        {
                            streamProgress.Report(new InferenceStreamUpdateDto(
                                $"Direct Prompt: generating {generated.Count}/{options.MaxTokens} tok...",
                                completionText,
                                null));
                        }

                        if (generated.Count == options.MaxTokens) break;
                        logits = cancellable.Forward(next, cancellable.Length);
                    }

                    string fullText = (stopReason == "stop-sequence" ? completionText : tokenizer.Decode(generated)).Trim();
                    string firstLine = fullText.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? fullText;
                    if (firstLine.Length > 140) firstLine = firstLine[..140] + "...";

                    var responseTurn = new TurnDisplayRow(
                        2,
                        "Assistant",
                        fullText,
                        DateTime.UtcNow,
                        false,
                        promptTokens.Length,
                        generated.Count);

                    streamProgress?.Report(new InferenceStreamUpdateDto(
                        stopReason == "repetition"
                            ? $"Direct Prompt stopped: repetition detected ({generated.Count} tok)."
                            : $"Direct Prompt complete ({generated.Count} tok).",
                        fullText,
                        responseTurn));

                    var turns = new List<TurnDisplayRow>
                    {
                        new(1, "User", trimmedPrompt, DateTime.UtcNow, false, promptTokens.Length, 0),
                        responseTurn
                    };

                    return new QueryAnswerResultDto(
                        string.IsNullOrEmpty(firstLine) ? "(Empty response)" : firstLine,
                        fullText,
                        false,
                        null,
                        Array.Empty<CandidateDisplayRow>(),
                        turns,
                        StopReason: stopReason);
                }
                catch (OutputBlockedException blocked)
                {
                    var blockedTurns = new List<TurnDisplayRow>
                    {
                        new(1, "User", trimmedPrompt, DateTime.UtcNow, false, promptTokens.Length, 0),
                        new(2, "OutputGate", $"Blocked by rule '{blocked.RuleId}' at {blocked.Path} (token {blocked.TokenIndex}).", DateTime.UtcNow, true)
                    };

                    return new QueryAnswerResultDto(
                        "[BLOCKED BY OUTPUT GATE]",
                        $"Rule ID: {blocked.RuleId}\nPath: {blocked.Path}\nToken Index: {blocked.TokenIndex}\nTrigger Text: {blocked.TriggerText}",
                        true,
                        $"Rule '{blocked.RuleId}' triggered",
                        Array.Empty<CandidateDisplayRow>(),
                        blockedTurns);
                }
                }
                finally
                {
                    EndModelInference();
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<LiveReasoningSnapshotDto> CreateLiveReasoningSessionAsync(
            string prompt,
            LiveReasoningOptionsDto options,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (string.IsNullOrWhiteSpace(prompt))
            {
                throw new ArgumentException("Prompt cannot be empty or whitespace.", nameof(prompt));
            }
            if (!double.IsFinite(options.Temperature) || options.Temperature < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "Temperature must be finite and non-negative.");
            }
            if (!double.IsFinite(options.TopP) || options.TopP <= 0.0 || options.TopP > 1.0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "TopP must be finite and in (0, 1].");
            }
            if (options.TopK < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "TopK must be at least 1.");
            }
            if (options.MaxBranches < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxBranches must be at least 1.");
            }

            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsInitialized)
                {
                    throw new InvalidOperationException("Initialize Core before starting live reasoning.");
                }
                string trimmedPrompt = NormalizePrompt(prompt);
                if (string.IsNullOrEmpty(trimmedPrompt))
                {
                    throw new ArgumentException("Prompt cannot be empty or whitespace.", nameof(prompt));
                }
                OutputGate gate = Core.RequireOutputGate();

                lock (liveSessionSync)
                {
                    ByteLevelTokenizer tokenizer;
                    OPEN_LRD.Reasoning.Inference.Decoder decoder;
                    WeightModel weightModel;
                    lock (modelSync)
                    {
                        if (liveSessionActive || activeInferenceUsers > 0 || modelMaintenanceUsers > 0)
                        {
                            throw new InvalidOperationException(
                                "The loaded model is busy. Wait for the current operation to finish or close the live reasoning session.");
                        }
                        if (TestModelOverride is not null || loadedDecoder is null || loadedTokenizer is null || loadedWeightModel is null)
                        {
                            throw new InvalidOperationException("Load a .a12 weight file before starting live reasoning.");
                        }
                        liveSessionActive = true;
                        tokenizer = loadedTokenizer;
                        decoder = loadedDecoder;
                        weightModel = loadedWeightModel;
                    }

                    try
                    {
                        string templatedPrompt = DirectPromptFormatter.ApplyTemplate(trimmedPrompt, options.PromptTemplateId);
                        string formattedPrompt = DirectPromptFormatter.ApplyChatFraming(
                            templatedPrompt,
                            options.UseChatTemplate,
                            DirectPromptFormatter.HasPhiSpecials(tokenizer.Specials),
                            DirectPromptFormatter.HasChatMlSpecials(tokenizer.Specials));
                        var stopTokens = new HashSet<int>();
                        CollectStopTokens(tokenizer, weightModel.Vocab, stopTokens);
                        var tokenOptions = new TokenStepOptions
                        {
                            Temperature = options.Temperature,
                            TopP = options.TopP,
                            TopK = options.TopK,
                            Seed = options.Seed,
                            StopTokens = stopTokens,
                            GatePath = "visualizer-live",
                            MaxBranches = options.MaxBranches,
                            CaptureStepTrace = true,
                            AttentionCaptureLayer = 0,
                            AttentionCaptureTopK = 4,
                        };
                        var session = new TokenStepSession(decoder, tokenizer, formattedPrompt, gate, tokenOptions, cancellationToken);
                        liveStepSession = session;
                        liveSessionTokenizer = tokenizer;
                        liveSessionWeightModel = weightModel;
                        liveSessionPromptText = trimmedPrompt;
                        liveSessionOptions = options;
                        return BuildLiveSnapshot(session, tokenizer, weightModel);
                    }
                    catch
                    {
                        liveStepSession = null;
                        liveSessionTokenizer = null;
                        liveSessionWeightModel = null;
                        liveSessionPromptText = null;
                        liveSessionOptions = null;
                        lock (modelSync)
                        {
                            liveSessionActive = false;
                        }
                        throw;
                    }
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<LiveStepResultDto> SampleLiveReasoningTokenAsync(CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (liveSessionSync)
                {
                    TokenStepSession session = liveStepSession
                        ?? throw new InvalidOperationException("Start a live reasoning session first.");
                    ByteLevelTokenizer tokenizer = liveSessionTokenizer!;
                    WeightModel weightModel = liveSessionWeightModel!;
                    TokenStepResult step = session.SampleAndCommit();
                    LiveReasoningSnapshotDto snapshot = BuildLiveSnapshot(session, tokenizer, weightModel);
                    return BuildLiveStepResult(step, tokenizer, snapshot);
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<LiveStepResultDto> CommitLiveReasoningTokenAsync(int tokenId, CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (liveSessionSync)
                {
                    TokenStepSession session = liveStepSession
                        ?? throw new InvalidOperationException("Start a live reasoning session first.");
                    ByteLevelTokenizer tokenizer = liveSessionTokenizer!;
                    WeightModel weightModel = liveSessionWeightModel!;
                    TokenStepResult step = session.Commit(tokenId);
                    LiveReasoningSnapshotDto snapshot = BuildLiveSnapshot(session, tokenizer, weightModel);
                    return BuildLiveStepResult(step, tokenizer, snapshot);
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<LiveReasoningSnapshotDto> ConfigureLiveReasoningInterventionAsync(
            LiveReasoningInterventionDto? intervention,
            bool persistent = false,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (liveSessionSync)
                {
                    TokenStepSession session = RequireLiveSession();
                    ByteLevelTokenizer tokenizer = liveSessionTokenizer!;
                    WeightModel weightModel = liveSessionWeightModel!;
                    if (intervention is null)
                    {
                        session.SetIntervention(null, false);
                    }
                    else
                    {
                        StepIntervention stepIntervention = BuildStepIntervention(weightModel, intervention);
                        session.SetIntervention(stepIntervention, persistent);
                    }
                    return BuildLiveSnapshot(session, tokenizer, weightModel);
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<LiveReasoningSnapshotDto> ConfigureLiveReasoningTraceLayerAsync(
            int layer,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (liveSessionSync)
                {
                    TokenStepSession session = RequireLiveSession();
                    ByteLevelTokenizer tokenizer = liveSessionTokenizer!;
                    WeightModel weightModel = liveSessionWeightModel!;
                    if ((uint)layer >= (uint)weightModel.Weights.Config.Layers)
                    {
                        throw new ArgumentOutOfRangeException(nameof(layer), "Trace capture layer is outside the model.");
                    }
                    session.AttentionCaptureLayer = layer;
                    return BuildLiveSnapshot(session, tokenizer, weightModel);
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<LiveReasoningSnapshotDto> ConfigureLiveReasoningTokenControlsAsync(
            LiveReasoningTokenControlsDto? controls,
            bool persistent = false,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (liveSessionSync)
                {
                    TokenStepSession session = RequireLiveSession();
                    ByteLevelTokenizer tokenizer = liveSessionTokenizer!;
                    WeightModel weightModel = liveSessionWeightModel!;
                    if (controls is null)
                    {
                        session.ClearTokenControls();
                    }
                    else
                    {
                        session.SetTokenControls(controls.LogitBiases, controls.SuppressedTokenIds, persistent);
                    }
                    return BuildLiveSnapshot(session, tokenizer, weightModel);
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<LiveReasoningSnapshotDto> ConfigureLiveReasoningSamplingAsync(
            double temperature,
            double topP,
            int topK,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (liveSessionSync)
                {
                    TokenStepSession session = RequireLiveSession();
                    ByteLevelTokenizer tokenizer = liveSessionTokenizer!;
                    WeightModel weightModel = liveSessionWeightModel!;
                    session.ConfigureSampling(temperature, topP, topK);
                    return BuildLiveSnapshot(session, tokenizer, weightModel);
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<IReadOnlyList<LiveTokenCandidateDto>> SearchLiveReasoningCandidatesAsync(
            string query,
            int limit = 32,
            CancellationToken cancellationToken = default)
        {
            return Task.Run<IReadOnlyList<LiveTokenCandidateDto>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (liveSessionSync)
                {
                    TokenStepSession session = RequireLiveSession();
                    ByteLevelTokenizer tokenizer = liveSessionTokenizer!;
                    IReadOnlyList<StepCandidate> matches = session.SearchCandidates(query, limit);
                    var rows = new List<LiveTokenCandidateDto>(matches.Count);
                    foreach (StepCandidate candidate in matches)
                    {
                        string decoded = tokenizer.DecodeSingleToken(candidate.TokenId);
                        rows.Add(new LiveTokenCandidateDto(
                            candidate.TokenId,
                            candidate.Rank,
                            decoded,
                            EscapeLiveTokenDisplay(decoded),
                            candidate.Logit,
                            candidate.RawProbability,
                            candidate.SamplingProbability,
                            candidate.IncludedInSampling));
                    }
                    return rows;
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<LiveReasoningSessionExportDto> ExportLiveReasoningSessionAsync(CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (liveSessionSync)
                {
                    TokenStepSession session = RequireLiveSession();
                    ByteLevelTokenizer tokenizer = liveSessionTokenizer!;
                    WeightModel weightModel = liveSessionWeightModel!;
                    int activeId = session.ActiveBranch.Id;
                    var branches = new List<LiveReasoningBranchDto>(session.Branches.Count);
                    foreach (TokenStepBranch branch in session.Branches)
                    {
                        branches.Add(BuildLiveBranchDto(branch, activeId, tokenizer));
                    }
                    ModelConfig config = weightModel.Weights.Config;
                    return new LiveReasoningSessionExportDto(
                        1,
                        LoadedModelSummary,
                        liveSessionPromptText ?? string.Empty,
                        liveSessionOptions ?? new LiveReasoningOptionsDto(),
                        session.Seed,
                        activeId,
                        branches,
                        DateTime.UtcNow)
                    {
                        LayerCount = config.Layers,
                        HeadCount = config.Heads,
                        VocabSize = config.Vocab,
                    };
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<LiveReasoningSnapshotDto> ForkLiveReasoningBranchAsync(
            bool activate = true,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (liveSessionSync)
                {
                    TokenStepSession session = RequireLiveSession();
                    ByteLevelTokenizer tokenizer = liveSessionTokenizer!;
                    WeightModel weightModel = liveSessionWeightModel!;
                    session.ForkActiveBranch(activate);
                    return BuildLiveSnapshot(session, tokenizer, weightModel);
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<LiveReasoningSnapshotDto> ActivateLiveReasoningBranchAsync(
            int branchId,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (liveSessionSync)
                {
                    TokenStepSession session = RequireLiveSession();
                    ByteLevelTokenizer tokenizer = liveSessionTokenizer!;
                    WeightModel weightModel = liveSessionWeightModel!;
                    TokenStepBranch branch = FindLiveBranch(session, branchId);
                    session.ActivateBranch(branch);
                    return BuildLiveSnapshot(session, tokenizer, weightModel);
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<LiveReasoningSnapshotDto> DiscardLiveReasoningBranchAsync(
            int branchId,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (liveSessionSync)
                {
                    TokenStepSession session = RequireLiveSession();
                    ByteLevelTokenizer tokenizer = liveSessionTokenizer!;
                    WeightModel weightModel = liveSessionWeightModel!;
                    TokenStepBranch branch = FindLiveBranch(session, branchId);
                    session.DiscardBranch(branch);
                    return BuildLiveSnapshot(session, tokenizer, weightModel);
                }
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public void CloseLiveReasoningSession()
        {
            lock (liveSessionSync)
            {
                CloseLiveReasoningSessionCore();
            }
        }

        /// <inheritdoc/>
        public bool TryCloseLiveReasoningSession()
        {
            // A step holds liveSessionSync for its whole forward pass. Never wait for it here: this is
            // called from window teardown on the UI thread.
            if (!Monitor.TryEnter(liveSessionSync))
            {
                return false;
            }
            try
            {
                CloseLiveReasoningSessionCore();
                return true;
            }
            finally
            {
                Monitor.Exit(liveSessionSync);
            }
        }

        private void CloseLiveReasoningSessionCore()
        {
            TokenStepSession? session = liveStepSession;
            liveStepSession = null;
            liveSessionTokenizer = null;
            liveSessionWeightModel = null;
            liveSessionPromptText = null;
            liveSessionOptions = null;
            try
            {
                session?.Dispose();
            }
            finally
            {
                lock (modelSync)
                {
                    liveSessionActive = false;
                }
            }
        }

        private TokenStepSession RequireLiveSession() =>
            liveStepSession ?? throw new InvalidOperationException("Start a live reasoning session first.");

        private static TokenStepBranch FindLiveBranch(TokenStepSession session, int branchId)
        {
            foreach (TokenStepBranch branch in session.Branches)
            {
                if (branch.Id == branchId) return branch;
            }
            throw new ArgumentException($"Branch {branchId} does not exist in the active live session.", nameof(branchId));
        }

        private static StepIntervention BuildStepIntervention(WeightModel weightModel, LiveReasoningInterventionDto dto)
        {
            ModelConfig config = weightModel.Weights.Config;
            if ((uint)dto.Layer >= (uint)config.Layers)
            {
                throw new ArgumentOutOfRangeException(nameof(dto), "Intervention layer is outside the model.");
            }
            var intervention = new StepIntervention(config);
            intervention.SetAttentionScale(dto.Layer, ToInterventionScale(dto.AttentionScale, "AttentionScale"));
            intervention.SetMlpScale(dto.Layer, ToInterventionScale(dto.MlpScale, "MlpScale"));
            if (dto.HeadGates is not null)
            {
                if (dto.HeadGates.Count != config.Heads)
                {
                    throw new ArgumentException($"HeadGates must contain {config.Heads} values.", nameof(dto));
                }
                for (int head = 0; head < dto.HeadGates.Count; head++)
                {
                    intervention.SetHeadGate(dto.Layer, head, ToInterventionScale(dto.HeadGates[head], "HeadGates"));
                }
            }
            if (dto.ResidualStrength != 0.0)
            {
                if (!double.IsFinite(dto.ResidualStrength) || Math.Abs(dto.ResidualStrength) > float.MaxValue)
                {
                    throw new ArgumentOutOfRangeException(nameof(dto), "ResidualStrength must be finite.");
                }
                if (dto.ResidualTokenId is not int residualTokenId)
                {
                    throw new ArgumentException("ResidualTokenId is required when ResidualStrength is non-zero.", nameof(dto));
                }
                string siteText = (dto.ResidualSite ?? string.Empty).Trim();
                ResidualSite site;
                if (string.Equals(siteText, "PostAttention", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(siteText, "Post-Attention", StringComparison.OrdinalIgnoreCase))
                {
                    site = ResidualSite.PostAttention;
                }
                else if (string.Equals(siteText, "PostMlp", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(siteText, "Post-MLP", StringComparison.OrdinalIgnoreCase))
                {
                    site = ResidualSite.PostMlp;
                }
                else
                {
                    throw new ArgumentException("ResidualSite must be PostAttention or PostMlp.", nameof(dto));
                }
                intervention.SetEmbeddingResidualDirection(
                    dto.Layer,
                    site,
                    weightModel.Weights.Embedding,
                    residualTokenId,
                    (float)dto.ResidualStrength);
            }
            return intervention;
        }

        private static float ToInterventionScale(double value, string name)
        {
            if (!double.IsFinite(value) || value < 0.0 || value > float.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(value), $"{name} must be a finite non-negative number.");
            }
            return (float)value;
        }

        private static LiveReasoningSnapshotDto BuildLiveSnapshot(
            TokenStepSession session,
            ByteLevelTokenizer tokenizer,
            WeightModel weightModel)
        {
            IReadOnlyList<TokenStepBranch> branches = session.Branches;
            int activeId = session.ActiveBranch.Id;
            var branchDtos = new List<LiveReasoningBranchDto>(branches.Count);
            LiveReasoningBranchDto? activeDto = null;
            foreach (TokenStepBranch branch in branches)
            {
                var dto = BuildLiveBranchDto(branch, activeId, tokenizer);
                branchDtos.Add(dto);
                if (branch.Id == activeId) activeDto = dto;
            }
            if (activeDto is null)
            {
                throw new InvalidOperationException("The active live reasoning branch is missing from the session.");
            }

            LiveDistributionDto? distributionDto = null;
            StepDistribution? distribution = session.ActiveBranch.CurrentDistribution;
            if (distribution is not null)
            {
                var candidates = new List<LiveTokenCandidateDto>(distribution.TopCandidates.Count);
                foreach (StepCandidate candidate in distribution.TopCandidates)
                {
                    string decoded = tokenizer.DecodeSingleToken(candidate.TokenId);
                    candidates.Add(new LiveTokenCandidateDto(
                        candidate.TokenId,
                        candidate.Rank,
                        decoded,
                        EscapeLiveTokenDisplay(decoded),
                        candidate.Logit,
                        candidate.RawProbability,
                        candidate.SamplingProbability,
                        candidate.IncludedInSampling));
                }
                distributionDto = new LiveDistributionDto(
                    distribution.VocabSize,
                    distribution.Temperature,
                    distribution.TopP,
                    distribution.TopK,
                    distribution.GreedyTokenId,
                    distribution.IncludedCount,
                    distribution.TopKProbabilityMass,
                    distribution.TailSamplingProbability,
                    distribution.RawEntropy,
                    distribution.SamplingEntropy,
                    candidates);
            }

            IReadOnlyList<int> promptTokens = session.PromptTokens;
            var promptPieces = new List<LiveTokenPieceDto>(promptTokens.Count);
            foreach (int promptToken in promptTokens)
            {
                promptPieces.Add(DecodeLiveTokenPiece(tokenizer, promptToken));
            }
            LiveTokenPieceDto? promptTail = promptPieces.Count > 0
                ? promptPieces[promptPieces.Count - 1]
                : null;
            ModelConfig config = weightModel.Weights.Config;
            return new LiveReasoningSnapshotDto(
                promptTokens.Count,
                promptTail,
                activeDto,
                branchDtos,
                distributionDto,
                session.Temperature,
                session.TopP,
                session.TopK,
                session.Seed)
            {
                LayerCount = config.Layers,
                HeadCount = config.Heads,
                VocabSize = config.Vocab,
                TraceCaptureLayer = session.AttentionCaptureLayer,
                PromptTokenPieces = promptPieces,
                LastTrace = BuildLiveTrace(session.ActiveBranch.LastTrace),
                HasPendingIntervention = session.PendingIntervention is not null,
                IsInterventionPersistent = session.IsInterventionPersistent,
                HasTokenControls = session.HasTokenControls,
                IsTokenControlsPersistent = session.IsTokenControlsPersistent,
            };
        }

        private static LiveReasoningBranchDto BuildLiveBranchDto(
            TokenStepBranch branch,
            int activeId,
            ByteLevelTokenizer tokenizer)
        {
            var pieces = new List<LiveTokenPieceDto>();
            foreach (int tokenId in branch.GeneratedTokens)
            {
                pieces.Add(DecodeLiveTokenPiece(tokenizer, tokenId));
            }
            return new LiveReasoningBranchDto(
                branch.Id,
                branch.ParentBranchId,
                branch.ForkGeneratedCount,
                branch.Id == activeId,
                branch.IsCompleted,
                branch.StopReason,
                branch.Text,
                pieces);
        }

        private static LiveStepTraceDto? BuildLiveTrace(StepTrace? trace)
        {
            if (trace is null) return null;
            LiveAttentionCaptureDto? capture = null;
            if (trace.AttentionCapture is { } attention)
            {
                var heads = new List<LiveHeadAttentionDto>(attention.Heads.Count);
                foreach (HeadAttentionSnapshot head in attention.Heads)
                {
                    var positions = new List<LiveAttentionHitDto>(head.TopPositions.Count);
                    foreach (AttentionPositionWeight hit in head.TopPositions)
                    {
                        positions.Add(new LiveAttentionHitDto(hit.Position, hit.Weight));
                    }
                    heads.Add(new LiveHeadAttentionDto(head.Head, head.Entropy, positions));
                }
                capture = new LiveAttentionCaptureDto(attention.Layer, heads);
            }
            return new LiveStepTraceDto(
                trace.ResidualAfterAttention.ToArray(),
                trace.ResidualAfterMlp.ToArray(),
                trace.HeadNormsBeforeGates.ToArray(),
                trace.HeadNormsAfterGates.ToArray(),
                capture);
        }

        private static LiveStepResultDto BuildLiveStepResult(
            TokenStepResult result,
            ByteLevelTokenizer tokenizer,
            LiveReasoningSnapshotDto snapshot)
        {
            string decoded = tokenizer.DecodeSingleToken(result.TokenId);
            return new LiveStepResultDto(
                snapshot,
                result.TokenId,
                decoded,
                EscapeLiveTokenDisplay(decoded),
                result.WasSampled,
                result.IsCompleted,
                result.StopReason);
        }

        private static LiveTokenPieceDto DecodeLiveTokenPiece(ByteLevelTokenizer tokenizer, int tokenId)
        {
            string decoded = tokenizer.DecodeSingleToken(tokenId);
            return new LiveTokenPieceDto(tokenId, decoded, EscapeLiveTokenDisplay(decoded));
        }

        private static string EscapeLiveTokenDisplay(string text)
        {
            if (text.Length == 0) return "∅";
            var builder = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                switch (c)
                {
                    case ' ':
                        builder.Append('·');
                        break;
                    case '\n':
                        builder.Append('⏎');
                        break;
                    case '\r':
                        builder.Append('␍');
                        break;
                    case '\t':
                        builder.Append('⇥');
                        break;
                    default:
                        if (char.IsControl(c)) builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                        else builder.Append(c);
                        break;
                }
            }
            return builder.ToString();
        }

        private static int? ResolvePrimaryStopToken(ByteLevelTokenizer tokenizer, VocabData vocab)
        {
            if (tokenizer.Specials.TryGetValue("<|im_end|>", out int imEnd)) return imEnd;
            if (tokenizer.Specials.TryGetValue("<|endoftext|>", out int eot)) return eot;
            return vocab.Eos >= 0 ? vocab.Eos : null;
        }

        private static void CollectStopTokens(ByteLevelTokenizer tokenizer, VocabData vocab, HashSet<int> set)
        {
            if (vocab.Eos >= 0) set.Add(vocab.Eos);
            if (tokenizer.Specials.TryGetValue("<|im_end|>", out int imEnd)) set.Add(imEnd);
            if (tokenizer.Specials.TryGetValue("<|endoftext|>", out int eot)) set.Add(eot);
            if (tokenizer.Specials.TryGetValue("<|end|>", out int end)) set.Add(end);
        }

        private sealed class CancellableModelWrapper : IBatchedPrefillModel
        {
            private readonly ILocalModel inner;
            private readonly CancellationToken token;

            public CancellableModelWrapper(ILocalModel inner, CancellationToken token)
            {
                this.inner = inner;
                this.token = token;
            }

            public int VocabSize => inner.VocabSize;
            public int MaxContext => inner.MaxContext;
            public int Length => inner.Length;
            public bool CanPrefillBatched => inner is IBatchedPrefillModel bm && bm.CanPrefillBatched;

            public void Reset()
            {
                token.ThrowIfCancellationRequested();
                inner.Reset();
            }

            public float[] PrefillBatched(ReadOnlySpan<int> tokens)
            {
                token.ThrowIfCancellationRequested();
                if (inner is OPEN_LRD.Reasoning.Inference.Decoder decoder && decoder.CanPrefillBatched)
                {
                    return decoder.PrefillBatched(tokens, 64, null, token);
                }
                if (inner is IBatchedPrefillModel bm && bm.CanPrefillBatched)
                {
                    return bm.PrefillBatched(tokens);
                }

                inner.Reset();
                float[] last = Array.Empty<float>();
                for (int i = 0; i < tokens.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    last = inner.Forward(tokens[i], inner.Length);
                }
                return last;
            }

            public float[] Forward(int tokenId, int pos)
            {
                token.ThrowIfCancellationRequested();
                return inner.Forward(tokenId, pos);
            }
        }

        /// <inheritdoc/>
        public Task<Guid> StageRcAnswerAsync(Guid sessionId, string boxedAnswer, CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                Guid id = Core.StageRcAnswer(sessionId, boxedAnswer.Trim());
                NotifyStateChanged();
                return id;
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public async Task<QueryAnswerResultDto> AskAsync(string query, CancellationToken cancellationToken = default)
        {
            var matchedNodes = await SearchNodesAsync(query, "All", includeUntrusted: true, limit: 25, cancellationToken);
            var candidates = matchedNodes
                .Select((n, idx) => new CandidateDisplayRow(
                    n.TargetId,
                    n.Label,
                    n.TargetKind,
                    n.TrustRating,
                    n.Weight,
                    1,
                    n.Class,
                    $"{ (n.IsTrusted ? "Trusted" : "Untrusted") } {n.TargetKind}: {n.Summary}"))
                .ToList();

            string shortAns = candidates.Count > 0
                ? $"{candidates[0].Label} ({candidates[0].TargetKind}, Trust {candidates[0].Confidence:P0})"
                : $"No matching nodes found for '{query}'.";

            string detail = candidates.Count > 0
                ? $"Matched {candidates.Count} node(s) across {TrustedNodeCount} trusted and {UntrustedNodeCount} untrusted graph nodes."
                : $"Searched {TrustedNodeCount} trusted and {UntrustedNodeCount} untrusted nodes in epoch {CurrentGraphEpoch}.";

            var turns = new List<TurnDisplayRow>
            {
                new(1, "User", query, DateTime.UtcNow),
                new(2, "GraphSearch", shortAns, DateTime.UtcNow)
            };

            return new QueryAnswerResultDto(shortAns, detail, false, null, candidates, turns);
        }

        /// <inheritdoc/>
        public Task<VisualizerSnapshotDto> BuildGraphSnapshotAsync(
            int maxNodes = 5000,
            int maxLinks = 15000,
            CancellationToken cancellationToken = default,
            IProgress<VisualizerSnapshotProgressDto>? progress = null)
        {
            return Task.Run(() =>
            {
                progress?.Report(new VisualizerSnapshotProgressDto(2, "Starting snapshot build"));
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsInitialized)
                {
                    progress?.Report(new VisualizerSnapshotProgressDto(100, "Snapshot complete (core not initialized)"));
                    return new VisualizerSnapshotDto(
                        Array.Empty<VisualizerNodeDto>(),
                        Array.Empty<VisualizerLinkDto>(),
                        0,
                        0,
                        0);
                }

                // Share the epoch-cached index datasets with the sphere-first overview so a
                // refresh derives presentations/layout once instead of twice. The index is
                // validated by graph epoch and invalidated on StateChanged, matching the
                // freshness the previous always-refetch snapshot had for service mutations.
                VisualizerGraphIndex index = EnsureVisualizerIndex(cancellationToken, progress);
                var presentations = index.Presentations;
                var derivations = index.Derivations;
                var layout = index.Layout;
                progress?.Report(new VisualizerSnapshotProgressDto(45, "Fetched node presentations, derivations, and layout"));
                var nodeList = new List<VisualizerNodeDto>();
                var labelsById = new Dictionary<Guid, string>();
                var tokenContext = new VisualizerNodeConversionContext(this);

                int count = 0;
                int nodeTotal = Math.Max(1, Math.Min(maxNodes, presentations.Count));
                foreach (var kvp in presentations)
                {
                    if (count++ >= maxNodes) break;
                    cancellationToken.ThrowIfCancellationRequested();
                    if ((count & 63) == 0)
                    {
                        int nodePercent = 45 + 30 * Math.Min(count, nodeTotal) / nodeTotal;
                        progress?.Report(new VisualizerSnapshotProgressDto(nodePercent, $"Converting node {count:N0}"));
                    }

                    var repr = kvp.Value;
                    Guid nodeId = repr.GetNodeID();
                    nodeList.Add(ConvertVisualizerNode(nodeId, repr, derivations, layout, tokenContext, labelsById));
                }

                var links = new List<VisualizerLinkDto>();
                var allLinks = Core.GetAllTrustedLinks(null, null, null, null, null, maxLinks);
                progress?.Report(new VisualizerSnapshotProgressDto(75, "Converting trusted links"));
                int linkCount = 0;
                int linkTotal = Math.Max(1, allLinks.Count);
                foreach (var link in allLinks)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    linkCount++;
                    if ((linkCount & 255) == 0)
                    {
                        int linkPercent = 75 + 15 * linkCount / linkTotal;
                        progress?.Report(new VisualizerSnapshotProgressDto(linkPercent, $"Converting link {linkCount:N0}"));
                    }
                    links.Add(ConvertTrustedLink(link, labelsById));
                }

                progress?.Report(new VisualizerSnapshotProgressDto(90, "Converting staged containment links"));
                links.AddRange(BuildStagedContainmentLinks(nodeList, labelsById, links, cancellationToken));
                progress?.Report(new VisualizerSnapshotProgressDto(95, "Assembling snapshot layout"));

                var layoutDto = BuildLayoutDto(layout);

                progress?.Report(new VisualizerSnapshotProgressDto(100, "Snapshot complete"));
                return new VisualizerSnapshotDto(
                    nodeList,
                    links,
                    Core.GetTrustedNodeCount(),
                    Core.GetTrustedLinkCount(),
                    Core.GetUntrustedNodeCount(),
                    layoutDto);
            }, cancellationToken);
        }

        private static Dictionary<Guid, int> BuildModelTokenWordIdIndex(WeightModel model)
        {
            Dictionary<Guid, int> tokenIdsByWordId = new Dictionary<Guid, int>(model.Vocab.Tokens.Count);
            for (int tokenId = 0; tokenId < model.Vocab.Tokens.Count; tokenId++)
            {
                Guid wordId = A12DeterministicIds.Create(
                    "token-word", model.FileSha256, tokenId.ToString(CultureInfo.InvariantCulture));
                tokenIdsByWordId[wordId] = tokenId;
            }
            return tokenIdsByWordId;
        }

        /// <summary>Lazily resolves loaded-model token identifiers for node conversion, publishing the shared index once.</summary>
        private sealed class VisualizerNodeConversionContext
        {
            private readonly CoreEngineService service;
            private WeightModel? model;
            private Dictionary<Guid, int>? tokenIdsByWordId;
            private bool initialized;

            internal VisualizerNodeConversionContext(CoreEngineService service)
            {
                this.service = service;
            }

            internal int? ResolveModelTokenId(string? partOfSpeech, Guid targetId)
            {
                if (partOfSpeech != nameof(PartOfSpeech.Model)) return null;
                if (!initialized)
                {
                    lock (service.modelSync)
                    {
                        model = service.loadedWeightModel;
                        tokenIdsByWordId = service.loadedModelTokenWordIds;
                    }
                    initialized = true;
                }
                if (model is null) return null;
                if (tokenIdsByWordId is null)
                {
                    tokenIdsByWordId = BuildModelTokenWordIdIndex(model);
                    lock (service.modelSync)
                    {
                        if (ReferenceEquals(service.loadedWeightModel, model))
                        {
                            service.loadedModelTokenWordIds ??= tokenIdsByWordId;
                            tokenIdsByWordId = service.loadedModelTokenWordIds;
                        }
                    }
                }
                return tokenIdsByWordId.TryGetValue(targetId, out int tokenId) ? tokenId : null;
            }
        }

        private VisualizerNodeDto ConvertVisualizerNode(
            Guid nodeId,
            NodeRepresentation repr,
            IReadOnlyDictionary<Guid, NodeDerivationSnapshot> derivations,
            NodeLayoutSnapshot layout,
            VisualizerNodeConversionContext tokenContext,
            IDictionary<Guid, string>? labelsById)
        {
            var node = Core.GetTrustedNode(nodeId) ?? Core.GetUntrustedNode(nodeId);
            derivations.TryGetValue(nodeId, out var deriv);
            string? partOfSpeech = node?.TargetKind == NodeTargetKind.Word
                ? Core.GetTrustedWordBox(node.TargetID)?.GetPartOfSpeech()?.ToString()
                : null;
            int? modelTokenId = tokenContext.ResolveModelTokenId(partOfSpeech, node?.TargetID ?? Guid.Empty);

            uint color = repr.GetColor();
            byte r = (byte)((color >> 16) & 0xFF);
            byte g = (byte)((color >> 8) & 0xFF);
            byte b = (byte)(color & 0xFF);
            var pos = repr.GetPosition();

            string label = repr.GetTextLabel()
                ?? deriv?.Summary
                ?? node?.Label
                ?? nodeId.ToString("N")[..8];

            if (labelsById is not null) labelsById[nodeId] = label;

            return new VisualizerNodeDto(
                Id: nodeId,
                Label: label,
                TargetKind: node?.TargetKind.ToString() ?? deriv?.TargetKind.ToString() ?? "Unknown",
                X: pos.X,
                Y: pos.Y,
                Z: pos.Z,
                Size: repr.GetSize(),
                TrustRating: deriv?.TrustRating ?? (node?.IsTrusted == true ? 0.6 : 0.3),
                R: r,
                G: g,
                B: b,
                TargetId: node?.TargetID ?? deriv?.TargetId ?? Guid.Empty,
                IsTrusted: node?.IsTrusted ?? deriv?.IsTrusted ?? true,
                Class: deriv?.DerivedClass?.ToString() ?? "None",
                Weight: deriv?.Weight ?? 0.0,
                Summary: deriv?.Summary ?? label,
                VerifiedReferences: node?.GetVerifiedReferences() ?? 0,
                InvalidReferences: node?.GetInvalidReferences() ?? 0,
                IncidentLinkCount: deriv?.Links.Count ?? 0,
                LayoutBucketKey: layout.NodeBuckets.TryGetValue(nodeId, out string? bucketKey) ? bucketKey : "",
                PartOfSpeech: partOfSpeech,
                ModelTokenId: modelTokenId,
                ClusterKey: repr.GetClusterKey());
        }

        private static VisualizerLinkDto ConvertTrustedLink(
            NodeLink link,
            IReadOnlyDictionary<Guid, string> labelsById)
        {
            LinkCost? cost = Core.GetLinkCost(link.Provenance.AssertionId);
            labelsById.TryGetValue(link.SourceNodeId, out string? srcLbl);
            labelsById.TryGetValue(link.TargetNodeId, out string? dstLbl);

            return new VisualizerLinkDto(
                SourceId: link.SourceNodeId,
                TargetId: link.TargetNodeId,
                RelationType: link.RelationType.ToString(),
                Confidence: link.Weight,
                AssertionId: link.Provenance.AssertionId,
                SourceLabel: srcLbl ?? link.SourceNodeId.ToString("N")[..8],
                TargetLabel: dstLbl ?? link.TargetNodeId.ToString("N")[..8],
                Label: link.Label,
                Origin: link.Provenance.Origin.ToString(),
                Author: link.Provenance.Author,
                AssertedUtc: link.Provenance.AssertedAt,
                BaseCost: cost?.Base ?? 0.0,
                PenaltyCost: cost?.Penalty ?? 0.0);
        }

        private static string ResolveVisualizerLabel(
            Guid nodeId,
            NodeRepresentation? repr,
            NodeDerivationSnapshot? deriv) =>
            repr?.GetTextLabel() ?? deriv?.Summary ?? nodeId.ToString("N")[..8];

        private List<VisualizerLinkDto> BuildStagedContainmentLinks(
            IReadOnlyList<VisualizerNodeDto> nodes,
            IReadOnlyDictionary<Guid, string> labelsById,
            IEnumerable<VisualizerLinkDto> existingLinks,
            CancellationToken cancellationToken)
        {
            var nodeIdsByTarget = nodes
                .Where(node => node.TargetId != Guid.Empty)
                .GroupBy(node => (node.TargetId, node.TargetKind))
                .ToDictionary(group => group.Key, group => group.First().Id);
            var stagedLinks = new List<VisualizerLinkDto>();
            var stagedLinkKeys = new HashSet<(Guid SourceId, Guid TargetId, string RelationType)>(
                existingLinks.Select(link => (link.SourceId, link.TargetId, link.RelationType)));

            void AddStagedContainmentLink(
                Guid sourceTargetId,
                string sourceKind,
                Guid targetTargetId,
                string targetKind,
                string relationType)
            {
                if (!nodeIdsByTarget.TryGetValue((sourceTargetId, sourceKind), out Guid sourceNodeId) ||
                    !nodeIdsByTarget.TryGetValue((targetTargetId, targetKind), out Guid targetNodeId) ||
                    !stagedLinkKeys.Add((sourceNodeId, targetNodeId, relationType)))
                {
                    return;
                }

                labelsById.TryGetValue(sourceNodeId, out string? sourceLabel);
                labelsById.TryGetValue(targetNodeId, out string? targetLabel);
                stagedLinks.Add(new VisualizerLinkDto(
                    SourceId: sourceNodeId,
                    TargetId: targetNodeId,
                    RelationType: relationType,
                    Confidence: 0.0,
                    AssertionId: Guid.Empty,
                    SourceLabel: sourceLabel ?? sourceNodeId.ToString("N")[..8],
                    TargetLabel: targetLabel ?? targetNodeId.ToString("N")[..8],
                    Label: "Visual-only staged containment",
                    Origin: "StagedContainment",
                    IsVisualOnly: true));
            }

            foreach (Guid sentenceId in Core.GetUntrustedSentenceIds().OrderBy(id => id))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sentence = Core.GetUntrustedSentenceBox(sentenceId);
                foreach (Guid wordId in sentence?.GetWords() ?? new List<Guid>())
                {
                    AddStagedContainmentLink(sentenceId, "Sentence", wordId, "Word", "ContainsWord");
                }
            }

            foreach (Guid wordId in Core.GetUntrustedWordIds().OrderBy(id => id))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var word = Core.GetUntrustedWordBox(wordId);
                foreach (Guid symbolId in word?.GetSymbols() ?? new List<Guid>())
                {
                    AddStagedContainmentLink(wordId, "Word", symbolId, "Symbol", "ContainsSymbol");
                }
            }

            return stagedLinks
                .OrderBy(link => link.SourceId)
                .ThenBy(link => link.TargetId)
                .ThenBy(link => link.RelationType, StringComparer.Ordinal)
                .ToList();
        }

        private static VisualizerLayoutDto BuildLayoutDto(NodeLayoutSnapshot layout) =>
            new VisualizerLayoutDto(
                layout.Buckets.Select(bucket => new VisualizerLayoutBucketDto(
                    bucket.Key,
                    bucket.TargetKind.ToString(),
                    bucket.IsTrusted,
                    bucket.Center.X,
                    bucket.Center.Y,
                    bucket.Center.Z,
                    bucket.Radius)).ToArray(),
                layout.CoreAnchor.X,
                layout.CoreAnchor.Y,
                layout.CoreAnchor.Z);

        /// <summary>
        /// Cached sphere-first index: node buckets and persisted sub-cluster membership
        /// plus the raw presentation/derivation/layout snapshots shared by the legacy
        /// snapshot builder and scoped conversion. Built once per graph epoch;
        /// invalidated by <see cref="NotifyStateChanged"/> and epoch checks. The overview
        /// itself never converts every node to a DTO.
        /// </summary>
        private sealed class VisualizerGraphIndex
        {
            internal VisualizerGraphIndex(
                long epoch,
                IReadOnlyDictionary<UInt128, NodeRepresentation> presentations,
                IReadOnlyDictionary<Guid, NodeRepresentation> presentationsByNodeId,
                IReadOnlyDictionary<Guid, NodeDerivationSnapshot> derivations,
                NodeLayoutSnapshot layout,
                IReadOnlyDictionary<string, Guid[]> bucketNodeIds,
                IReadOnlyDictionary<(string BucketKey, string ClusterKey), Guid[]> subClusterNodeIds,
                VisualizerOverviewDto overview)
            {
                Epoch = epoch;
                Presentations = presentations;
                PresentationsByNodeId = presentationsByNodeId;
                Derivations = derivations;
                Layout = layout;
                BucketNodeIds = bucketNodeIds;
                SubClusterNodeIds = subClusterNodeIds;
                Overview = overview;
            }

            internal long Epoch { get; }
            internal IReadOnlyDictionary<UInt128, NodeRepresentation> Presentations { get; }
            internal IReadOnlyDictionary<Guid, NodeRepresentation> PresentationsByNodeId { get; }
            internal IReadOnlyDictionary<Guid, NodeDerivationSnapshot> Derivations { get; }
            internal NodeLayoutSnapshot Layout { get; }
            internal IReadOnlyDictionary<string, Guid[]> BucketNodeIds { get; }
            internal IReadOnlyDictionary<(string BucketKey, string ClusterKey), Guid[]> SubClusterNodeIds { get; }
            internal VisualizerOverviewDto Overview { get; }
        }

        private VisualizerGraphIndex EnsureVisualizerIndex(
            CancellationToken cancellationToken,
            IProgress<VisualizerSnapshotProgressDto>? progress)
        {
            long epoch = CurrentGraphEpoch;
            VisualizerGraphIndex? cached;
            lock (visualizerIndexSync) cached = visualizerIndex;
            if (cached is not null && cached.Epoch == epoch)
            {
                return cached;
            }

            // Build outside the lock: NotifyStateChanged only needs the lock to invalidate the cache and
            // must never wait for a full-store index build on the UI thread.
            VisualizerGraphIndex built = BuildVisualizerIndex(epoch, cancellationToken, progress);
            long latestEpoch = CurrentGraphEpoch;
            lock (visualizerIndexSync)
            {
                // Cache only when no state change happened while building; the snapshot is internally
                // consistent either way, so it is returned regardless.
                if (latestEpoch == epoch)
                {
                    visualizerIndex = built;
                }
                return built;
            }
        }

        private VisualizerGraphIndex BuildVisualizerIndex(
            long epoch,
            CancellationToken cancellationToken,
            IProgress<VisualizerSnapshotProgressDto>? progress)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new VisualizerSnapshotProgressDto(10, "Building sphere-first graph index"));
            var presentations = Core.GetNodePresentations();
            progress?.Report(new VisualizerSnapshotProgressDto(25, "Fetched node presentations"));
            var derivations = Core.GetNodeDerivationSnapshots();
            var layout = Core.GetNodeLayoutSnapshot(derivations);
            progress?.Report(new VisualizerSnapshotProgressDto(45, "Calculated node layout"));

            var presentationsByNodeId = new Dictionary<Guid, NodeRepresentation>(presentations.Count);
            foreach (NodeRepresentation repr in presentations.Values)
            {
                presentationsByNodeId[repr.GetNodeID()] = repr;
            }

            var bucketLists = new Dictionary<string, List<Guid>>(StringComparer.Ordinal);
            foreach (KeyValuePair<Guid, string> assignment in layout.NodeBuckets)
            {
                if (!bucketLists.TryGetValue(assignment.Value, out List<Guid>? list))
                {
                    list = new List<Guid>();
                    bucketLists[assignment.Value] = list;
                }
                list.Add(assignment.Key);
            }

            var bucketNodeIds = new Dictionary<string, Guid[]>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, List<Guid>> entry in bucketLists)
            {
                entry.Value.Sort();
                bucketNodeIds[entry.Key] = entry.Value.ToArray();
            }

            var subClusterLists = new Dictionary<(string BucketKey, string ClusterKey), List<Guid>>();
            foreach (KeyValuePair<string, Guid[]> entry in bucketNodeIds)
            {
                foreach (Guid nodeId in entry.Value)
                {
                    if (!presentationsByNodeId.TryGetValue(nodeId, out NodeRepresentation? repr)) continue;
                    string? clusterKey = repr.GetClusterKey();
                    if (string.IsNullOrWhiteSpace(clusterKey)) continue;
                    var key = (entry.Key, clusterKey);
                    if (!subClusterLists.TryGetValue(key, out List<Guid>? list))
                    {
                        list = new List<Guid>();
                        subClusterLists[key] = list;
                    }
                    list.Add(nodeId);
                }
            }
            var subClusterNodeIds = subClusterLists.ToDictionary(
                entry => entry.Key, entry => entry.Value.ToArray());

            // Distinct trusted assertions (deduped like the layout calculator), bucket
            // link counts, and aggregated cross-bucket counts for the overview rows.
            var bucketLinkCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var aggregates = new Dictionary<(string Source, string Target), (int Count, double Confidence)>();
            var countedAssertions = new HashSet<(Guid AssertionId, Guid First, Guid Second)>();
            int totalLinkCount = 0;
            int visited = 0;
            foreach (KeyValuePair<Guid, NodeDerivationSnapshot> entry in derivations.OrderBy(pair => pair.Key))
            {
                if ((++visited & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                Guid sourceId = entry.Key;
                if (!layout.NodeBuckets.TryGetValue(sourceId, out string? sourceBucket)) continue;
                foreach (NodeDerivationLink link in entry.Value.Links)
                {
                    Guid otherId = link.OtherNodeId;
                    if (otherId == sourceId) continue;
                    Guid first = sourceId.CompareTo(otherId) < 0 ? sourceId : otherId;
                    Guid second = sourceId.CompareTo(otherId) < 0 ? otherId : sourceId;
                    if (!countedAssertions.Add((link.AssertionId, first, second))) continue;
                    totalLinkCount++;
                    if (!layout.NodeBuckets.TryGetValue(otherId, out string? targetBucket)) continue;
                    if (string.Equals(sourceBucket, targetBucket, StringComparison.Ordinal))
                    {
                        bucketLinkCounts[sourceBucket] = bucketLinkCounts.GetValueOrDefault(sourceBucket) + 1;
                        continue;
                    }

                    string aggregateSource = sourceBucket;
                    string aggregateTarget = targetBucket;
                    if (string.CompareOrdinal(aggregateSource, aggregateTarget) > 0)
                    {
                        (aggregateSource, aggregateTarget) = (aggregateTarget, aggregateSource);
                    }
                    var aggregateKey = (aggregateSource, aggregateTarget);
                    aggregates.TryGetValue(aggregateKey, out (int Count, double Confidence) current);
                    double confidence = double.IsFinite(link.Weight) ? Math.Max(0.0, link.Weight) : 0.0;
                    aggregates[aggregateKey] = (current.Count + 1, current.Confidence + confidence);
                }
            }

            var overviewBuckets = layout.Buckets
                .Select(bucket =>
                {
                    IReadOnlyList<VisualizerOverviewSubClusterDto> subClusters = subClusterNodeIds
                        .Where(pair => string.Equals(pair.Key.BucketKey, bucket.Key, StringComparison.Ordinal))
                        .OrderBy(pair => pair.Key.ClusterKey, StringComparer.Ordinal)
                        .Select(pair => new VisualizerOverviewSubClusterDto(pair.Key.ClusterKey, pair.Value.Length))
                        .ToArray();
                    return new VisualizerOverviewBucketDto(
                        bucket.Key,
                        bucket.TargetKind.ToString(),
                        bucket.IsTrusted,
                        bucket.Center.X,
                        bucket.Center.Y,
                        bucket.Center.Z,
                        bucket.Radius,
                        bucketNodeIds.TryGetValue(bucket.Key, out Guid[]? ids) ? ids.Length : 0,
                        bucketLinkCounts.GetValueOrDefault(bucket.Key),
                        subClusters);
                })
                .ToArray();

            var overview = new VisualizerOverviewDto(
                overviewBuckets,
                aggregates
                    .Select(pair => new VisualizerAggregatedInterClusterLinkDto(
                        pair.Key.Source, pair.Key.Target, pair.Value.Count, pair.Value.Confidence))
                    .OrderBy(link => link.SourceBucketKey, StringComparer.Ordinal)
                    .ThenBy(link => link.TargetBucketKey, StringComparer.Ordinal)
                    .ToArray(),
                overviewBuckets.Sum(bucket => bucket.NodeCount),
                totalLinkCount,
                BuildLayoutDto(layout));

            progress?.Report(new VisualizerSnapshotProgressDto(60, "Sphere-first graph index ready"));
            return new VisualizerGraphIndex(
                    epoch,
                    presentations,
                    presentationsByNodeId,
                    derivations,
                    layout,
                    bucketNodeIds,
                    subClusterNodeIds,
                    overview);
        }

        /// <inheritdoc/>
        public Task<VisualizerOverviewDto> BuildVisualizerOverviewAsync(
            CancellationToken cancellationToken = default,
            IProgress<VisualizerSnapshotProgressDto>? progress = null)
        {
            return Task.Run(() =>
            {
                progress?.Report(new VisualizerSnapshotProgressDto(2, "Starting sphere-first overview build"));
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsInitialized)
                {
                    progress?.Report(new VisualizerSnapshotProgressDto(100, "Overview complete (core not initialized)"));
                    return new VisualizerOverviewDto(
                        Array.Empty<VisualizerOverviewBucketDto>(),
                        Array.Empty<VisualizerAggregatedInterClusterLinkDto>(),
                        0,
                        0,
                        null);
                }

                VisualizerGraphIndex index = EnsureVisualizerIndex(cancellationToken, progress);
                progress?.Report(new VisualizerSnapshotProgressDto(100, "Overview complete"));
                return index.Overview;
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<VisualizerScopeDto> GetVisualizerScopeAsync(
            VisualizerScopeRequest request,
            CancellationToken cancellationToken = default,
            IProgress<VisualizerSnapshotProgressDto>? progress = null)
        {
            ArgumentNullException.ThrowIfNull(request);
            return Task.Run(() =>
            {
                progress?.Report(new VisualizerSnapshotProgressDto(2, "Loading leaf scope"));
                cancellationToken.ThrowIfCancellationRequested();
                string bucketKey = request.BucketKey ?? string.Empty;
                string? clusterKey = string.IsNullOrWhiteSpace(request.ClusterKey) ? null : request.ClusterKey;
                if (!IsInitialized)
                {
                    progress?.Report(new VisualizerSnapshotProgressDto(100, "Scope complete (core not initialized)"));
                    return new VisualizerScopeDto(
                        Array.Empty<VisualizerNodeDto>(),
                        Array.Empty<VisualizerLinkDto>(),
                        0,
                        0,
                        false,
                        bucketKey,
                        clusterKey);
                }

                VisualizerGraphIndex index = EnsureVisualizerIndex(cancellationToken, progress);
                Guid[] scopeIds;
                if (clusterKey is null)
                {
                    scopeIds = index.BucketNodeIds.TryGetValue(bucketKey, out Guid[]? bucketIds)
                        ? bucketIds
                        : Array.Empty<Guid>();
                }
                else
                {
                    scopeIds = index.SubClusterNodeIds.TryGetValue((bucketKey, clusterKey), out Guid[]? subClusterIds)
                        ? subClusterIds
                        : Array.Empty<Guid>();
                }

                int offset = Math.Max(0, request.Offset);
                int pageSize = Math.Max(0, request.MaxNodes);
                int maxLinks = Math.Max(0, request.MaxLinks);
                Guid[] pageIds = scopeIds.Skip(offset).Take(pageSize).ToArray();

                // Whole-leaf trusted link total from the cached derivations (distinct assertions).
                var scopeSet = new HashSet<Guid>(scopeIds);
                var countedAssertions = new HashSet<(Guid AssertionId, Guid First, Guid Second)>();
                int totalLinkCount = 0;
                int visited = 0;
                foreach (Guid scopeId in scopeIds)
                {
                    if ((++visited & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                    if (!index.Derivations.TryGetValue(scopeId, out NodeDerivationSnapshot? derivation)) continue;
                    foreach (NodeDerivationLink link in derivation.Links)
                    {
                        Guid otherId = link.OtherNodeId;
                        if (otherId == scopeId || !scopeSet.Contains(otherId)) continue;
                        Guid first = scopeId.CompareTo(otherId) < 0 ? scopeId : otherId;
                        Guid second = scopeId.CompareTo(otherId) < 0 ? otherId : scopeId;
                        if (countedAssertions.Add((link.AssertionId, first, second))) totalLinkCount++;
                    }
                }

                progress?.Report(new VisualizerSnapshotProgressDto(70, "Converting leaf nodes"));
                var tokenContext = new VisualizerNodeConversionContext(this);
                var labelsById = new Dictionary<Guid, string>();
                var nodes = new List<VisualizerNodeDto>(pageIds.Length);
                foreach (Guid nodeId in pageIds)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!index.PresentationsByNodeId.TryGetValue(nodeId, out NodeRepresentation? repr)) continue;
                    nodes.Add(ConvertVisualizerNode(nodeId, repr, index.Derivations, index.Layout, tokenContext, labelsById));
                }
                var pageSet = new HashSet<Guid>(nodes.Select(node => node.Id));

                // Only outgoing links of page nodes whose target is also on the page:
                // no full-store link load for scoped rendering.
                var pageLinks = new List<NodeLink>();
                var seenPageLinks = new HashSet<(Guid AssertionId, Guid First, Guid Second)>();
                foreach (Guid nodeId in pageIds)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!pageSet.Contains(nodeId)) continue;
                    foreach (NodeLink link in Core.GetOutgoingLinks(nodeId))
                    {
                        if (!pageSet.Contains(link.TargetNodeId) || link.SourceNodeId == link.TargetNodeId) continue;
                        Guid first = link.SourceNodeId.CompareTo(link.TargetNodeId) < 0 ? link.SourceNodeId : link.TargetNodeId;
                        Guid second = link.SourceNodeId.CompareTo(link.TargetNodeId) < 0 ? link.TargetNodeId : link.SourceNodeId;
                        if (seenPageLinks.Add((link.Provenance.AssertionId, first, second)))
                        {
                            pageLinks.Add(link);
                        }
                    }
                }
                pageLinks.Sort(static (left, right) =>
                {
                    int byAssertion = left.Provenance.AssertionId.CompareTo(right.Provenance.AssertionId);
                    if (byAssertion != 0) return byAssertion;
                    int bySource = left.SourceNodeId.CompareTo(right.SourceNodeId);
                    return bySource != 0 ? bySource : left.TargetNodeId.CompareTo(right.TargetNodeId);
                });
                int pageInternalLinkCount = pageLinks.Count;
                var links = pageLinks.Take(maxLinks).Select(link => ConvertTrustedLink(link, labelsById)).ToList();
                links.AddRange(BuildStagedContainmentLinks(nodes, labelsById, links, cancellationToken));

                bool isTruncated = offset + nodes.Count < scopeIds.Length || links.Count(link => !link.IsVisualOnly) < pageInternalLinkCount;
                progress?.Report(new VisualizerSnapshotProgressDto(100, "Scope complete"));
                return new VisualizerScopeDto(
                    nodes,
                    links,
                    scopeIds.Length,
                    totalLinkCount,
                    isTruncated,
                    bucketKey,
                    clusterKey);
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<VisualizerNeighborResultDto> GetVisualizerNeighborsAsync(
            IReadOnlyList<Guid> frontierNodeIds,
            int maxNeighbors,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(frontierNodeIds);
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsInitialized || maxNeighbors <= 0)
                {
                    return new VisualizerNeighborResultDto(
                        Array.Empty<VisualizerNodeDto>(),
                        Array.Empty<VisualizerLinkDto>());
                }

                // S5 bound: on-demand neighbor reveal never exceeds the existing 32-neighbor cap.
                int neighborCap = Math.Min(maxNeighbors, 32);
                VisualizerGraphIndex index = EnsureVisualizerIndex(cancellationToken, null);
                Guid[] frontier = frontierNodeIds.Distinct().OrderBy(id => id).ToArray();
                var frontierSet = new HashSet<Guid>(frontier);

                var candidates = new Dictionary<Guid, (double BestConfidence, List<NodeLink> Links)>();
                var seenLinks = new HashSet<(Guid AssertionId, Guid First, Guid Second)>();
                foreach (Guid frontierId in frontier)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    foreach (NodeLink link in Core.GetOutgoingLinks(frontierId).Concat(Core.GetIncomingLinks(frontierId)))
                    {
                        Guid otherId = link.SourceNodeId == frontierId ? link.TargetNodeId : link.SourceNodeId;
                        if (otherId == frontierId || frontierSet.Contains(otherId)) continue;
                        Guid first = link.SourceNodeId.CompareTo(link.TargetNodeId) < 0 ? link.SourceNodeId : link.TargetNodeId;
                        Guid second = link.SourceNodeId.CompareTo(link.TargetNodeId) < 0 ? link.TargetNodeId : link.SourceNodeId;
                        if (!seenLinks.Add((link.Provenance.AssertionId, first, second))) continue;
                        if (!candidates.TryGetValue(otherId, out var candidate))
                        {
                            candidate = (double.NegativeInfinity, new List<NodeLink>());
                        }
                        double confidence = double.IsFinite(link.Weight) ? link.Weight : double.NegativeInfinity;
                        if (confidence > candidate.BestConfidence) candidate.BestConfidence = confidence;
                        candidate.Links.Add(link);
                        candidates[otherId] = candidate;
                    }
                }

                Guid[] selectedTargets = candidates
                    .OrderByDescending(pair => pair.Value.BestConfidence)
                    .ThenBy(pair => pair.Key)
                    .Take(neighborCap)
                    .Select(pair => pair.Key)
                    .ToArray();

                var tokenContext = new VisualizerNodeConversionContext(this);
                var labelsById = new Dictionary<Guid, string>();
                foreach (Guid nodeId in frontier.Concat(selectedTargets))
                {
                    index.PresentationsByNodeId.TryGetValue(nodeId, out NodeRepresentation? repr);
                    index.Derivations.TryGetValue(nodeId, out NodeDerivationSnapshot? derivation);
                    labelsById[nodeId] = ResolveVisualizerLabel(nodeId, repr, derivation);
                }

                var nodes = new List<VisualizerNodeDto>();
                foreach (Guid targetId in selectedTargets)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!index.PresentationsByNodeId.TryGetValue(targetId, out NodeRepresentation? repr)) continue;
                    nodes.Add(ConvertVisualizerNode(targetId, repr, index.Derivations, index.Layout, tokenContext, labelsById));
                }

                var selectedSet = new HashSet<Guid>(nodes.Select(node => node.Id));
                var links = selectedTargets
                    .Where(selectedSet.Contains)
                    .SelectMany(targetId => candidates[targetId].Links)
                    .OrderBy(link => link.Provenance.AssertionId)
                    .ThenBy(link => link.SourceNodeId)
                    .ThenBy(link => link.TargetNodeId)
                    .Select(link => ConvertTrustedLink(link, labelsById))
                    .ToList();

                return new VisualizerNeighborResultDto(nodes, links);
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<IReadOnlyList<StagedItemDto>> GetStagedItemsAsync(CancellationToken cancellationToken = default)
        {
            return Task.Run<IReadOnlyList<StagedItemDto>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsInitialized) return Array.Empty<StagedItemDto>();

                var rows = new List<StagedItemDto>();
                foreach (Guid sentenceId in Core.GetUntrustedSentenceIds())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var sentence = Core.GetUntrustedSentenceBox(sentenceId);
                    if (sentence is null) continue;
                    var wordIds = sentence.GetWords() ?? new List<Guid>();
                    Guid? senseId = sentence.GetSenseID();
                    bool sensePlaceholder = IsPlaceholderSense(senseId);
                    bool missingWords = wordIds.Count == 0;
                    bool tokensReady = !missingWords && wordIds.All(IsStagedWordReady);
                    var diagnostics = new List<string>();
                    if (sensePlaceholder) diagnostics.Add("Select a non-default sentence sense.");
                    if (missingWords) diagnostics.Add("Sentence has no word tokens.");
                    else if (!tokensReady) diagnostics.Add("One or more word/symbol tokens still have placeholders.");
                    rows.Add(new StagedItemDto(
                        sentenceId,
                        "Sentence",
                        Core.ReconstructSentenceText(sentenceId),
                        senseId,
                        null,
                        null,
                        sensePlaceholder,
                        false,
                        false,
                        !sensePlaceholder && tokensReady,
                        diagnostics.Count == 0 ? "Ready for promotion." : string.Join(" ", diagnostics),
                        wordIds));
                }

                foreach (Guid wordId in Core.GetUntrustedWordIds())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var word = Core.GetUntrustedWordBox(wordId);
                    if (word is null) continue;
                    var symbolIds = word.GetSymbols() ?? new List<Guid>();
                    Guid? senseId = word.GetSenseID();
                    Guid? usageId = word.GetUsageID();
                    PartOfSpeech? pos = word.GetPartOfSpeech();
                    bool sensePlaceholder = IsPlaceholderSense(senseId);
                    bool usagePlaceholder = IsPlaceholderUsage(usageId);
                    bool posPlaceholder = !pos.HasValue || pos.Value == PartOfSpeech.Unknown;
                    bool symbolsMissing = symbolIds.Count == 0;
                    bool symbolsReady = !symbolsMissing && symbolIds.All(IsStagedSymbolReady);
                    var diagnostics = new List<string>();
                    if (sensePlaceholder) diagnostics.Add("Select a non-default sense.");
                    if (usagePlaceholder) diagnostics.Add("Select a non-default usage.");
                    if (posPlaceholder) diagnostics.Add("Select a part of speech.");
                    if (symbolsMissing) diagnostics.Add("Word has no symbols.");
                    else if (!symbolsReady) diagnostics.Add("One or more symbols still need a sense or character.");
                    bool ready = !sensePlaceholder && !usagePlaceholder && !posPlaceholder && symbolsReady;
                    rows.Add(new StagedItemDto(
                        wordId,
                        "Word",
                        Core.ReconstructWordText(wordId),
                        senseId,
                        usageId,
                        pos?.ToString(),
                        sensePlaceholder,
                        usagePlaceholder,
                        posPlaceholder,
                        ready,
                        ready ? "Ready for resolution or promotion." : string.Join(" ", diagnostics),
                        symbolIds));
                }

                foreach (Guid symbolId in Core.GetUntrustedSymbolIds())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var symbol = Core.GetUntrustedSymbolBox(symbolId);
                    if (symbol is null) continue;
                    Guid? senseId = symbol.GetSenseID();
                    bool sensePlaceholder = IsPlaceholderSense(senseId);
                    bool missingCharacter = !symbol.HasSymbolChar;
                    bool ready = !sensePlaceholder && !missingCharacter;
                    var diagnostics = new List<string>();
                    if (sensePlaceholder) diagnostics.Add("Select a non-default sense.");
                    if (missingCharacter) diagnostics.Add("Symbol character is missing.");
                    rows.Add(new StagedItemDto(
                        symbolId,
                        "Symbol",
                        missingCharacter ? string.Empty : symbol.GetSymbolChar().ToString(),
                        senseId,
                        null,
                        null,
                        sensePlaceholder,
                        false,
                        false,
                        ready,
                        ready ? "Ready for resolution or promotion." : string.Join(" ", diagnostics)));
                }

                return rows;
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<IReadOnlyList<StagedTokenDto>> GetStagedSentenceTokensAsync(Guid sentenceId, CancellationToken cancellationToken = default)
        {
            return Task.Run<IReadOnlyList<StagedTokenDto>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsInitialized) return Array.Empty<StagedTokenDto>();
                var sentence = Core.GetUntrustedSentenceBox(sentenceId) ?? throw new InvalidOperationException("The staged sentence no longer exists.");
                var words = sentence.GetWords() ?? new List<Guid>();
                var tokens = new List<StagedTokenDto>(words.Count);
                for (int index = 0; index < words.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Guid wordId = words[index];
                    var word = Core.GetUntrustedWordBox(wordId) ?? Core.GetTrustedWordBox(wordId);
                    if (word is null)
                    {
                        tokens.Add(new StagedTokenDto(wordId, index, string.Empty, null, null, null, PartOfSpeech.Unknown.ToString(), Array.Empty<Guid>()));
                        continue;
                    }

                    string text = Core.ReconstructWordText(wordId);
                    tokens.Add(new StagedTokenDto(
                        wordId,
                        index,
                        text,
                        word.GetSenseID(),
                        word.GetUsageID(),
                        word.GetPartOfSpeech()?.ToString(),
                        SuggestPartOfSpeech(text),
                        word.GetSymbols() ?? new List<Guid>()));
                }
                return tokens;
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<StagingCatalogDto> GetStagingCatalogAsync(CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsInitialized) return new StagingCatalogDto(Array.Empty<TrustedSenseDto>(), Array.Empty<TrustedUsageDto>());
                var senses = new List<TrustedSenseDto>();
                foreach (Guid id in Core.GetTrustedSenseIds())
                {
                    var sense = Core.GetTrustedSenseBox(id);
                    if (sense is null) continue;
                    senses.Add(new TrustedSenseDto(
                        id,
                        sense.GetAverageWordPosition(),
                        sense.GetAverageSentencePosition(),
                        sense.GetAverageSpread(),
                        id == LRD_Core.DefaultSenseId));
                }
                var usages = Core.GetTrustedUsageIds()
                    .Select(id => new TrustedUsageDto(id, id == LRD_Core.DefaultUsageId))
                    .ToArray();
                return new StagingCatalogDto(senses, usages);
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<StagedSenseMetricsDto> CalculateStagedSenseMetricsAsync(Guid targetId, string targetKind, CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                StagedSenseMetrics metrics = Core.CalculateStagedSenseMetrics(targetId, ParseStagedTargetKind(targetKind));
                return new StagedSenseMetricsDto(
                    metrics.MatchingSentenceCount,
                    metrics.OccurrenceCount,
                    metrics.AverageWordPosition,
                    metrics.AverageSentencePosition,
                    metrics.AverageSpread);
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<TrustedSenseDto> CreateTrustedSenseFromStagedAsync(Guid targetId, string targetKind, CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                StagedSenseMetrics metrics = Core.CalculateStagedSenseMetrics(targetId, ParseStagedTargetKind(targetKind));
                var sense = new SenseBox(Guid.NewGuid());
                sense.UpdateAverageMetrics((float)metrics.AverageWordPosition, (float)metrics.AverageSentencePosition, (float)metrics.AverageSpread);
                if (!Core.AddTrustedSense(sense)) throw new InvalidOperationException("Core rejected the new trusted SenseBox.");
                NotifyStateChanged();
                return new TrustedSenseDto(sense.GetSenseID(), metrics.AverageWordPosition, metrics.AverageSentencePosition, metrics.AverageSpread, false);
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<TrustedUsageDto> CreateTrustedUsageAsync(CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var usage = new UsageBox();
                if (!Core.AddTrustedUsage(usage)) throw new InvalidOperationException("Core rejected the new trusted UsageBox.");
                NotifyStateChanged();
                return new TrustedUsageDto(usage.GetUsageID(), false);
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task UpdateUntrustedSymbolAsync(Guid symbolId, Guid senseId, CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                ValidateNonDefaultSense(senseId);
                if (!Core.UpdateUntrustedSymbol(symbolId, senseId)) throw new InvalidOperationException("The staged symbol was not updated. It may no longer exist or its sense may already be finalized.");
                NotifyStateChanged();
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task UpdateUntrustedWordAsync(Guid wordId, Guid senseId, Guid usageId, string partOfSpeech, CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                ValidateNonDefaultSense(senseId);
                if (usageId == Guid.Empty || usageId == LRD_Core.DefaultUsageId) throw new ArgumentException("Select a non-default trusted UsageBox.", nameof(usageId));
                if (!Enum.TryParse(partOfSpeech, ignoreCase: true, out PartOfSpeech pos) || !Enum.IsDefined(pos) || pos == PartOfSpeech.Unknown)
                    throw new ArgumentException("Select a known, non-Unknown part of speech.", nameof(partOfSpeech));
                if (!Core.UpdateUntrustedWord(wordId, senseId, usageId, pos)) throw new InvalidOperationException("The staged word was not updated. It may no longer exist or its classification may already be finalized.");
                NotifyStateChanged();
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task UpdateUntrustedSentenceAsync(Guid sentenceId, Guid senseId, CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                ValidateNonDefaultSense(senseId);
                if (!Core.UpdateUntrustedSentence(sentenceId, senseId)) throw new InvalidOperationException("The staged sentence was not updated. It may no longer exist, conflict with another sentence, or its sense may already be finalized.");
                NotifyStateChanged();
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<StagingPromotionResultDto> PromoteStagedSentenceToGroupAsync(Guid sentenceId, Guid groupId, CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (groupId == Guid.Empty) throw new ArgumentException("Select a trusted destination GroupBox.", nameof(groupId));

                Guid? trustedSentenceId = Core.ResolveOrPromoteUntrustedSentenceAndAddToTrustedGroup(sentenceId, groupId);
                if (!trustedSentenceId.HasValue)
                {
                    return new StagingPromotionResultDto(false, false, null,
                        "Promotion failed prevalidation. Resolve all placeholders and select a trusted group that does not already contain the staged sentence's canonical identity.");
                }
                NotifyStateChanged();
                return new StagingPromotionResultDto(true, true, trustedSentenceId,
                    $"Promoted sentence {trustedSentenceId.Value} and attached its canonical identity to GroupBox {groupId} through the prevalidated core operation.", true);
            }, cancellationToken);
        }

        private static bool IsPlaceholderSense(Guid? senseId) => !senseId.HasValue || senseId.Value == Guid.Empty || senseId.Value == LRD_Core.DefaultSenseId;

        private static bool IsPlaceholderUsage(Guid? usageId) => !usageId.HasValue || usageId.Value == Guid.Empty || usageId.Value == LRD_Core.DefaultUsageId;

        private static void ValidateNonDefaultSense(Guid senseId)
        {
            if (senseId == Guid.Empty || senseId == LRD_Core.DefaultSenseId) throw new ArgumentException("Select a non-default trusted SenseBox.", nameof(senseId));
        }

        private static bool IsStagedSymbolReady(Guid symbolId)
        {
            var trusted = Core.GetTrustedSymbolBox(symbolId);
            if (trusted is not null) return true;
            var staged = Core.GetUntrustedSymbolBox(symbolId);
            return staged is not null && staged.HasSymbolChar && !IsPlaceholderSense(staged.GetSenseID());
        }

        private static bool IsStagedWordReady(Guid wordId)
        {
            if (Core.GetTrustedWordBox(wordId) is not null) return true;
            var word = Core.GetUntrustedWordBox(wordId);
            if (word is null || IsPlaceholderSense(word.GetSenseID()) || IsPlaceholderUsage(word.GetUsageID())) return false;
            PartOfSpeech? pos = word.GetPartOfSpeech();
            var symbols = word.GetSymbols();
            return pos.HasValue && pos.Value != PartOfSpeech.Unknown && symbols is not null && symbols.Count > 0 && symbols.All(IsStagedSymbolReady);
        }

        private static NodeTargetKind ParseStagedTargetKind(string targetKind)
        {
            if (Enum.TryParse(targetKind, ignoreCase: true, out NodeTargetKind kind) &&
                (kind == NodeTargetKind.Sentence || kind == NodeTargetKind.Word || kind == NodeTargetKind.Symbol)) return kind;
            throw new ArgumentException("Metrics target must be a staged Sentence, Word, or Symbol.", nameof(targetKind));
        }

        private static string SuggestPartOfSpeech(string text)
        {
            if (text.Length > 0 && text.All(char.IsWhiteSpace)) return PartOfSpeech.Whitespace.ToString();
            if (text.Length > 0 && text.All(c => c is '+' or '-' or '*' or '/' or '^' or '=')) return PartOfSpeech.Function.ToString();
            if (text.Length > 0 && text.All(char.IsPunctuation)) return PartOfSpeech.Punctuation.ToString();
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return PartOfSpeech.Value.ToString();
            return PartOfSpeech.Unknown.ToString();
        }
    }
}
