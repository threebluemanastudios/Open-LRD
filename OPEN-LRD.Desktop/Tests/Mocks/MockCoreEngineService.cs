using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Services;
using OPEN_LRD.Gcide_Importer;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Desktop.Tests.Mocks
{
    public class MockCoreEngineService : ICoreEngineService
    {
        public event Action? StateChanged;

        public void RaiseStateChanged() => StateChanged?.Invoke();

        public bool IsInitialized { get; set; }
        public long CurrentGraphEpoch { get; set; } = 1;
        public int TrustedNodeCount { get; set; } = 10;
        public int UntrustedNodeCount { get; set; } = 2;
        public int TrustedLinkCount { get; set; } = 15;
        public bool OutputGateLoaded { get; set; } = true;
        public string StorageMode { get; set; } = "In-Memory Mutable";
        public bool IsMutableStorage => IsInitialized && StorageMode == "In-Memory Mutable";
        public bool IsModelLoaded { get; set; }
        public string LoadedModelSummary { get; set; } = "No .a12 model loaded";
        public bool LastEnableOutputGateArg { get; private set; } = true;
        public string? LastRcPrompt { get; private set; }
        public string? LastDirectPrompt { get; private set; }
        public RcRunOptionsDto? LastRcOptions { get; private set; }
        public DirectPromptOptionsDto? LastDirectOptions { get; private set; }

        public List<string> MutableStoreWarnings { get; } = new();
        public IReadOnlyList<string> StoreWarnings => MutableStoreWarnings;

        public DiskStoreMaterializeEstimateDto MaterializeEstimate { get; set; } = new(
            4, 500, 660_000_000, 1_500_000_000, 2_000_000_000, 8_000_000_000, true, true);
        public Func<CancellationToken, IProgress<DiskStoreMaterializeProgressDto>?, Task>? OnMaterialize { get; set; }

        public Func<bool, CancellationToken, Task>? OnInitializeCore { get; set; }
        public Func<CancellationToken, Task>? OnResetCore { get; set; }
        public Func<string, ImportOptionsDto, IProgress<ImportProgressDto>?, CancellationToken, Task<ImportProgressDto>>? OnIngestFileText { get; set; }
        public Func<string, Guid?, bool, CancellationToken, Task<DirectIngestResultDto>>? OnIngestDirectText { get; set; }
        public Func<string, CancellationToken, Task<QueryAnswerResultDto>>? OnAsk { get; set; }
        public Func<IProgress<A12VocabImportProgress>?, CancellationToken, Task<A12VocabImportResult>>? OnImportLoadedModelVocabulary { get; set; }
        public Func<IProgress<GcideA12CrossLinkProgress>?, CancellationToken, Task<GcideA12CrossLinkResult>>? OnCrossLinkGcideVocabulary { get; set; }
        public Func<string, RcRunOptionsDto, IProgress<InferenceStreamUpdateDto>?, CancellationToken, Task<QueryAnswerResultDto>>? OnRunRc { get; set; }
        public Func<string, DirectPromptOptionsDto, IProgress<InferenceStreamUpdateDto>?, CancellationToken, Task<QueryAnswerResultDto>>? OnRunDirectPrompt { get; set; }
        public Func<string, LiveReasoningOptionsDto, CancellationToken, Task<LiveReasoningSnapshotDto>>? OnCreateLiveReasoningSession { get; set; }
        public Func<CancellationToken, Task<LiveStepResultDto>>? OnSampleLiveReasoningToken { get; set; }
        public Func<int, CancellationToken, Task<LiveStepResultDto>>? OnCommitLiveReasoningToken { get; set; }
        public Action? OnCloseLiveReasoningSession { get; set; }
        public Func<LiveReasoningInterventionDto?, bool, CancellationToken, Task<LiveReasoningSnapshotDto>>? OnConfigureLiveReasoningIntervention { get; set; }
        public Func<int, CancellationToken, Task<LiveReasoningSnapshotDto>>? OnConfigureLiveReasoningTraceLayer { get; set; }
        public Func<LiveReasoningTokenControlsDto?, bool, CancellationToken, Task<LiveReasoningSnapshotDto>>? OnConfigureLiveReasoningTokenControls { get; set; }
        public Func<double, double, int, CancellationToken, Task<LiveReasoningSnapshotDto>>? OnConfigureLiveReasoningSampling { get; set; }
        public Func<string, int, CancellationToken, Task<IReadOnlyList<LiveTokenCandidateDto>>>? OnSearchLiveReasoningCandidates { get; set; }
        public Func<CancellationToken, Task<LiveReasoningSessionExportDto>>? OnExportLiveReasoningSession { get; set; }
        public Func<bool, CancellationToken, Task<LiveReasoningSnapshotDto>>? OnForkLiveReasoningBranch { get; set; }
        public Func<int, CancellationToken, Task<LiveReasoningSnapshotDto>>? OnActivateLiveReasoningBranch { get; set; }
        public Func<int, CancellationToken, Task<LiveReasoningSnapshotDto>>? OnDiscardLiveReasoningBranch { get; set; }
        public string? LastLivePrompt { get; private set; }
        public LiveReasoningOptionsDto? LastLiveOptions { get; private set; }
        public int? LastLiveCommittedTokenId { get; private set; }
        public LiveReasoningInterventionDto? LastLiveIntervention { get; private set; }
        public bool? LastLiveInterventionPersistent { get; private set; }
        public int? LastLiveTraceLayer { get; private set; }
        public LiveReasoningTokenControlsDto? LastLiveTokenControls { get; private set; }
        public bool? LastLiveTokenControlsPersistent { get; private set; }
        public (double Temperature, double TopP, int TopK)? LastLiveSampling { get; private set; }
        public (string Query, int Limit)? LastLiveSearch { get; private set; }
        public int ExportCalls { get; private set; }
        public bool? LastLiveForkActivate { get; private set; }
        public int? LastLiveActivatedBranchId { get; private set; }
        public int? LastLiveDiscardedBranchId { get; private set; }
        public int LiveSampleCalls { get; private set; }
        public int LiveCloseCalls { get; private set; }
        public bool HasActiveLiveReasoningSession => liveSessionActive;
        private bool liveSessionActive;
        public Func<int, int, CancellationToken, Task<VisualizerSnapshotDto>>? OnBuildGraphSnapshot { get; set; }
        public Func<CancellationToken, Task<VisualizerOverviewDto>>? OnBuildVisualizerOverview { get; set; }
        public Func<VisualizerScopeRequest, CancellationToken, Task<VisualizerScopeDto>>? OnGetVisualizerScope { get; set; }
        public Func<IReadOnlyList<Guid>, int, CancellationToken, Task<VisualizerNeighborResultDto>>? OnGetVisualizerNeighbors { get; set; }

        private IReadOnlyList<VisualizerNodeDto>? lastSnapshotNodes;
        private IReadOnlyList<VisualizerLinkDto>? lastSnapshotLinks;
        private VisualizerLayoutDto? lastSnapshotLayout;
        public Func<CancellationToken, Task<IReadOnlyList<TensorStatistics>>>? OnGetLoadedModelTensorStatistics { get; set; }
        public Func<int, int, double, CancellationToken, Task<IReadOnlyList<VisualizerTokenSimilarityDto>>>? OnGetLoadedModelTokenSimilarities { get; set; }
        public Func<int, CancellationToken, Task<IReadOnlyList<ProjectionNorm>>>? OnGetLoadedModelTokenProjectionNorms { get; set; }

        public List<VisualizerNodeDto> MockSnapshotNodes { get; } = new()
        {
            new VisualizerNodeDto(
                Guid.Parse("11111111-1111-1111-1111-111111111111"),
                "Node1",
                "Word",
                1.5, 2.0, -0.5,
                1.0, 0.9, 50, 120, 200,
                Guid.Parse("aaaaaaaa-1111-1111-1111-111111111111"),
                true, "Implies", 0.85, "Word: Node1", 2, 0, 1, "Word:trusted"),
            new VisualizerNodeDto(
                Guid.Parse("22222222-2222-2222-2222-222222222222"),
                "Node2",
                "Sentence",
                -2.0, 1.0, 3.0,
                1.2, 0.8, 200, 100, 50,
                Guid.Parse("bbbbbbbb-2222-2222-2222-222222222222"),
                false, "ContainsWord", 0.7, "Sentence: Node2", 0, 0, 1, "Sentence:untrusted")
        };

        public Dictionary<string, int> MockPersistedClusterCounts { get; } = new(StringComparer.Ordinal);

        public List<VisualizerLinkDto> MockSnapshotLinks { get; } = new()
        {
            new VisualizerLinkDto(
                Guid.Parse("11111111-1111-1111-1111-111111111111"),
                Guid.Parse("22222222-2222-2222-2222-222222222222"),
                "ContainsWord",
                0.9,
                Guid.Parse("99999999-9999-9999-9999-999999999999"),
                "Node1",
                "Node2",
                "step:1",
                "Reasoning",
                "Workbench",
                DateTimeOffset.UtcNow,
                0.1,
                0.05)
        };

        public VisualizerLayoutDto MockSnapshotLayout { get; } = new(
            new[]
            {
                new VisualizerLayoutBucketDto("Word:trusted", "Word", true, 12.0, 0.0, 0.0, 6.0),
                new VisualizerLayoutBucketDto("Sentence:untrusted", "Sentence", false, -12.0, 0.0, 0.0, 7.0)
            },
            0.0,
            0.0,
            0.0);

        public async Task InitializeCoreAsync(
            bool enableOutputGate = true,
            string? expectedOutputGateSha256 = null,
            CancellationToken cancellationToken = default)
        {
            LastEnableOutputGateArg = enableOutputGate;
            if (OnInitializeCore is not null)
            {
                await OnInitializeCore(enableOutputGate, cancellationToken);
            }
            IsInitialized = true;
            OutputGateLoaded = enableOutputGate;
            StorageMode = "In-Memory Mutable";
            CurrentGraphEpoch++;
        }

        public async Task ResetCoreAsync(CancellationToken cancellationToken = default)
        {
            if (OnResetCore is not null)
            {
                await OnResetCore(cancellationToken);
            }
            IsInitialized = false;
            OutputGateLoaded = false;
            StorageMode = "Uninitialized";
            TrustedNodeCount = 0;
            UntrustedNodeCount = 0;
            TrustedLinkCount = 0;
            CurrentGraphEpoch++;
        }

        public Task<IReadOnlyList<SourceSummaryDto>> GetProvenanceCatalogAsync(CancellationToken cancellationToken = default)
        {
            IReadOnlyList<SourceSummaryDto> list = new[]
            {
                new SourceSummaryDto(
                    Guid.Parse("f4c4b814-5eed-4d1c-8ac3-000000000002"),
                    "User",
                    new[] { new GroupSummaryDto(Guid.Parse("f4c4b814-5eed-4d1c-8ac3-000000000102"), "TextBox", 0) }),
                new SourceSummaryDto(
                    Guid.Parse("f4c4b814-5eed-4d1c-8ac3-000000000003"),
                    "Import",
                    new[] { new GroupSummaryDto(Guid.Parse("f4c4b814-5eed-4d1c-8ac3-000000000104"), "FileLoad", 0) })
            };
            return Task.FromResult(list);
        }

        public Func<string, CancellationToken, IProgress<A12ModelLoadProgressDto>?, Task>? OnLoadModelWeights { get; set; }

        public Task StreamCheckpointsAsync(string directoryPath, CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            progress?.Report(new StoreOperationProgressDto(0, "Exporting checkpoint"));
            progress?.Report(new StoreOperationProgressDto(100, "Checkpoint export complete"));
            return Task.CompletedTask;
        }

        public Task ImportCheckpointAsync(string directoryPath, bool replaceExisting = true, bool incomingLayoutWins = false,
            CancellationToken cancellationToken = default, IProgress<StoreOperationProgressDto>? progress = null)
        {
            progress?.Report(new StoreOperationProgressDto(0, "Importing checkpoint"));
            IsInitialized = true;
            CurrentGraphEpoch++;
            progress?.Report(new StoreOperationProgressDto(100, "Checkpoint import complete"));
            return Task.CompletedTask;
        }

        public Task OpenDiskStoreAsync(string directoryPath, CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            progress?.Report(new StoreOperationProgressDto(0, "Opening disk store"));
            IsInitialized = true;
            StorageMode = "Disk-Paged Read-Only";
            progress?.Report(new StoreOperationProgressDto(100, "Disk store opened"));
            return Task.CompletedTask;
        }

        public Task<DiskStoreMaterializeEstimateDto> GetMaterializeEstimateAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(MaterializeEstimate);
        }

        public async Task MaterializeDiskStoreAsync(
            CancellationToken cancellationToken = default,
            IProgress<DiskStoreMaterializeProgressDto>? progress = null,
            IProgress<StoreOperationProgressDto>? storeProgress = null)
        {
            storeProgress?.Report(new StoreOperationProgressDto(0, "Preparing materialize"));
            if (OnMaterialize is not null)
            {
                await OnMaterialize(cancellationToken, progress);
            }
            else
            {
                progress?.Report(new DiskStoreMaterializeProgressDto("Loading senses", 1, 1));
                StorageMode = "In-Memory Mutable";
            }
            storeProgress?.Report(new StoreOperationProgressDto(100, "Materialize complete"));
        }

        public Task FlushDiskStoreAsync(CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            progress?.Report(new StoreOperationProgressDto(100, "Flush complete"));
            return Task.CompletedTask;
        }

        public Task CompactDiskStoreAsync(CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            progress?.Report(new StoreOperationProgressDto(100, "Compact complete"));
            return Task.CompletedTask;
        }

        public Task ValidateDiskStoreAsync(CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            progress?.Report(new StoreOperationProgressDto(100, "Validation complete"));
            return Task.CompletedTask;
        }

        public Task UpgradeLegacyStoreAsync(CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null)
        {
            StorageMode = "In-Memory Mutable";
            progress?.Report(new StoreOperationProgressDto(100, "Legacy store upgraded"));
            return Task.CompletedTask;
        }

        public Task<DiskStoreDiagnosticsDto> GetDiagnosticsAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new DiskStoreDiagnosticsDto(16, 500, 120, 10, null, StorageMode, 4, "C:\\store"));
        }

        public Task<IReadOnlyDictionary<string, int>> GetPersistedClusterCountsAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyDictionary<string, int>>(
                new Dictionary<string, int>(MockPersistedClusterCounts, StringComparer.Ordinal));
        }

        public Task<ImportProgressDto> IngestFileTextAsync(
            string filePath,
            ImportOptionsDto options,
            IProgress<ImportProgressDto>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (OnIngestFileText is not null)
            {
                return OnIngestFileText(filePath, options, progress, cancellationToken);
            }

            progress?.Report(new ImportProgressDto(1, 1, options.IsDryRun ? 0 : 1, 0, 0, "Processed 1 of 1 chunks", 100));
            return Task.FromResult(new ImportProgressDto(1, 1, options.IsDryRun ? 0 : 1, 0, 0, "Complete", 100, Guid.NewGuid(), options.SourceId));
        }

        public Task<DirectIngestResultDto> IngestDirectTextAsync(
            string text,
            Guid? topicId = null,
            bool isDryRun = false,
            CancellationToken cancellationToken = default)
        {
            if (OnIngestDirectText is not null)
            {
                return OnIngestDirectText(text, topicId, isDryRun, cancellationToken);
            }

            return Task.FromResult(new DirectIngestResultDto(1, isDryRun ? 0 : 1, Guid.NewGuid(), topicId ?? Guid.NewGuid(), "Success"));
        }

        public Task<IReadOnlyList<NodeSummaryDto>> SearchNodesAsync(
            string? query = null,
            string? targetKind = null,
            bool includeUntrusted = true,
            int limit = 100,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<NodeSummaryDto> nodes = new[]
            {
                new NodeSummaryDto(
                    MockSnapshotNodes[0].Id,
                    MockSnapshotNodes[0].TargetId,
                    "Word",
                    "Node1",
                    "Word: Node1",
                    true,
                    "Implies",
                    0.85,
                    0.9,
                    1)
            };
            return Task.FromResult(nodes);
        }

        public Task<Guid> AddSemanticLinkAsync(
            Guid sourceNodeId,
            Guid targetNodeId,
            string relationType,
            double confidence,
            string? label = null,
            bool asReasoningLink = true,
            CancellationToken cancellationToken = default)
        {
            TrustedLinkCount++;
            return Task.FromResult(Guid.NewGuid());
        }

        public Task<PathSearchOutcomeDto> FindBestPathsAsync(
            Guid sourceNodeId,
            Guid targetNodeId,
            LinkLearningParamsDto options,
            CancellationToken cancellationToken = default)
        {
            if (sourceNodeId == targetNodeId)
            {
                return Task.FromResult(new PathSearchOutcomeDto(false, double.NegativeInfinity, false, Array.Empty<CandidateDisplayRow>(), "No path."));
            }

            var paths = new[]
            {
                new CandidateDisplayRow(targetNodeId, "Node2", "Word", 0.9, -0.105, 1, "Implies", "Node1 -[Implies]-> Node2", 0.0)
            };
            return Task.FromResult(new PathSearchOutcomeDto(true, -0.105, false, paths, "Found 1 path."));
        }

        public Task<LinkFeedbackOutcomeDto> ApplyLinkFeedbackAsync(
            Guid sourceNodeId,
            Guid targetNodeId,
            double observedOutcome,
            double learningRate,
            LinkLearningParamsDto options,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new LinkFeedbackOutcomeDto(true, 0.8, 0.22, 0.15, 1, "Feedback applied."));
        }

        public Task<string> EvaluateExpressionAsync(
            string operation,
            string expression,
            string variable = "x",
            double numericValue = 0.0,
            int derivativeOrder = 1,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult($"{operation}({expression}) = 2*x");
        }

        public IReadOnlyList<SkillCapabilityDto> GetSkillCapabilities()
        {
            return new[]
            {
                new SkillCapabilityDto("Math_1.Gcd", "Gcd", new[] { "long", "long" }, "long", true),
                new SkillCapabilityDto("SymbolicSkills.Simplify", "Simplify", new[] { "string" }, "string", true)
            };
        }

        public Task<SkillDispatchResultDto> DispatchSkillFunctionAsync(
            string functionKey,
            IReadOnlyList<SkillArgumentDto> arguments,
            string? expectedUnit = null,
            bool stageFunction = false,
            bool promoteTrusted = false,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new SkillDispatchResultDto(
                functionKey,
                "42",
                "long",
                expectedUnit,
                true,
                true,
                stageFunction || promoteTrusted ? Guid.NewGuid() : null,
                promoteTrusted));
        }

        public Task LoadModelWeightsAsync(string a12FilePath, CancellationToken cancellationToken = default,
            IProgress<A12ModelLoadProgressDto>? progress = null)
        {
            if (OnLoadModelWeights is not null)
            {
                return OnLoadModelWeights(a12FilePath, cancellationToken, progress);
            }
            progress?.Report(new A12ModelLoadProgressDto(0, "Verifying SHA-256 trailer"));
            IsModelLoaded = true;
            LoadedModelSummary = $"MockModel ({a12FilePath.Trim()})";
            progress?.Report(new A12ModelLoadProgressDto(100, "Model loaded"));
            StateChanged?.Invoke();
            return Task.CompletedTask;
        }

        public Task<A12VocabImportResult> ImportLoadedModelVocabularyAsync(
            IProgress<A12VocabImportProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (OnImportLoadedModelVocabulary is not null)
            {
                return OnImportLoadedModelVocabulary(progress, cancellationToken);
            }

            return Task.FromResult(new A12VocabImportResult(
                "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                tokenCount: 0, tokensAdded: 0, tokensReused: 0, mergeCount: 0,
                linksAdded: 0, linksSkipped: 0, tokenWordIds: new Dictionary<int, Guid>()));
        }

        public Task<GcideA12CrossLinkResult> CrossLinkGcideVocabularyAsync(
            IProgress<GcideA12CrossLinkProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (OnCrossLinkGcideVocabulary is not null)
            {
                return OnCrossLinkGcideVocabulary(progress, cancellationToken);
            }
            return Task.FromResult(new GcideA12CrossLinkResult(
                "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                Guid.NewGuid(), 0, 0, 0, 0, 0, 0, 0));
        }

        public void UnloadModelWeights()
        {
            IsModelLoaded = false;
            LoadedModelSummary = "No .a12 model loaded";
            StateChanged?.Invoke();
        }

        public Task AttachLoraAdapterAsync(string loraFilePath, CancellationToken cancellationToken = default)
        {
            LoadedModelSummary += " + LoRA";
            StateChanged?.Invoke();
            return Task.CompletedTask;
        }

        public void DetachLoraAdapter()
        {
            LoadedModelSummary = LoadedModelSummary.Replace(" + LoRA", string.Empty);
            StateChanged?.Invoke();
        }

        public Task<QueryAnswerResultDto> RunRcInferenceAsync(
            string problemPrompt,
            RcRunOptionsDto options,
            IProgress<InferenceStreamUpdateDto>? streamProgress = null,
            CancellationToken cancellationToken = default)
        {
            string trimmed = problemPrompt.Trim();
            LastRcPrompt = trimmed;
            LastRcOptions = options;
            if (OnRunRc is not null)
            {
                return OnRunRc(trimmed, options, streamProgress, cancellationToken);
            }

            var rTurn = new TurnDisplayRow(1, "Reasoning", "Step-by-step reasoning... \\boxed{391}", DateTime.UtcNow, false, 32, 24);
            var sTurn = new TurnDisplayRow(2, "Summary", "Summary of multiplication: 391.", DateTime.UtcNow, false, 56, 12);

            streamProgress?.Report(new InferenceStreamUpdateDto("Round 1/2 (Reasoning): batched prefill (32 prompt tok)...", string.Empty, null));
            streamProgress?.Report(new InferenceStreamUpdateDto("Round 1/2 (Reasoning): generating 12/128 tok...", "Step-by-step...", null));
            streamProgress?.Report(new InferenceStreamUpdateDto("Round 1/2 (Reasoning): completed (24 tok).", "[Turn 1 - Reasoning]\nStep-by-step reasoning... \\boxed{391}", rTurn));
            streamProgress?.Report(new InferenceStreamUpdateDto("Round 1/2 (Summary): completed (12 tok).", "[Turn 1 - Reasoning]\nStep-by-step reasoning... \\boxed{391}\n\n---\n\n[Turn 2 - Summary]\nSummary of multiplication: 391.", sTurn));

            var turns = new List<TurnDisplayRow>
            {
                new(0, "Problem", trimmed, DateTime.UtcNow),
                rTurn,
                sTurn
            };
            return Task.FromResult(new QueryAnswerResultDto(
                "391",
                "[Turn 1 - Reasoning]\nStep-by-step reasoning... \\boxed{391}",
                false,
                null,
                Array.Empty<CandidateDisplayRow>(),
                turns,
                Guid.NewGuid(),
                options.AutoStageBoxedAnswer ? Guid.NewGuid() : null));
        }

        public Task<QueryAnswerResultDto> RunDirectPromptAsync(
            string prompt,
            DirectPromptOptionsDto options,
            IProgress<InferenceStreamUpdateDto>? streamProgress = null,
            CancellationToken cancellationToken = default)
        {
            string trimmed = prompt.Trim();
            LastDirectPrompt = trimmed;
            LastDirectOptions = options;
            if (OnRunDirectPrompt is not null)
            {
                return OnRunDirectPrompt(trimmed, options, streamProgress, cancellationToken);
            }

            var outTurn = new TurnDisplayRow(2, "Assistant", $"Hello! You said: {trimmed}", DateTime.UtcNow, false, 8, 6);
            streamProgress?.Report(new InferenceStreamUpdateDto("Direct Prompt: batched prefill (8 prompt tok)...", string.Empty, null));
            streamProgress?.Report(new InferenceStreamUpdateDto("Direct Prompt: generating 3/256 tok...", "Hello!", null));
            streamProgress?.Report(new InferenceStreamUpdateDto("Direct Prompt complete (6 tok).", outTurn.Content, outTurn));

            var turns = new List<TurnDisplayRow>
            {
                new(1, "User", trimmed, DateTime.UtcNow, false, 8, 0),
                outTurn
            };
            return Task.FromResult(new QueryAnswerResultDto(outTurn.Content, outTurn.Content, false, null, Array.Empty<CandidateDisplayRow>(), turns));
        }

        public async Task<LiveReasoningSnapshotDto> CreateLiveReasoningSessionAsync(
            string prompt,
            LiveReasoningOptionsDto options,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastLivePrompt = prompt;
            LastLiveOptions = options;
            if (OnCreateLiveReasoningSession is not null)
            {
                LiveReasoningSnapshotDto snapshot = await OnCreateLiveReasoningSession(prompt, options, cancellationToken);
                liveSessionActive = true;
                return snapshot;
            }
            liveSessionActive = true;
            var branch = new LiveReasoningBranchDto(0, null, 0, true, false, null, string.Empty, Array.Empty<LiveTokenPieceDto>());
            return new LiveReasoningSnapshotDto(
                1,
                new LiveTokenPieceDto(0, "prompt", "prompt"),
                branch,
                new[] { branch },
                null,
                options.Temperature,
                options.TopP,
                options.TopK,
                options.Seed);
        }

        public async Task<LiveStepResultDto> SampleLiveReasoningTokenAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LiveSampleCalls++;
            if (OnSampleLiveReasoningToken is not null)
            {
                return await OnSampleLiveReasoningToken(cancellationToken);
            }
            throw new InvalidOperationException("No mock live sample delegate configured.");
        }

        public async Task<LiveStepResultDto> CommitLiveReasoningTokenAsync(int tokenId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastLiveCommittedTokenId = tokenId;
            if (OnCommitLiveReasoningToken is not null)
            {
                return await OnCommitLiveReasoningToken(tokenId, cancellationToken);
            }
            throw new InvalidOperationException("No mock live commit delegate configured.");
        }

        public async Task<LiveReasoningSnapshotDto> ConfigureLiveReasoningInterventionAsync(
            LiveReasoningInterventionDto? intervention,
            bool persistent = false,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastLiveIntervention = intervention;
            LastLiveInterventionPersistent = persistent;
            if (OnConfigureLiveReasoningIntervention is not null)
            {
                return await OnConfigureLiveReasoningIntervention(intervention, persistent, cancellationToken);
            }
            throw new InvalidOperationException("No mock live intervention delegate configured.");
        }

        public async Task<LiveReasoningSnapshotDto> ConfigureLiveReasoningTraceLayerAsync(
            int layer,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastLiveTraceLayer = layer;
            if (OnConfigureLiveReasoningTraceLayer is not null)
            {
                return await OnConfigureLiveReasoningTraceLayer(layer, cancellationToken);
            }
            throw new InvalidOperationException("No mock live trace-layer delegate configured.");
        }

        public async Task<LiveReasoningSnapshotDto> ConfigureLiveReasoningTokenControlsAsync(
            LiveReasoningTokenControlsDto? controls,
            bool persistent = false,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastLiveTokenControls = controls;
            LastLiveTokenControlsPersistent = persistent;
            if (OnConfigureLiveReasoningTokenControls is not null)
            {
                return await OnConfigureLiveReasoningTokenControls(controls, persistent, cancellationToken);
            }
            throw new InvalidOperationException("No mock live token-controls delegate configured.");
        }

        public async Task<LiveReasoningSnapshotDto> ConfigureLiveReasoningSamplingAsync(
            double temperature,
            double topP,
            int topK,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastLiveSampling = (temperature, topP, topK);
            if (OnConfigureLiveReasoningSampling is not null)
            {
                return await OnConfigureLiveReasoningSampling(temperature, topP, topK, cancellationToken);
            }
            throw new InvalidOperationException("No mock live sampling delegate configured.");
        }

        public async Task<IReadOnlyList<LiveTokenCandidateDto>> SearchLiveReasoningCandidatesAsync(
            string query,
            int limit = 32,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastLiveSearch = (query, limit);
            if (OnSearchLiveReasoningCandidates is not null)
            {
                return await OnSearchLiveReasoningCandidates(query, limit, cancellationToken);
            }
            throw new InvalidOperationException("No mock live candidate-search delegate configured.");
        }

        public async Task<LiveReasoningSessionExportDto> ExportLiveReasoningSessionAsync(
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExportCalls++;
            if (OnExportLiveReasoningSession is not null)
            {
                return await OnExportLiveReasoningSession(cancellationToken);
            }
            throw new InvalidOperationException("No mock live export delegate configured.");
        }

        public async Task<LiveReasoningSnapshotDto> ForkLiveReasoningBranchAsync(
            bool activate = true,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastLiveForkActivate = activate;
            if (OnForkLiveReasoningBranch is not null)
            {
                return await OnForkLiveReasoningBranch(activate, cancellationToken);
            }
            throw new InvalidOperationException("No mock live fork delegate configured.");
        }

        public async Task<LiveReasoningSnapshotDto> ActivateLiveReasoningBranchAsync(
            int branchId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastLiveActivatedBranchId = branchId;
            if (OnActivateLiveReasoningBranch is not null)
            {
                return await OnActivateLiveReasoningBranch(branchId, cancellationToken);
            }
            throw new InvalidOperationException("No mock live activate-branch delegate configured.");
        }

        public async Task<LiveReasoningSnapshotDto> DiscardLiveReasoningBranchAsync(
            int branchId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastLiveDiscardedBranchId = branchId;
            if (OnDiscardLiveReasoningBranch is not null)
            {
                return await OnDiscardLiveReasoningBranch(branchId, cancellationToken);
            }
            throw new InvalidOperationException("No mock live discard-branch delegate configured.");
        }

        public void CloseLiveReasoningSession()
        {
            liveSessionActive = false;
            LiveCloseCalls++;
            OnCloseLiveReasoningSession?.Invoke();
        }

        public bool TryCloseLiveReasoningSession()
        {
            CloseLiveReasoningSession();
            return true;
        }

        public Task<Guid> StageRcAnswerAsync(Guid sessionId, string boxedAnswer, CancellationToken cancellationToken = default)
        {
            UntrustedNodeCount++;
            return Task.FromResult(Guid.NewGuid());
        }

        public Task<QueryAnswerResultDto> AskAsync(string query, CancellationToken cancellationToken = default)
        {
            if (OnAsk is not null)
            {
                return OnAsk(query, cancellationToken);
            }

            var candidates = new List<CandidateDisplayRow>
            {
                new(Guid.NewGuid(), "TargetConcept", "Word", 0.95, 0.95, 1, "Implies", "NodeA -> NodeB")
            };
            var turns = new List<TurnDisplayRow>
            {
                new(1, "User", query, DateTime.UtcNow),
                new(2, "Core", "Simulated answer", DateTime.UtcNow)
            };

            return Task.FromResult(new QueryAnswerResultDto("Simulated answer", "Detailed explanation", false, null, candidates, turns));
        }

        public async Task<VisualizerSnapshotDto> BuildGraphSnapshotAsync(
            int maxNodes = 5000,
            int maxLinks = 15000,
            CancellationToken cancellationToken = default,
            IProgress<VisualizerSnapshotProgressDto>? progress = null)
        {
            progress?.Report(new VisualizerSnapshotProgressDto(2, "Starting snapshot build"));
            if (OnBuildGraphSnapshot is not null)
            {
                VisualizerSnapshotDto hooked = await OnBuildGraphSnapshot(maxNodes, maxLinks, cancellationToken);
                lastSnapshotNodes = hooked.Nodes;
                lastSnapshotLinks = hooked.Links;
                lastSnapshotLayout = hooked.Layout;
                progress?.Report(new VisualizerSnapshotProgressDto(100, "Snapshot complete"));
                return hooked;
            }

            progress?.Report(new VisualizerSnapshotProgressDto(15, "Fetched node presentations"));
            progress?.Report(new VisualizerSnapshotProgressDto(100, "Snapshot complete"));
            lastSnapshotNodes = MockSnapshotNodes.ToArray();
            lastSnapshotLinks = MockSnapshotLinks.ToArray();
            lastSnapshotLayout = MockSnapshotLayout;
            return new VisualizerSnapshotDto(
                MockSnapshotNodes.ToArray(),
                MockSnapshotLinks.ToArray(),
                MockSnapshotNodes.Count,
                MockSnapshotLinks.Count(link => !link.IsVisualOnly),
                1,
                MockSnapshotLayout);
        }

        private IReadOnlyList<VisualizerNodeDto> SphereSourceNodes => lastSnapshotNodes ?? MockSnapshotNodes;
        private IReadOnlyList<VisualizerLinkDto> SphereSourceLinks => lastSnapshotLinks ?? MockSnapshotLinks;
        private VisualizerLayoutDto? SphereSourceLayout => lastSnapshotLayout ?? MockSnapshotLayout;

        public async Task<VisualizerOverviewDto> BuildVisualizerOverviewAsync(
            CancellationToken cancellationToken = default,
            IProgress<VisualizerSnapshotProgressDto>? progress = null)
        {
            progress?.Report(new VisualizerSnapshotProgressDto(2, "Starting sphere-first overview build"));
            cancellationToken.ThrowIfCancellationRequested();
            if (OnBuildVisualizerOverview is not null)
            {
                VisualizerOverviewDto hooked = await OnBuildVisualizerOverview(cancellationToken);
                progress?.Report(new VisualizerSnapshotProgressDto(100, "Overview complete"));
                return hooked;
            }

            IReadOnlyList<VisualizerNodeDto> nodes = SphereSourceNodes;
            IReadOnlyList<VisualizerLinkDto> links = SphereSourceLinks;
            VisualizerLayoutDto? layout = SphereSourceLayout;
            var buckets = new List<VisualizerOverviewBucketDto>();
            if (layout is not null)
            {
                foreach (VisualizerLayoutBucketDto bucket in layout.Buckets)
                {
                    var bucketNodes = nodes.Where(node =>
                        string.Equals(node.LayoutBucketKey, bucket.Key, StringComparison.Ordinal)).ToList();
                    var subClusters = bucketNodes
                        .Where(node => !string.IsNullOrWhiteSpace(node.ClusterKey))
                        .GroupBy(node => node.ClusterKey!, StringComparer.Ordinal)
                        .OrderBy(group => group.Key, StringComparer.Ordinal)
                        .Select(group => new VisualizerOverviewSubClusterDto(group.Key, group.Count()))
                        .ToArray();
                    var bucketNodeIds = new HashSet<Guid>(bucketNodes.Select(node => node.Id));
                    int linkCount = links.Count(link => !link.IsVisualOnly &&
                        bucketNodeIds.Contains(link.SourceId) && bucketNodeIds.Contains(link.TargetId));
                    buckets.Add(new VisualizerOverviewBucketDto(
                        bucket.Key,
                        bucket.TargetKind,
                        bucket.IsTrusted,
                        bucket.CenterX,
                        bucket.CenterY,
                        bucket.CenterZ,
                        bucket.Radius,
                        bucketNodes.Count,
                        linkCount,
                        subClusters));
                }
            }

            var bucketByNodeId = nodes
                .Where(node => !string.IsNullOrWhiteSpace(node.LayoutBucketKey))
                .ToDictionary(node => node.Id, node => node.LayoutBucketKey);
            var aggregates = new Dictionary<(string Source, string Target), (int Count, double Confidence)>();
            foreach (VisualizerLinkDto link in links.Where(candidate => !candidate.IsVisualOnly))
            {
                if (!bucketByNodeId.TryGetValue(link.SourceId, out string? sourceBucket) ||
                    !bucketByNodeId.TryGetValue(link.TargetId, out string? targetBucket) ||
                    string.Equals(sourceBucket, targetBucket, StringComparison.Ordinal))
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

            progress?.Report(new VisualizerSnapshotProgressDto(100, "Overview complete"));
            return new VisualizerOverviewDto(
                buckets,
                aggregates
                    .Select(pair => new VisualizerAggregatedInterClusterLinkDto(
                        pair.Key.Source, pair.Key.Target, pair.Value.Count, pair.Value.Confidence))
                    .OrderBy(link => link.SourceBucketKey, StringComparer.Ordinal)
                    .ThenBy(link => link.TargetBucketKey, StringComparer.Ordinal)
                    .ToArray(),
                nodes.Count,
                links.Count(link => !link.IsVisualOnly),
                layout);
        }

        public Task<VisualizerScopeDto> GetVisualizerScopeAsync(
            VisualizerScopeRequest request,
            CancellationToken cancellationToken = default,
            IProgress<VisualizerSnapshotProgressDto>? progress = null)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();
            if (OnGetVisualizerScope is not null)
            {
                return OnGetVisualizerScope(request, cancellationToken);
            }

            string bucketKey = request.BucketKey ?? string.Empty;
            string? clusterKey = string.IsNullOrWhiteSpace(request.ClusterKey) ? null : request.ClusterKey;
            IReadOnlyList<VisualizerLinkDto> links = SphereSourceLinks;
            var scopedAll = SphereSourceNodes
                .Where(node => string.Equals(node.LayoutBucketKey, bucketKey, StringComparison.Ordinal) &&
                               (clusterKey is null || string.Equals(node.ClusterKey, clusterKey, StringComparison.Ordinal)))
                .OrderBy(node => node.Id)
                .ToList();
            var scopedSet = new HashSet<Guid>(scopedAll.Select(node => node.Id));
            var page = scopedAll
                .Skip(Math.Max(0, request.Offset))
                .Take(Math.Max(0, request.MaxNodes))
                .ToList();
            var pageSet = new HashSet<Guid>(page.Select(node => node.Id));
            VisualizerLinkDto[] pageLinks = links
                .Where(link => pageSet.Contains(link.SourceId) && pageSet.Contains(link.TargetId))
                .OrderBy(link => link.AssertionId)
                .ThenBy(link => link.SourceId)
                .ThenBy(link => link.TargetId)
                .ToArray();
            int totalLinks = links.Count(link => scopedSet.Contains(link.SourceId) && scopedSet.Contains(link.TargetId));
            bool truncated = request.Offset + page.Count < scopedAll.Count || pageLinks.Length > Math.Max(0, request.MaxLinks);
            return Task.FromResult(new VisualizerScopeDto(
                page,
                pageLinks.Take(Math.Max(0, request.MaxLinks)).ToArray(),
                scopedAll.Count,
                totalLinks,
                truncated,
                bucketKey,
                clusterKey));
        }

        public Task<VisualizerNeighborResultDto> GetVisualizerNeighborsAsync(
            IReadOnlyList<Guid> frontierNodeIds,
            int maxNeighbors,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(frontierNodeIds);
            cancellationToken.ThrowIfCancellationRequested();
            if (OnGetVisualizerNeighbors is not null)
            {
                return OnGetVisualizerNeighbors(frontierNodeIds, maxNeighbors, cancellationToken);
            }

            int cap = Math.Clamp(maxNeighbors, 0, 32);
            var frontierSet = new HashSet<Guid>(frontierNodeIds);
            IReadOnlyList<VisualizerLinkDto> links = SphereSourceLinks;
            var candidates = new Dictionary<Guid, (double Confidence, List<VisualizerLinkDto> Links)>();
            foreach (VisualizerLinkDto link in links)
            {
                Guid otherId;
                if (frontierSet.Contains(link.SourceId)) otherId = link.TargetId;
                else if (frontierSet.Contains(link.TargetId)) otherId = link.SourceId;
                else continue;
                if (otherId == Guid.Empty || frontierSet.Contains(otherId)) continue;
                if (!candidates.TryGetValue(otherId, out var candidate))
                {
                    candidate = (double.NegativeInfinity, new List<VisualizerLinkDto>());
                }
                double confidence = double.IsFinite(link.Confidence) ? link.Confidence : double.NegativeInfinity;
                if (confidence > candidate.Confidence) candidate.Confidence = confidence;
                candidate.Links.Add(link);
                candidates[otherId] = candidate;
            }

            Guid[] selected = candidates
                .OrderByDescending(pair => pair.Value.Confidence)
                .ThenBy(pair => pair.Key)
                .Take(cap)
                .Select(pair => pair.Key)
                .ToArray();
            var selectedSet = new HashSet<Guid>(selected);
            var nodesById = SphereSourceNodes.ToDictionary(node => node.Id);
            VisualizerNodeDto[] selectedNodes = selected
                .Where(nodesById.ContainsKey)
                .Select(id => nodesById[id])
                .ToArray();
            VisualizerLinkDto[] selectedLinks = selected
                .Where(selectedSet.Contains)
                .SelectMany(id => candidates[id].Links)
                .OrderBy(link => link.AssertionId)
                .ThenBy(link => link.SourceId)
                .ThenBy(link => link.TargetId)
                .ToArray();
            return Task.FromResult(new VisualizerNeighborResultDto(selectedNodes, selectedLinks));
        }

        public Task<IReadOnlyList<TensorStatistics>> GetLoadedModelTensorStatisticsAsync(
            CancellationToken cancellationToken = default)
        {
            if (OnGetLoadedModelTensorStatistics is not null)
            {
                return OnGetLoadedModelTensorStatistics(cancellationToken);
            }
            return Task.FromResult<IReadOnlyList<TensorStatistics>>(Array.Empty<TensorStatistics>());
        }

        public Task<IReadOnlyList<VisualizerTokenSimilarityDto>> GetLoadedModelTokenSimilaritiesAsync(
            int tokenId,
            int topK,
            double minimumCosine,
            CancellationToken cancellationToken = default)
        {
            if (OnGetLoadedModelTokenSimilarities is not null)
            {
                return OnGetLoadedModelTokenSimilarities(tokenId, topK, minimumCosine, cancellationToken);
            }
            return Task.FromResult<IReadOnlyList<VisualizerTokenSimilarityDto>>(Array.Empty<VisualizerTokenSimilarityDto>());
        }

        public Task<IReadOnlyList<ProjectionNorm>> GetLoadedModelTokenProjectionNormsAsync(
            int tokenId,
            CancellationToken cancellationToken = default)
        {
            if (OnGetLoadedModelTokenProjectionNorms is not null)
            {
                return OnGetLoadedModelTokenProjectionNorms(tokenId, cancellationToken);
            }
            return Task.FromResult<IReadOnlyList<ProjectionNorm>>(Array.Empty<ProjectionNorm>());
        }

        // Staging review test doubles. These members intentionally model only the Step 9 service surface.
        public Guid MockStagedSentenceId { get; } = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000009");
        public Guid MockStagedWordId { get; } = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000009");
        public Guid MockStagedSymbolId { get; } = Guid.Parse("cccccccc-0000-0000-0000-000000000009");
        public Guid MockTrustedSenseId { get; } = Guid.Parse("dddddddd-0000-0000-0000-000000000009");
        public Guid MockTrustedUsageId { get; } = Guid.Parse("eeeeeeee-0000-0000-0000-000000000009");

        public List<StagedItemDto> StagedItems { get; } = new();
        public Dictionary<Guid, List<StagedTokenDto>> StagedTokens { get; } = new();
        public StagingCatalogDto? MutableStagingCatalog { get; set; }
        public Guid? LastMetricsTargetId { get; private set; }
        public string? LastMetricsTargetKind { get; private set; }
        public Guid? LastSenseTargetId { get; private set; }
        public Guid? LastUpdatedSymbolId { get; private set; }
        public Guid? LastUpdatedWordId { get; private set; }
        public Guid? LastUpdatedSentenceId { get; private set; }
        public string? LastUpdatedPartOfSpeech { get; private set; }
        public Guid? LastPromotedSentenceId { get; private set; }
        public Guid? LastPromotionGroupId { get; private set; }
        public StagingPromotionResultDto? NextPromotionResult { get; set; }
        public Func<Guid, string, CancellationToken, Task<StagedSenseMetricsDto>>? OnCalculateStagedSenseMetrics { get; set; }

        private void EnsureStagingData()
        {
            if (MutableStagingCatalog is null)
            {
                MutableStagingCatalog = new StagingCatalogDto(
                    new[]
                    {
                        new TrustedSenseDto(Guid.Parse("f4c4b814-5eed-4d1c-8ac3-000000000301"), 0, 0, 0, true),
                        new TrustedSenseDto(MockTrustedSenseId, 0.25, 0.5, 0.75, false)
                    },
                    new[]
                    {
                        new TrustedUsageDto(Guid.Parse("f4c4b814-5eed-4d1c-8ac3-000000000302"), true),
                        new TrustedUsageDto(MockTrustedUsageId, false)
                    });
            }

            if (StagedTokens.Count == 0)
            {
                StagedTokens[MockStagedSentenceId] = new List<StagedTokenDto>
                {
                    new(MockStagedWordId, 0, "42", Guid.Parse("f4c4b814-5eed-4d1c-8ac3-000000000301"), Guid.Parse("f4c4b814-5eed-4d1c-8ac3-000000000302"), "Unknown", "Value", new[] { MockStagedSymbolId })
                };
            }

            if (StagedItems.Count == 0)
            {
                StagedItems.Add(new StagedItemDto(MockStagedSentenceId, "Sentence", "42", Guid.Parse("f4c4b814-5eed-4d1c-8ac3-000000000301"), null, null, true, false, false, false, "Select a non-default sentence sense.", new[] { MockStagedWordId }));
                StagedItems.Add(new StagedItemDto(MockStagedWordId, "Word", "42", Guid.Parse("f4c4b814-5eed-4d1c-8ac3-000000000301"), Guid.Parse("f4c4b814-5eed-4d1c-8ac3-000000000302"), "Unknown", true, true, true, false, "Select sense, usage, and part of speech.", new[] { MockStagedSymbolId }));
                StagedItems.Add(new StagedItemDto(MockStagedSymbolId, "Symbol", "4", Guid.Parse("f4c4b814-5eed-4d1c-8ac3-000000000301"), null, null, true, false, false, false, "Select a non-default sense."));
            }
        }

        public Task<IReadOnlyList<StagedItemDto>> GetStagedItemsAsync(CancellationToken cancellationToken = default)
        {
            EnsureStagingData();
            return Task.FromResult<IReadOnlyList<StagedItemDto>>(StagedItems.ToArray());
        }

        public Task<IReadOnlyList<StagedTokenDto>> GetStagedSentenceTokensAsync(Guid sentenceId, CancellationToken cancellationToken = default)
        {
            EnsureStagingData();
            return Task.FromResult<IReadOnlyList<StagedTokenDto>>(StagedTokens.TryGetValue(sentenceId, out var tokens) ? tokens.ToArray() : Array.Empty<StagedTokenDto>());
        }

        public Task<StagingCatalogDto> GetStagingCatalogAsync(CancellationToken cancellationToken = default)
        {
            EnsureStagingData();
            return Task.FromResult(MutableStagingCatalog!);
        }

        public Task<StagedSenseMetricsDto> CalculateStagedSenseMetricsAsync(Guid targetId, string targetKind, CancellationToken cancellationToken = default)
        {
            LastMetricsTargetId = targetId;
            LastMetricsTargetKind = targetKind;
            return OnCalculateStagedSenseMetrics?.Invoke(targetId, targetKind, cancellationToken)
                ?? Task.FromResult(new StagedSenseMetricsDto(2, 3, 0.25, 0.5, 0.75));
        }

        public Task<TrustedSenseDto> CreateTrustedSenseFromStagedAsync(Guid targetId, string targetKind, CancellationToken cancellationToken = default)
        {
            LastSenseTargetId = targetId;
            var created = new TrustedSenseDto(Guid.NewGuid(), 0.25, 0.5, 0.75, false);
            var senses = MutableStagingCatalog!.Senses.ToList();
            senses.Add(created);
            MutableStagingCatalog = MutableStagingCatalog with { Senses = senses };
            return Task.FromResult(created);
        }

        public Task<TrustedUsageDto> CreateTrustedUsageAsync(CancellationToken cancellationToken = default)
        {
            var created = new TrustedUsageDto(Guid.NewGuid(), false);
            var usages = MutableStagingCatalog!.Usages.ToList();
            usages.Add(created);
            MutableStagingCatalog = MutableStagingCatalog with { Usages = usages };
            return Task.FromResult(created);
        }

        public Task UpdateUntrustedSymbolAsync(Guid symbolId, Guid senseId, CancellationToken cancellationToken = default)
        {
            LastUpdatedSymbolId = symbolId;
            int index = StagedItems.FindIndex(item => item.Id == symbolId);
            if (index >= 0) StagedItems[index] = StagedItems[index] with { SenseId = senseId, HasSensePlaceholder = false };
            return Task.CompletedTask;
        }

        public Task UpdateUntrustedWordAsync(Guid wordId, Guid senseId, Guid usageId, string partOfSpeech, CancellationToken cancellationToken = default)
        {
            LastUpdatedWordId = wordId;
            LastUpdatedPartOfSpeech = partOfSpeech;
            int index = StagedItems.FindIndex(item => item.Id == wordId);
            if (index >= 0) StagedItems[index] = StagedItems[index] with { SenseId = senseId, UsageId = usageId, PartOfSpeech = partOfSpeech, HasSensePlaceholder = false, HasUsagePlaceholder = false, HasPartOfSpeechPlaceholder = false };
            return Task.CompletedTask;
        }

        public Task UpdateUntrustedSentenceAsync(Guid sentenceId, Guid senseId, CancellationToken cancellationToken = default)
        {
            LastUpdatedSentenceId = sentenceId;
            int index = StagedItems.FindIndex(item => item.Id == sentenceId);
            if (index >= 0) StagedItems[index] = StagedItems[index] with { SenseId = senseId, HasSensePlaceholder = false };
            return Task.CompletedTask;
        }

        public Task<StagingPromotionResultDto> PromoteStagedSentenceToGroupAsync(Guid sentenceId, Guid groupId, CancellationToken cancellationToken = default)
        {
            LastPromotedSentenceId = sentenceId;
            LastPromotionGroupId = groupId;
            return Task.FromResult(NextPromotionResult ?? new StagingPromotionResultDto(true, true, sentenceId, "Promoted and grouped by mock.", true));
        }
    }
}
