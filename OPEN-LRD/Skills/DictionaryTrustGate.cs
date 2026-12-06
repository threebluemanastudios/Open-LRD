using System;
using System.Threading;
using OPEN_LRD.Reasoning.Consensus;

namespace OPEN_LRD.Skills
{
    /// <summary>
    /// Per-context seam between synchronous tool dispatch and the asynchronous trust path. A missing handler fails
    /// closed. The handler is flowed with <see cref="AsyncLocal{T}"/> so concurrent runs cannot share an approval sink.
    /// </summary>
    internal static class DictionaryTrustGate
    {
        private static readonly AsyncLocal<Func<TrustCandidateKind, Guid, TrustPromotionOutcome>?> Current = new();

        internal static IDisposable UseHandler(Func<TrustCandidateKind, Guid, TrustPromotionOutcome> handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            Func<TrustCandidateKind, Guid, TrustPromotionOutcome>? previous = Current.Value;
            Current.Value = handler;
            return new Scope(previous);
        }

        internal static TrustPromotionOutcome Request(TrustCandidateKind kind, Guid id)
        {
            Func<TrustCandidateKind, Guid, TrustPromotionOutcome>? handler = Current.Value;
            if (handler is null)
            {
                return new TrustPromotionOutcome
                {
                    Status = TrustPromotionStatus.Retained,
                    Reason = TrustPromotionReason.ApprovalUnavailable,
                    Message = "Trust approval is not configured for this run.",
                };
            }
            try
            {
                return handler(kind, id);
            }
            catch (Exception exception)
            {
                return new TrustPromotionOutcome
                {
                    Status = TrustPromotionStatus.Retained,
                    Reason = TrustPromotionReason.TransportError,
                    Message = "Trust approval failed closed: " + exception.Message,
                };
            }
        }

        private sealed class Scope : IDisposable
        {
            private readonly Func<TrustCandidateKind, Guid, TrustPromotionOutcome>? previous;
            private int disposed;

            internal Scope(Func<TrustCandidateKind, Guid, TrustPromotionOutcome>? previous)
            {
                this.previous = previous;
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref disposed, 1) == 0) Current.Value = previous;
            }
        }
    }
}
