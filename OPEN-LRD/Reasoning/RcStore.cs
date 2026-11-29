using System;
using System.Collections.Generic;
using System.Linq;

namespace OPEN_LRD.Reasoning
{
    /// <summary>Kind of a Reasoning Cache turn. Reasoning and summary turns never enter the graph.</summary>
    public enum RcTurnKind : byte
    {
        /// <summary>A reasoning turn.</summary>
        Reasoning = 0,
        /// <summary>A summary turn.</summary>
        Summary = 1
    }

    /// <summary>One reasoning or summary turn of a Reasoning Cache session.</summary>
    public sealed class RcTurn
    {
        /// <summary>Creates a validated turn.</summary>
        /// <param name="turnId">Unique turn identifier within the session.</param>
        /// <param name="kind">Reasoning or summary.</param>
        /// <param name="text">Turn text. Not null.</param>
        /// <param name="promptTokens">Prompt token count, non-negative.</param>
        /// <param name="completionTokens">Completion token count, non-negative.</param>
        /// <param name="finishReason">Why generation stopped, for example "boxed" or "length". Not null.</param>
        /// <param name="parentTurnId">Previous turn in the session, or null for the first turn.</param>
        public RcTurn(Guid turnId, RcTurnKind kind, string text, int promptTokens, int completionTokens,
            string finishReason, Guid? parentTurnId)
        {
            if (turnId == Guid.Empty) throw new ArgumentException("Turn identifiers cannot be Guid.Empty.", nameof(turnId));
            if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(finishReason);
            if (promptTokens < 0) throw new ArgumentOutOfRangeException(nameof(promptTokens), "Token counts must be non-negative.");
            if (completionTokens < 0) throw new ArgumentOutOfRangeException(nameof(completionTokens), "Token counts must be non-negative.");
            if (parentTurnId == Guid.Empty) throw new ArgumentException("Parent turn identifiers cannot be Guid.Empty.", nameof(parentTurnId));

            TurnId = turnId;
            Kind = kind;
            Text = text;
            PromptTokens = promptTokens;
            CompletionTokens = completionTokens;
            FinishReason = finishReason;
            ParentTurnId = parentTurnId;
        }

        /// <summary>Turn identifier.</summary>
        public Guid TurnId { get; }
        /// <summary>Reasoning or summary.</summary>
        public RcTurnKind Kind { get; }
        /// <summary>Turn text.</summary>
        public string Text { get; }
        /// <summary>Prompt token count.</summary>
        public int PromptTokens { get; }
        /// <summary>Completion token count.</summary>
        public int CompletionTokens { get; }
        /// <summary>Why generation stopped.</summary>
        public string FinishReason { get; }
        /// <summary>Previous turn, or null for the first turn.</summary>
        public Guid? ParentTurnId { get; }
    }

    /// <summary>A Reasoning Cache session: an ordered list of turns.</summary>
    public sealed class RcSession
    {
        private readonly List<RcTurn> turns;

        /// <summary>Creates a session. Turns must be unique and each parent must be an earlier turn in the list.</summary>
        public RcSession(Guid sessionId, IEnumerable<RcTurn> turns)
        {
            if (sessionId == Guid.Empty) throw new ArgumentException("Session identifiers cannot be Guid.Empty.", nameof(sessionId));
            ArgumentNullException.ThrowIfNull(turns);
            this.turns = turns.ToList();
            HashSet<Guid> seen = new HashSet<Guid>();
            foreach (RcTurn turn in this.turns)
            {
                ArgumentNullException.ThrowIfNull(turn);
                if (!seen.Add(turn.TurnId)) throw new ArgumentException($"Duplicate turn '{turn.TurnId}'.", nameof(turns));
                if (turn.ParentTurnId is Guid parent && !seen.Contains(parent) || turn.ParentTurnId == turn.TurnId)
                    throw new ArgumentException($"Turn '{turn.TurnId}' has a parent that is not an earlier turn.", nameof(turns));
            }
            SessionId = sessionId;
        }

        /// <summary>Session identifier.</summary>
        public Guid SessionId { get; }
        /// <summary>Turns in order. Read-only copy.</summary>
        public IReadOnlyList<RcTurn> Turns => turns.ToList();
    }

    /// <summary>In-memory collection of Reasoning Cache sessions. Persisted as partition <c>RcSessions</c>.</summary>
    public sealed class RcStore
    {
        private readonly Dictionary<Guid, RcSession> sessions = new Dictionary<Guid, RcSession>();

        /// <summary>Number of sessions.</summary>
        public int Count => sessions.Count;

        /// <summary>Adds a session. Returns false if a session with the same ID already exists.</summary>
        public bool Add(RcSession session)
        {
            ArgumentNullException.ThrowIfNull(session);
            return sessions.TryAdd(session.SessionId, session);
        }

        /// <summary>Gets a session by ID, or null.</summary>
        public RcSession? Get(Guid sessionId) => sessions.TryGetValue(sessionId, out RcSession? session) ? session : null;

        /// <summary>Removes a session. Returns false if absent.</summary>
        public bool Remove(Guid sessionId) => sessions.Remove(sessionId);

        /// <summary>All sessions, ordered by ID for deterministic output.</summary>
        public IReadOnlyList<RcSession> Snapshot() => sessions.Values.OrderBy(s => s.SessionId).ToList();

        /// <summary>Removes all sessions.</summary>
        public void Clear() => sessions.Clear();
    }
}
