using System;
using System.Collections.Generic;

namespace OPEN_LRD.Reasoning.Consensus
{
    /// <summary>Kind of staged candidate entering the trust path.</summary>
    internal enum TrustCandidateKind
    {
        Symbol,
        Word,
        Sentence,
        SentenceSubgraph,
    }

    /// <summary>Named reason a trust candidate was promoted, retained, or quarantined.</summary>
    internal enum TrustPromotionReason
    {
        Approved,
        OperatorApproved,
        NotFound,
        AlreadyTrusted,
        IncompleteIdentity,
        MissingTrustedDependency,
        EmptyClaim,
        OutputGateRejected,
        ClaimDenied,
        QuotaExhausted,
        ApprovalUnavailable,
        TransportError,
        Cancelled,
        ConsensusRejected,
        ConflictQuarantine,
        StaleCandidate,
        CommitFailed,
    }

    /// <summary>Final audit status of one trust promotion attempt.</summary>
    internal enum TrustPromotionStatus
    {
        Promoted,
        Retained,
        ConflictQuarantined,
    }

    /// <summary>Immutable snapshot of a staged candidate and its bounded supporting context.</summary>
    internal sealed class TrustCandidateSnapshot
    {
        public TrustCandidateKind Kind { get; init; }

        public Guid Id { get; init; }

        public string Text { get; init; } = "";

        public string DefinitionHash { get; init; } = "";

        public string SupportingContext { get; init; } = "";

        public bool AlreadyTrusted { get; init; }

        public bool HasCompleteIdentity { get; init; }

        public bool MissingDependency { get; init; }

        public bool DependenciesSatisfied { get; init; }

        public IReadOnlyList<Guid> WordIds { get; init; } = Array.Empty<Guid>();

        public IReadOnlyList<Guid> UntrustedWordIds { get; init; } = Array.Empty<Guid>();

        public IReadOnlyList<Guid> SymbolIds { get; init; } = Array.Empty<Guid>();

        public IReadOnlyList<Guid> UntrustedSymbolIds { get; init; } = Array.Empty<Guid>();
    }

    /// <summary>One persisted audit record for the trust path. Never contains credentials.</summary>
    internal sealed class TrustPromotionRecord
    {
        public TrustCandidateKind CandidateKind { get; init; }

        public Guid CandidateId { get; init; }

        public string ClaimHash { get; init; } = "";

        public string ContextHash { get; init; } = "";

        public string Origin { get; init; } = "";

        public string FirstModelId { get; init; } = "";

        public string FirstFamily { get; init; } = "";

        public string SecondModelId { get; init; } = "";

        public string SecondFamily { get; init; } = "";

        public ConsensusModelVerdict? FirstVerdict { get; init; }

        public ConsensusModelVerdict? SecondVerdict { get; init; }

        public double AgreementScore { get; init; }

        public TrustPromotionStatus Status { get; init; }

        public TrustPromotionReason Reason { get; init; }

        public string Message { get; init; } = "";

        public DateTimeOffset CreatedAt { get; init; }

        public IReadOnlyList<Guid> TrustedIdsAdded { get; init; } = Array.Empty<Guid>();

        public Guid? ProvenanceGroupId { get; init; }

        public Guid? ProvenanceSourceId { get; init; }
    }

    /// <summary>Result of one trust promotion attempt.</summary>
    internal sealed class TrustPromotionOutcome
    {
        public TrustPromotionStatus Status { get; init; }

        public TrustPromotionReason Reason { get; init; }

        public double AgreementScore { get; init; }

        public string Message { get; init; } = "";

        public IReadOnlyList<Guid> TrustedIds { get; init; } = Array.Empty<Guid>();

        public TrustPromotionRecord? Record { get; init; }

        public bool Approved => Status == TrustPromotionStatus.Promoted;
    }
}
