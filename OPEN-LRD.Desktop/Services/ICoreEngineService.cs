using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Gcide_Importer;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Desktop.Services
{
    /// <summary>
    /// Asynchronous service abstraction interfacing with the core OPEN-LRD computational engine.
    /// </summary>
    public interface ICoreEngineService
    {
        /// <summary>Occurs whenever core initialization, graph counts, storage mode, or loaded model state changes.</summary>
        event Action? StateChanged;

        /// <summary>Gets whether the core engine has been initialized.</summary>
        bool IsInitialized { get; }

        /// <summary>Gets the current graph epoch.</summary>
        long CurrentGraphEpoch { get; }

        /// <summary>Gets the count of trusted nodes.</summary>
        int TrustedNodeCount { get; }

        /// <summary>Gets the count of untrusted nodes.</summary>
        int UntrustedNodeCount { get; }

        /// <summary>Gets the count of trusted links.</summary>
        int TrustedLinkCount { get; }

        /// <summary>Gets whether the safety output gate is loaded and active.</summary>
        bool OutputGateLoaded { get; }

        /// <summary>Gets the active storage mode description (Uninitialized, In-Memory Mutable, Disk-Paged Read-Only, Legacy v1 Read-Only).</summary>
        string StorageMode { get; }

        /// <summary>Gets whether the current storage mode allows mutations.</summary>
        bool IsMutableStorage { get; }

        /// <summary>Gets a human-readable summary of the currently loaded .a12 model and optional LoRA adapter.</summary>
        string LoadedModelSummary { get; }

        /// <summary>Gets whether a local .a12 model is currently loaded for RcDecoder inference.</summary>
        bool IsModelLoaded { get; }

        /// <summary>Gets any warnings accumulated by the persistence store.</summary>
        IReadOnlyList<string> StoreWarnings { get; }

        /// <summary>
        /// Initializes the core engine asynchronously. When <paramref name="enableOutputGate"/> is true,
        /// automatically verifies and loads <c>output-gate.json</c>; when false, uses un-gated fallback initialization.
        /// </summary>
        Task InitializeCoreAsync(
            bool enableOutputGate = true,
            string? expectedOutputGateSha256 = null,
            CancellationToken cancellationToken = default);

        /// <summary>Resets the core engine state asynchronously.</summary>
        Task ResetCoreAsync(CancellationToken cancellationToken = default);

        /// <summary>Retrieves available trusted SourceBoxes and their GroupBoxes for provenance attribution.</summary>
        Task<IReadOnlyList<SourceSummaryDto>> GetProvenanceCatalogAsync(CancellationToken cancellationToken = default);

        /// <summary>Streams trusted dictionaries into a partitioned binary checkpoint directory (Format v4).</summary>
        Task StreamCheckpointsAsync(string directoryPath, CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null);

        /// <summary>Imports a binary checkpoint directory by replacing or merging into current core state.</summary>
        Task ImportCheckpointAsync(
            string directoryPath,
            bool replaceExisting = true,
            bool incomingLayoutWins = false,
            CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null);

        /// <summary>Opens an existing partitioned binary store in paged read-only mode.</summary>
        Task OpenDiskStoreAsync(string directoryPath, CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null);

        /// <summary>Estimates the additional memory needed to materialize the attached disk-paged store.</summary>
        Task<DiskStoreMaterializeEstimateDto> GetMaterializeEstimateAsync(CancellationToken cancellationToken = default);

        /// <summary>Materializes paged records from the attached store into mutable in-memory dictionaries.</summary>
        Task MaterializeDiskStoreAsync(
            CancellationToken cancellationToken = default,
            IProgress<DiskStoreMaterializeProgressDto>? progress = null,
            IProgress<StoreOperationProgressDto>? storeProgress = null);

        /// <summary>Flushes changes to the attached disk store.</summary>
        Task FlushDiskStoreAsync(CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null);

        /// <summary>Compacts the attached disk store.</summary>
        Task CompactDiskStoreAsync(CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null);

        /// <summary>Validates checksums and manifests of the attached disk store.</summary>
        Task ValidateDiskStoreAsync(CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null);

        /// <summary>Upgrades a legacy format v1 disk store atomically.</summary>
        Task UpgradeLegacyStoreAsync(CancellationToken cancellationToken = default,
            IProgress<StoreOperationProgressDto>? progress = null);

        /// <summary>Retrieves disk store cache and 16-partition diagnostics.</summary>
        Task<DiskStoreDiagnosticsDto> GetDiagnosticsAsync(CancellationToken cancellationToken = default);

        /// <summary>Counts persisted node presentations by cluster key across the full attached store.</summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        Task<IReadOnlyDictionary<string, int>> GetPersistedClusterCountsAsync(CancellationToken cancellationToken = default);

        /// <summary>Ingests a file with chunk-by-chunk progress reporting, conversation registration, and cooperative cancellation.</summary>
        Task<ImportProgressDto> IngestFileTextAsync(
            string filePath,
            ImportOptionsDto options,
            IProgress<ImportProgressDto>? progress = null,
            CancellationToken cancellationToken = default);

        /// <summary>Directly stages text sentences into foundation boxes and registers a conversation.</summary>
        Task<DirectIngestResultDto> IngestDirectTextAsync(
            string text,
            Guid? topicId = null,
            bool isDryRun = false,
            CancellationToken cancellationToken = default);

        /// <summary>Searches trusted and optionally untrusted nodes in the graph.</summary>
        Task<IReadOnlyList<NodeSummaryDto>> SearchNodesAsync(
            string? query = null,
            string? targetKind = null,
            bool includeUntrusted = true,
            int limit = 100,
            CancellationToken cancellationToken = default);

        /// <summary>Adds a semantic or reasoning link between two trusted nodes.</summary>
        Task<Guid> AddSemanticLinkAsync(
            Guid sourceNodeId,
            Guid targetNodeId,
            string relationType,
            double confidence,
            string? label = null,
            bool asReasoningLink = true,
            CancellationToken cancellationToken = default);

        /// <summary>Finds best loopless link paths using Yen's hop-bounded search.</summary>
        Task<PathSearchOutcomeDto> FindBestPathsAsync(
            Guid sourceNodeId,
            Guid targetNodeId,
            LinkLearningParamsDto options,
            CancellationToken cancellationToken = default);

        /// <summary>Applies logit-space outcome feedback and penalty updates across best/tied paths.</summary>
        Task<LinkFeedbackOutcomeDto> ApplyLinkFeedbackAsync(
            Guid sourceNodeId,
            Guid targetNodeId,
            double observedOutcome,
            double learningRate,
            LinkLearningParamsDto options,
            CancellationToken cancellationToken = default);

        /// <summary>Evaluates a symbolic calculus or algebraic expression operation.</summary>
        Task<string> EvaluateExpressionAsync(
            string operation,
            string expression,
            string variable = "x",
            double numericValue = 0.0,
            int derivativeOrder = 1,
            CancellationToken cancellationToken = default);

        /// <summary>Returns metadata for all dispatchable functions in MathFunctionDispatcher.</summary>
        IReadOnlyList<SkillCapabilityDto> GetSkillCapabilities();

        /// <summary>Dispatches a typed skill function via FunctionBox with optional staging and trust promotion.</summary>
        Task<SkillDispatchResultDto> DispatchSkillFunctionAsync(
            string functionKey,
            IReadOnlyList<SkillArgumentDto> arguments,
            string? expectedUnit = null,
            bool stageFunction = false,
            bool promoteTrusted = false,
            CancellationToken cancellationToken = default);

        /// <summary>Loads a quantized .a12 model file for local RcDecoder inference.</summary>
        Task LoadModelWeightsAsync(string a12FilePath, CancellationToken cancellationToken = default,
            IProgress<A12ModelLoadProgressDto>? progress = null);

        /// <summary>Imports the currently loaded .a12 model vocabulary and BPE merges into the mutable trusted graph.</summary>
        Task<A12VocabImportResult> ImportLoadedModelVocabularyAsync(
            IProgress<A12VocabImportProgress>? progress = null,
            CancellationToken cancellationToken = default);

        /// <summary>Cross-links trusted GCIDE words in the mutable graph to the loaded .a12 vocabulary.</summary>
        Task<GcideA12CrossLinkResult> CrossLinkGcideVocabularyAsync(
            IProgress<GcideA12CrossLinkProgress>? progress = null,
            CancellationToken cancellationToken = default);

        /// <summary>Unloads the currently loaded .a12 model and releases memory.</summary>
        void UnloadModelWeights();

        /// <summary>Attaches an fp32 LoRA adapter verified against the loaded base model SHA-256.</summary>
        Task AttachLoraAdapterAsync(string loraFilePath, CancellationToken cancellationToken = default);

        /// <summary>Detaches any attached LoRA adapter.</summary>
        void DetachLoraAdapter();

        /// <summary>Runs multi-turn Reasoning Cache (RcDecoder) inference under the OutputGate with live token &amp; turn streaming.</summary>
        Task<QueryAnswerResultDto> RunRcInferenceAsync(
            string problemPrompt,
            RcRunOptionsDto options,
            IProgress<InferenceStreamUpdateDto>? streamProgress = null,
            CancellationToken cancellationToken = default);

        /// <summary>Runs a Direct Single-Turn general prompt on the loaded .a12 model under OutputGate enforcement with live token streaming.</summary>
        Task<QueryAnswerResultDto> RunDirectPromptAsync(
            string prompt,
            DirectPromptOptionsDto options,
            IProgress<InferenceStreamUpdateDto>? streamProgress = null,
            CancellationToken cancellationToken = default);

        /// <summary>Gets whether a live token-step reasoning session is currently active on the loaded model.</summary>
        bool HasActiveLiveReasoningSession { get; }

        /// <summary>Creates and prefills a live token-step reasoning session on the loaded model.</summary>
        Task<LiveReasoningSnapshotDto> CreateLiveReasoningSessionAsync(
            string prompt,
            LiveReasoningOptionsDto options,
            CancellationToken cancellationToken = default);

        /// <summary>Samples one token from the active live session's filtered distribution, commits it, and returns the updated state.</summary>
        Task<LiveStepResultDto> SampleLiveReasoningTokenAsync(CancellationToken cancellationToken = default);

        /// <summary>Forces one token id on the active live session, commits it, and returns the updated state.</summary>
        Task<LiveStepResultDto> CommitLiveReasoningTokenAsync(int tokenId, CancellationToken cancellationToken = default);

        /// <summary>Stages or clears a single-layer intervention for the next committed forward pass.</summary>
        Task<LiveReasoningSnapshotDto> ConfigureLiveReasoningInterventionAsync(
            LiveReasoningInterventionDto? intervention,
            bool persistent = false,
            CancellationToken cancellationToken = default);

        /// <summary>Selects the transformer layer whose attention weights are captured on future forwards.</summary>
        Task<LiveReasoningSnapshotDto> ConfigureLiveReasoningTraceLayerAsync(
            int layer,
            CancellationToken cancellationToken = default);

        /// <summary>Applies or clears per-token logit biases and suppressions on the active next-token decision.</summary>
        Task<LiveReasoningSnapshotDto> ConfigureLiveReasoningTokenControlsAsync(
            LiveReasoningTokenControlsDto? controls,
            bool persistent = false,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Changes the active session's sampling parameters and rebuilds the current distribution from the stored
        /// logits without rerunning the model. The session seed is fixed at creation and is not changed.
        /// </summary>
        Task<LiveReasoningSnapshotDto> ConfigureLiveReasoningSamplingAsync(
            double temperature,
            double topP,
            int topK,
            CancellationToken cancellationToken = default);

        /// <summary>Searches the active live session's full vocabulary by token id or decoded text.</summary>
        /// <param name="query">Token id text or a non-empty decoded-text fragment.</param>
        /// <param name="limit">Maximum number of matches, at least 1.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        Task<IReadOnlyList<LiveTokenCandidateDto>> SearchLiveReasoningCandidatesAsync(
            string query,
            int limit = 32,
            CancellationToken cancellationToken = default);

        /// <summary>Exports the active live reasoning session's prompt, options, sampling state, and branch tree.</summary>
        Task<LiveReasoningSessionExportDto> ExportLiveReasoningSessionAsync(CancellationToken cancellationToken = default);

        /// <summary>Forks the active live reasoning branch using copy-on-write KV blocks.</summary>
        Task<LiveReasoningSnapshotDto> ForkLiveReasoningBranchAsync(
            bool activate = true,
            CancellationToken cancellationToken = default);

        /// <summary>Activates an existing live reasoning branch.</summary>
        Task<LiveReasoningSnapshotDto> ActivateLiveReasoningBranchAsync(
            int branchId,
            CancellationToken cancellationToken = default);

        /// <summary>Discards a non-active live reasoning branch and releases its KV blocks.</summary>
        Task<LiveReasoningSnapshotDto> DiscardLiveReasoningBranchAsync(
            int branchId,
            CancellationToken cancellationToken = default);

        /// <summary>Closes the active live reasoning session and releases its KV blocks.</summary>
        void CloseLiveReasoningSession();

        /// <summary>
        /// Closes the active live reasoning session only if no step is currently using it, and returns whether
        /// it was closed. Callers that cannot block (window teardown) use this and defer the close otherwise.
        /// </summary>
        bool TryCloseLiveReasoningSession();

        /// <summary>Stages a boxed answer for an existing RcSession under OutputGate enforcement.</summary>
        Task<Guid> StageRcAnswerAsync(Guid sessionId, string boxedAnswer, CancellationToken cancellationToken = default);

        /// <summary>Executes a graph/keyword query against the knowledge graph.</summary>
        Task<QueryAnswerResultDto> AskAsync(string query, CancellationToken cancellationToken = default);

        /// <summary>Builds a complete 3D visualizer snapshot with real node &amp; link presentation and provenance metadata.</summary>
        Task<VisualizerSnapshotDto> BuildGraphSnapshotAsync(
            int maxNodes = 5000,
            int maxLinks = 15000,
            CancellationToken cancellationToken = default,
            IProgress<VisualizerSnapshotProgressDto>? progress = null);

        /// <summary>Builds the sphere-first full-store overview from the cached lightweight graph index (no per-node DTO conversion).</summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <param name="progress">Optional snapshot-style progress sink.</param>
        Task<VisualizerOverviewDto> BuildVisualizerOverviewAsync(
            CancellationToken cancellationToken = default,
            IProgress<VisualizerSnapshotProgressDto>? progress = null);

        /// <summary>Loads one on-demand leaf scope page (bucket or persisted sub-cluster) with whole-leaf totals and truncation state.</summary>
        /// <param name="request">Bucket/sub-cluster key, page size, and offset.</param>
        /// <param name="cancellationToken">Cancellation token; stale focus requests are cancelled through it.</param>
        /// <param name="progress">Optional snapshot-style progress sink.</param>
        Task<VisualizerScopeDto> GetVisualizerScopeAsync(
            VisualizerScopeRequest request,
            CancellationToken cancellationToken = default,
            IProgress<VisualizerSnapshotProgressDto>? progress = null);

        /// <summary>Fetches the bounded (at most 32) on-demand neighbors incident to the frontier nodes without loading the full store.</summary>
        /// <param name="frontierNodeIds">Node identifiers whose incident links are queried.</param>
        /// <param name="maxNeighbors">Maximum neighbor nodes to return; clamped to the 32-neighbor reveal bound.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        Task<VisualizerNeighborResultDto> GetVisualizerNeighborsAsync(
            IReadOnlyList<Guid> frontierNodeIds,
            int maxNeighbors,
            CancellationToken cancellationToken = default);

        /// <summary>Gets cached tensor and layer statistics for the currently loaded model.</summary>
        Task<IReadOnlyList<TensorStatistics>> GetLoadedModelTensorStatisticsAsync(
            CancellationToken cancellationToken = default);

        /// <summary>Finds top-K embedding neighbors for one token in the currently loaded model.</summary>
        Task<IReadOnlyList<VisualizerTokenSimilarityDto>> GetLoadedModelTokenSimilaritiesAsync(
            int tokenId,
            int topK,
            double minimumCosine,
            CancellationToken cancellationToken = default);

        /// <summary>Projects one loaded vocabulary token through the model's attention and FFN layer matrices.</summary>
        Task<IReadOnlyList<ProjectionNorm>> GetLoadedModelTokenProjectionNormsAsync(
            int tokenId,
            CancellationToken cancellationToken = default);

        /// <summary>Returns staged sentence, word, and symbol browser rows with readiness diagnostics.</summary>
        Task<IReadOnlyList<StagedItemDto>> GetStagedItemsAsync(CancellationToken cancellationToken = default);

        /// <summary>Returns the editable word tokens for a staged sentence.</summary>
        Task<IReadOnlyList<StagedTokenDto>> GetStagedSentenceTokensAsync(Guid sentenceId, CancellationToken cancellationToken = default);

        /// <summary>Returns trusted SenseBox and UsageBox catalogs.</summary>
        Task<StagingCatalogDto> GetStagingCatalogAsync(CancellationToken cancellationToken = default);

        /// <summary>Calculates occurrence metrics for a staged target without mutating core state.</summary>
        Task<StagedSenseMetricsDto> CalculateStagedSenseMetricsAsync(Guid targetId, string targetKind, CancellationToken cancellationToken = default);

        /// <summary>Calculates staged occurrence metrics and creates a new trusted SenseBox.</summary>
        Task<TrustedSenseDto> CreateTrustedSenseFromStagedAsync(Guid targetId, string targetKind, CancellationToken cancellationToken = default);

        /// <summary>Creates a new trusted UsageBox.</summary>
        Task<TrustedUsageDto> CreateTrustedUsageAsync(CancellationToken cancellationToken = default);

        /// <summary>Replaces a staged symbol's sense placeholder.</summary>
        Task UpdateUntrustedSymbolAsync(Guid symbolId, Guid senseId, CancellationToken cancellationToken = default);

        /// <summary>Replaces a staged word's classification placeholders.</summary>
        Task UpdateUntrustedWordAsync(Guid wordId, Guid senseId, Guid usageId, string partOfSpeech, CancellationToken cancellationToken = default);

        /// <summary>Replaces a staged sentence's sense placeholder.</summary>
        Task UpdateUntrustedSentenceAsync(Guid sentenceId, Guid senseId, CancellationToken cancellationToken = default);

        /// <summary>Resolves or promotes a staged sentence subgraph and adds it to a trusted group.</summary>
        Task<StagingPromotionResultDto> PromoteStagedSentenceToGroupAsync(Guid sentenceId, Guid groupId, CancellationToken cancellationToken = default);
    }
}
