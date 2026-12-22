using System;
using System.Collections.Generic;

namespace OPEN_LRD.Desktop.Models
{
    /// <summary>Summary of a GroupBox within a SourceBox.</summary>
    public sealed record GroupSummaryDto(
        Guid GroupId,
        string Name,
        int SentenceCount);

    /// <summary>Summary of a trusted SourceBox and its child groups.</summary>
    public sealed record SourceSummaryDto(
        Guid SourceId,
        string Name,
        IReadOnlyList<GroupSummaryDto> Groups);

    /// <summary>Progress report for background file ingestion.</summary>
    public sealed record ImportProgressDto(
        int ProcessedChunks,
        int TotalChunks,
        int Ingested,
        int Unsupported,
        int Failed,
        string StatusMessage,
        double PercentComplete,
        Guid? ConversationId = null,
        Guid? SourceId = null);

    /// <summary>Configuration options for text and data file ingestion.</summary>
    public sealed record ImportOptionsDto(
        long MaxFileMegabytes = 500,
        int MaxChunks = 10000,
        bool IsDryRun = false,
        Guid? SourceId = null,
        Guid? GroupId = null,
        Guid? TopicId = null,
        string? FileFormatOverride = null);

    /// <summary>Outcome of direct text ingestion.</summary>
    public sealed record DirectIngestResultDto(
        int SentenceCount,
        int IngestedCount,
        Guid? ConversationId,
        Guid? SourceId,
        string Summary);

    /// <summary>Per-partition record count and byte sizes.</summary>
    public sealed record PartitionDiagnosticRowDto(
        string PartitionName,
        int RecordCount,
        long DataBytes,
        long IndexBytes);

    /// <summary>Diagnostic summary for partitioned binary disk store.</summary>
    public sealed record DiskStoreDiagnosticsDto(
        int PartitionCount,
        long TotalRecords,
        long CacheHits,
        long CacheMisses,
        string? LastError,
        string StorageMode = "In-Memory Mutable",
        int FormatVersion = 4,
        string? StorePath = null,
        IReadOnlyList<PartitionDiagnosticRowDto>? Partitions = null);

    /// <summary>Estimated cost of materializing the attached disk-paged store.</summary>
    public sealed record DiskStoreMaterializeEstimateDto(
        int FormatVersion,
        long TotalRecords,
        long TotalStoreBytes,
        long EstimatedAdditionalBytes,
        long EstimatedProcessPeakBytes,
        long MemoryLimitBytes,
        bool FitsBudget,
        bool HasPersistedPresentations);

    /// <summary>Progress for a disk-paged store materialize operation.</summary>
    public sealed record DiskStoreMaterializeProgressDto(
        string Phase,
        int CompletedRecords,
        int TotalRecords);

    /// <summary>Monotonic 0-100% progress for a checkpoint or disk-store operation.</summary>
    public sealed record StoreOperationProgressDto(int Percent, string Stage);

    /// <summary>Monotonic 0-100% progress for building a Visualizer graph snapshot.</summary>
    public sealed record VisualizerSnapshotProgressDto(int Percent, string Status);

    /// <summary>Monotonic 0-100% progress for loading a full .a12 model.</summary>
    public sealed record A12ModelLoadProgressDto(int Percent, string Stage);

    /// <summary>Summary row for a graph node in search and explorer views.</summary>
    public sealed record NodeSummaryDto(
        Guid NodeId,
        Guid TargetId,
        string TargetKind,
        string Label,
        string Summary,
        bool IsTrusted,
        string Class,
        double Weight,
        double TrustRating,
        int IncidentLinks);

    /// <summary>Parameters for LinkLearning path search and feedback.</summary>
    public sealed record LinkLearningParamsDto(
        double CostWeight = 1.0,
        double MaxCost = 10.0,
        double PenaltyThreshold = 0.5,
        double PenaltyStep = 0.25,
        double PenaltyDecay = 0.9,
        int MaxHops = 6,
        long MaxRelaxations = 50000);

    /// <summary>Presentation row for candidate or path match.</summary>
    public sealed record CandidateDisplayRow(
        Guid TargetId,
        string Label,
        string TargetKind,
        double Confidence,
        double PathScore,
        int HopDepth,
        string RelationType,
        string EvidencePath,
        double TotalCost = 0.0);

    /// <summary>Outcome of a LinkLearning Yen path search.</summary>
    public sealed record PathSearchOutcomeDto(
        bool Found,
        double BestScore,
        bool Truncated,
        IReadOnlyList<CandidateDisplayRow> Paths,
        string Summary);

    /// <summary>Outcome of applying outcome feedback to graph assertions.</summary>
    public sealed record LinkFeedbackOutcomeDto(
        bool Applied,
        double PriorConfidence,
        double PriorLoss,
        double PredictedLossAfter,
        int UpdatedAssertionCount,
        string Summary);

    /// <summary>Metadata for a dispatchable skill function.</summary>
    public sealed record SkillCapabilityDto(
        string FunctionKey,
        string MethodName,
        IReadOnlyList<string> ParameterTypes,
        string ReturnType,
        bool IsDeterministic);

    /// <summary>Typed argument supplied to a skill function call.</summary>
    public sealed record SkillArgumentDto(
        string Name,
        string TypeName,
        string RawValue,
        string? UnitTitle = null);

    /// <summary>Result of dispatching a skill function or symbolic expression.</summary>
    public sealed record SkillDispatchResultDto(
        string FunctionKey,
        string FormattedValue,
        string ResultType,
        string? UnitTitle,
        bool IsDeterministic,
        bool VerificationPassed,
        Guid? StagedFunctionId,
        bool PromotedTrusted);

    /// <summary>Configuration for an RC local inference run.</summary>
    public sealed record RcRunOptionsDto(
        int MaxTurns = 2,
        int ReasoningTokenLimit = 128,
        int SummaryTokenLimit = 64,
        double Temperature = 0.7,
        double TopP = 0.8,
        ulong Seed = 1,
        bool AutoStageBoxedAnswer = false,
        bool GroundWithCoreKnowledge = false,
        bool IncludeUntrustedStagedText = false,
        bool EnableKnowledgeTools = false,
        string PromptTemplateId = "paper",
        bool EnableTrustTools = false,
        bool EnableStageTools = false,
        IReadOnlyList<string>? StopSequences = null,
        bool EnableCodingTools = false,
        string CodingWorkspacePath = "",
        bool EnableScratchpadTool = false,
        bool EnableCodingWrites = false);

    /// <summary>One selectable prompt-template entry for the RC category dropdown.</summary>
    public sealed record PromptTemplateChoiceDto(string Id, string DisplayName, string Category);

    /// <summary>Configuration for a Direct Single-Turn general prompt run.</summary>
    public sealed record DirectPromptOptionsDto(
        int MaxTokens = 256,
        double Temperature = 0.7,
        double TopP = 0.8,
        ulong Seed = 1,
        bool UseChatTemplate = true,
        bool GroundWithCoreKnowledge = false,
        bool IncludeUntrustedStagedText = false,
        string? PromptTemplateId = null,
        IReadOnlyList<string>? StopSequences = null);

    /// <summary>Configuration for a live token-step reasoning session.</summary>
    public sealed record LiveReasoningOptionsDto(
        double Temperature = 0.7,
        double TopP = 0.8,
        int TopK = 16,
        ulong Seed = 1,
        int MaxBranches = 16,
        bool UseChatTemplate = true,
        string? PromptTemplateId = null);

    /// <summary>One decoded vocabulary token with readable display text.</summary>
    public sealed record LiveTokenPieceDto(
        int TokenId,
        string DecodedText,
        string DisplayText);

    /// <summary>One next-token candidate with logit, raw probability, and filtered sampling probability.</summary>
    public sealed record LiveTokenCandidateDto(
        int TokenId,
        int Rank,
        string DecodedText,
        string DisplayText,
        float Logit,
        double RawProbability,
        double SamplingProbability,
        bool IncludedInSampling);

    /// <summary>Active next-token distribution snapshot for the live reasoning view.</summary>
    public sealed record LiveDistributionDto(
        int VocabSize,
        double Temperature,
        double TopP,
        int TopK,
        int GreedyTokenId,
        int IncludedCount,
        double TopKProbabilityMass,
        double TailSamplingProbability,
        double RawEntropy,
        double SamplingEntropy,
        IReadOnlyList<LiveTokenCandidateDto> TopCandidates);

    /// <summary>One live reasoning branch with its generated token history and completion state.</summary>
    public sealed record LiveReasoningBranchDto(
        int Id,
        int? ParentBranchId,
        int ForkGeneratedCount,
        bool IsActive,
        bool IsCompleted,
        string? StopReason,
        string Text,
        IReadOnlyList<LiveTokenPieceDto> GeneratedTokens);

    /// <summary>Complete visualizer-facing snapshot of the active live reasoning session.</summary>
    public sealed record LiveReasoningSnapshotDto(
        int PromptTokenCount,
        LiveTokenPieceDto? PromptTailToken,
        LiveReasoningBranchDto ActiveBranch,
        IReadOnlyList<LiveReasoningBranchDto> Branches,
        LiveDistributionDto? Distribution,
        double Temperature,
        double TopP,
        int TopK,
        ulong Seed)
    {
        /// <summary>Transformer layer count from the loaded model, or 0 when not supplied.</summary>
        public int LayerCount { get; init; }

        /// <summary>Query-head count from the loaded model, or 0 when not supplied.</summary>
        public int HeadCount { get; init; }

        /// <summary>Vocabulary size of the loaded model, or 0 when not supplied.</summary>
        public int VocabSize { get; init; }

        /// <summary>Layer whose attention weights are captured on the next forward, when attention capture is enabled.</summary>
        public int? TraceCaptureLayer { get; init; }

        /// <summary>Decoded and display-ready prompt token pieces for trace position mapping.</summary>
        public IReadOnlyList<LiveTokenPieceDto> PromptTokenPieces { get; init; } = Array.Empty<LiveTokenPieceDto>();

        /// <summary>Trace diagnostics for the active branch's most recent forward, or null when none exists.</summary>
        public LiveStepTraceDto? LastTrace { get; init; }

        /// <summary>True when a single-step or persistent intervention is pending on the session.</summary>
        public bool HasPendingIntervention { get; init; }

        /// <summary>True when the pending intervention remains active across commits until cleared.</summary>
        public bool IsInterventionPersistent { get; init; }

        /// <summary>True when per-token logit biases or suppressions are active.</summary>
        public bool HasTokenControls { get; init; }

        /// <summary>True when active token controls remain applied across commits until cleared.</summary>
        public bool IsTokenControlsPersistent { get; init; }
    }

    /// <summary>
    /// Serializable record of a live reasoning session for save, replay, and export. Branch entries carry the
    /// recorded token ids, so a saved session can be replayed read-only without the model that produced it.
    /// </summary>
    public sealed record LiveReasoningSessionExportDto(
        int SchemaVersion,
        string ModelSummary,
        string PromptText,
        LiveReasoningOptionsDto Options,
        ulong Seed,
        int ActiveBranchId,
        IReadOnlyList<LiveReasoningBranchDto> Branches,
        DateTime ExportedUtc)
    {
        /// <summary>Transformer layer count of the exporting model, or 0 when unknown.</summary>
        public int LayerCount { get; init; }

        /// <summary>Query-head count of the exporting model, or 0 when unknown.</summary>
        public int HeadCount { get; init; }

        /// <summary>Vocabulary size of the exporting model, or 0 when unknown.</summary>
        public int VocabSize { get; init; }
    }

    /// <summary>Result of one sampled or forced live reasoning token step.</summary>
    public sealed record LiveStepResultDto(
        LiveReasoningSnapshotDto Snapshot,
        int ChosenTokenId,
        string ChosenDecodedText,
        string ChosenDisplayText,
        bool WasSampled,
        bool IsCompleted,
        string? StopReason);

    /// <summary>Single-layer step intervention settings sent from the live reasoning panel.</summary>
    public sealed record LiveReasoningInterventionDto(
        int Layer,
        double AttentionScale = 1.0,
        double MlpScale = 1.0,
        IReadOnlyList<double>? HeadGates = null,
        double ResidualStrength = 0.0,
        string ResidualSite = "PostAttention",
        int? ResidualTokenId = null);

    /// <summary>Per-token next-token selection controls (logit biases and suppressions).</summary>
    public sealed record LiveReasoningTokenControlsDto(
        IReadOnlyDictionary<int, double>? LogitBiases = null,
        IReadOnlyCollection<int>? SuppressedTokenIds = null);

    /// <summary>One ranked attended position and normalized weight for a query head.</summary>
    public sealed record LiveAttentionHitDto(int Position, double Weight);

    /// <summary>Attention weight summary for one query head at the captured layer.</summary>
    public sealed record LiveHeadAttentionDto(
        int Head,
        double Entropy,
        IReadOnlyList<LiveAttentionHitDto> TopPositions);

    /// <summary>Attention weight capture for one transformer layer during a step forward.</summary>
    public sealed record LiveAttentionCaptureDto(int Layer, IReadOnlyList<LiveHeadAttentionDto> Heads);

    /// <summary>Trace diagnostics captured for one committed live reasoning forward pass.</summary>
    public sealed record LiveStepTraceDto(
        IReadOnlyList<float> ResidualAfterAttention,
        IReadOnlyList<float> ResidualAfterMlp,
        IReadOnlyList<float> HeadNormsBeforeGates,
        IReadOnlyList<float> HeadNormsAfterGates,
        LiveAttentionCaptureDto? AttentionCapture);

    /// <summary>Live streaming progress update emitted during RC or Direct Single-Turn generation.</summary>
    public sealed record InferenceStreamUpdateDto(
        string StatusLine,
        string LiveTranscript,
        TurnDisplayRow? CompletedTurn = null);

    /// <summary>Presentation row for conversation or RC turn history.</summary>
    public sealed record TurnDisplayRow(
        int TurnIndex,
        string Speaker,
        string Content,
        DateTime TimestampUtc,
        bool IsBlocked = false,
        int PromptTokens = 0,
        int CompletionTokens = 0);

    /// <summary>Result from an NLP, graph, or RC reasoning query.</summary>
    public sealed record QueryAnswerResultDto(
        string AnswerText,
        string DetailedText,
        bool IsBlocked,
        string? BlockReason,
        IReadOnlyList<CandidateDisplayRow> Candidates,
        IReadOnlyList<TurnDisplayRow> Turns,
        Guid? SessionId = null,
        Guid? StagedAnswerSentenceId = null,
        string? StopReason = null);

    /// <summary>Node presentation and metadata for the 3D visualizer and parameter search.</summary>
    public sealed record VisualizerNodeDto(
        Guid Id,
        string Label,
        string TargetKind,
        double X,
        double Y,
        double Z,
        double Size,
        double TrustRating,
        byte R,
        byte G,
        byte B,
        Guid TargetId = default,
        bool IsTrusted = true,
        string Class = "None",
        double Weight = 0.0,
        string Summary = "",
        int VerifiedReferences = 0,
        int InvalidReferences = 0,
        int IncidentLinkCount = 0,
        string LayoutBucketKey = "",
        string? PartOfSpeech = null,
        bool IsVirtual = false,
        int? ModelTokenId = null,
        string? ClusterKey = null);

    /// <summary>Cosine-neighbor data for one loaded-model vocabulary token.</summary>
    public sealed record VisualizerTokenSimilarityDto(
        int TokenId,
        Guid WordId,
        string RawToken,
        string DecodedToken,
        float Cosine);

    /// <summary>Link presentation and provenance metadata for the 3D visualizer and parameter search.</summary>
    public sealed record VisualizerLinkDto(
        Guid SourceId,
        Guid TargetId,
        string RelationType,
        double Confidence,
        Guid AssertionId = default,
        string SourceLabel = "",
        string TargetLabel = "",
        string? Label = null,
        string Origin = "User",
        string? Author = null,
        DateTimeOffset? AssertedUtc = null,
        double BaseCost = 0.0,
        double PenaltyCost = 0.0,
        bool IsVisualOnly = false);

    /// <summary>Virtual sphere bounds for one primary-store/trust layout bucket.</summary>
    public sealed record VisualizerLayoutBucketDto(
        string Key,
        string TargetKind,
        bool? IsTrusted,
        double CenterX,
        double CenterY,
        double CenterZ,
        double Radius);

    /// <summary>Render and picking data for one persisted sub-cluster hub sphere.</summary>
    public sealed record VisualizerSubClusterSphereDto(
        string FocusKey,
        string ParentBucketKey,
        string ClusterKey,
        int NodeCount,
        double CenterX,
        double CenterY,
        double CenterZ,
        double Radius,
        int PaletteIndex);

    /// <summary>Macro-overview badge metadata for one primary layout bucket.</summary>
    public sealed record VisualizerMacroHubBadgeDto(
        string BucketKey,
        string TargetKind,
        bool IsTrusted,
        int LoadedNodeCount,
        int InterClusterLinkCount,
        double CenterX,
        double CenterY,
        double CenterZ);

    /// <summary>Aggregated count and confidence for links connecting two primary layout buckets.</summary>
    public sealed record VisualizerAggregatedInterClusterLinkDto(
        string SourceBucketKey,
        string TargetBucketKey,
        int LinkCount,
        double AggregateConfidence);


    /// <summary>Virtual star-layout geometry for the optional visualizer overlay.</summary>
    public sealed record VisualizerLayoutDto(
        IReadOnlyList<VisualizerLayoutBucketDto> Buckets,
        double AnchorX,
        double AnchorY,
        double AnchorZ);

    /// <summary>Complete graph visualization snapshot.</summary>
    public sealed record VisualizerSnapshotDto(
        IReadOnlyList<VisualizerNodeDto> Nodes,
        IReadOnlyList<VisualizerLinkDto> Links,
        int TotalGraphNodes,
        int TotalGraphLinks,
        int UntrustedGraphNodes = 0,
        VisualizerLayoutDto? Layout = null);

    /// <summary>Full-store node count and sub-cluster counts for one primary layout bucket (sphere-first overview index row).</summary>
    public sealed record VisualizerOverviewBucketDto(
        string BucketKey,
        string TargetKind,
        bool? IsTrusted,
        double CenterX,
        double CenterY,
        double CenterZ,
        double Radius,
        int NodeCount,
        int LinkCount,
        IReadOnlyList<VisualizerOverviewSubClusterDto> SubClusters);

    /// <summary>Full-store node count for one persisted sub-cluster within a primary layout bucket.</summary>
    public sealed record VisualizerOverviewSubClusterDto(
        string ClusterKey,
        int NodeCount);

    /// <summary>
    /// Lightweight full-store sphere-first overview: every primary bucket sphere with its full
    /// node/link counts and persisted sub-cluster counts, built from the cached graph index
    /// without converting every node to a DTO. Totals match the sum of the bucket rows.
    /// </summary>
    public sealed record VisualizerOverviewDto(
        IReadOnlyList<VisualizerOverviewBucketDto> Buckets,
        IReadOnlyList<VisualizerAggregatedInterClusterLinkDto> AggregatedLinks,
        int TotalNodeCount,
        int TotalLinkCount,
        VisualizerLayoutDto? Layout = null);

    /// <summary>Request for one on-demand leaf scope (a primary bucket, or one persisted sub-cluster inside it).</summary>
    /// <param name="BucketKey">Primary layout bucket key, for example <c>Word:trusted</c>.</param>
    /// <param name="ClusterKey">Persisted sub-cluster key, or null/empty for the whole bucket leaf.</param>
    /// <param name="MaxNodes">Maximum nodes to return in this page (the leaf safety ceiling page size).</param>
    /// <param name="MaxLinks">Maximum links to return in this page.</param>
    /// <param name="Offset">Zero-based node offset for paging beyond the ceiling (Load more).</param>
    public sealed record VisualizerScopeRequest(
        string BucketKey,
        string? ClusterKey,
        int MaxNodes,
        int MaxLinks,
        int Offset = 0);

    /// <summary>
    /// One loaded leaf page: nodes are drawn only from the requested bucket/sub-cluster,
    /// links only between page nodes, and totals describe the whole leaf so callers can
    /// report <c>Showing N of M</c> and load further pages.
    /// </summary>
    public sealed record VisualizerScopeDto(
        IReadOnlyList<VisualizerNodeDto> Nodes,
        IReadOnlyList<VisualizerLinkDto> Links,
        int TotalNodeCount,
        int TotalLinkCount,
        bool IsTruncated,
        string BucketKey,
        string? ClusterKey);

    /// <summary>Bounded on-demand neighbor reveal result: neighbor nodes outside the frontier plus the links that reach them.</summary>
    public sealed record VisualizerNeighborResultDto(
        IReadOnlyList<VisualizerNodeDto> Nodes,
        IReadOnlyList<VisualizerLinkDto> Links);

    /// <summary>Read-only browser projection of one staged SentenceBox, WordBox, or SymbolBox.</summary>
    public sealed record StagedItemDto(
        Guid Id,
        string Kind,
        string ReconstructedText,
        Guid? SenseId,
        Guid? UsageId,
        string? PartOfSpeech,
        bool HasSensePlaceholder,
        bool HasUsagePlaceholder,
        bool HasPartOfSpeechPlaceholder,
        bool IsPromotionReady,
        string Diagnostics,
        IReadOnlyList<Guid>? ChildIds = null);

    /// <summary>Editable word token belonging to a staged sentence.</summary>
    public sealed record StagedTokenDto(
        Guid WordId,
        int TokenIndex,
        string ReconstructedText,
        Guid? SenseId,
        Guid? UsageId,
        string? PartOfSpeech,
        string SuggestedPartOfSpeech,
        IReadOnlyList<Guid> SymbolIds);

    /// <summary>Trusted SenseBox catalog entry and its occurrence metrics.</summary>
    public sealed record TrustedSenseDto(
        Guid SenseId,
        double AverageWordPosition,
        double AverageSentencePosition,
        double AverageSpread,
        bool IsPlaceholder)
    {
        /// <summary>Gets a readable catalog label with metrics and placeholder status.</summary>
        public string DisplayName => IsPlaceholder
            ? $"Default sense placeholder ({SenseId})"
            : $"{SenseId} | Word {AverageWordPosition:F3}, Sentence {AverageSentencePosition:F3}, Spread {AverageSpread:F3}";
    }

    /// <summary>Trusted UsageBox catalog entry.</summary>
    public sealed record TrustedUsageDto(Guid UsageId, bool IsPlaceholder)
    {
        /// <summary>Gets a readable catalog label with placeholder status.</summary>
        public string DisplayName => IsPlaceholder
            ? $"Default usage placeholder ({UsageId})"
            : UsageId.ToString();
    }

    /// <summary>Trusted classification catalogs used by the staging editor.</summary>
    public sealed record StagingCatalogDto(
        IReadOnlyList<TrustedSenseDto> Senses,
        IReadOnlyList<TrustedUsageDto> Usages);

    /// <summary>Metrics calculated over staged occurrences of a sentence, word, or symbol.</summary>
    public sealed record StagedSenseMetricsDto(
        int MatchingSentenceCount,
        int OccurrenceCount,
        double AverageWordPosition,
        double AverageSentencePosition,
        double AverageSpread)
    {
        /// <summary>Gets formatted occurrence counts and normalized metrics.</summary>
        public string Summary => $"Occurrences: {OccurrenceCount} in {MatchingSentenceCount} sentence(s) | Word: {AverageWordPosition:F4} | Sentence: {AverageSentencePosition:F4} | Spread: {AverageSpread:F4}";
    }

    /// <summary>Outcome of promoting a staged sentence and attaching it to a trusted group.</summary>
    public sealed record StagingPromotionResultDto(
        bool Promoted,
        bool AddedToGroup,
        Guid? TrustedSentenceId,
        string Summary,
        bool UsedAtomicCoreOperation = false);
}
