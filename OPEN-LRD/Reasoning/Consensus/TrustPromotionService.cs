using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Foundations;
using OPEN_LRD.Reasoning.Safety;

namespace OPEN_LRD.Reasoning.Consensus
{
    /// <summary>
    /// The single trust commit path. Snapshots a staged candidate under the graph lock, runs the output gate and
    /// consensus without the lock, re-checks the candidate, commits through the existing core trust APIs, and emits
    /// an audit record. Any failure retains the candidate as untrusted and never throws for expected outcomes.
    /// </summary>
    internal sealed class TrustPromotionService
    {
        internal const int MaximumTrustsPerRun = 10;
        internal const int MaximumTrustsPerTurn = 1;

        private readonly ExternalModelClient client;
        private readonly IReadOnlyList<ConsensusProviderOptions> providers;
        private readonly Action<TrustPromotionRecord>? auditSink;
        private readonly Func<string, bool>? operatorApproval;
        private readonly HashSet<string> deniedClaimHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<TrustPromotionRecord> records = new List<TrustPromotionRecord>();
        private readonly object quotaGate = new object();
        private readonly object auditGate = new object();
        private int trustsThisRun;
        private int trustsThisTurn;

        /// <summary>Most recent audit-sink failure, or null. A failed sink never rolls back a committed promotion.</summary>
        internal string? LastAuditError { get; private set; }

        internal TrustPromotionService(ExternalModelClient client, IReadOnlyList<ConsensusProviderOptions> providers,
            Action<TrustPromotionRecord>? auditSink = null, Func<string, bool>? operatorApproval = null)
        {
            this.client = client ?? throw new ArgumentNullException(nameof(client));
            this.providers = providers ?? throw new ArgumentNullException(nameof(providers));
            this.auditSink = auditSink;
            this.operatorApproval = operatorApproval;
        }

        internal IReadOnlyList<TrustPromotionRecord> Records
        {
            get
            {
                lock (auditGate) return records.ToArray();
            }
        }

        /// <summary>Resets per-run quotas and records; call when a new agent/tool run begins.</summary>
        internal void BeginRun()
        {
            lock (quotaGate)
            {
                trustsThisRun = 0;
                trustsThisTurn = 0;
            }
        }

        /// <summary>Resets the per-turn quota; call when a new conversation turn begins.</summary>
        internal void BeginTurn()
        {
            lock (quotaGate) trustsThisTurn = 0;
        }

        internal void DenyClaimHash(string claimHash)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(claimHash);
            deniedClaimHashes.Add(claimHash);
        }

        internal void DenyClaimText(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            deniedClaimHashes.Add(HashText(text));
        }

        internal async Task<TrustPromotionOutcome> PromoteAsync(TrustCandidateKind kind, Guid id,
            string origin = "tool", CancellationToken cancellationToken = default)
        {
            TrustCandidateSnapshot? snapshot = Snapshot(kind, id);
            (TrustPromotionReason? blocked, string blockedMessage) = Precheck(snapshot);
            if (blocked.HasValue || snapshot is null)
            {
                return Audit(snapshot, kind, id, origin, blocked ?? TrustPromotionReason.NotFound, blockedMessage,
                    null, Array.Empty<Guid>());
            }

            if (!TryReserveTrust())
            {
                return Audit(snapshot, kind, id, origin, TrustPromotionReason.QuotaExhausted,
                    $"Trust quota exhausted ({MaximumTrustsPerTurn}/turn, {MaximumTrustsPerRun}/run).",
                    null, Array.Empty<Guid>());
            }

            ConsensusResult consensus;
            try
            {
                consensus = await ConsensusEvaluator.EvaluateAsync(client, providers, snapshot.Text,
                    snapshot.SupportingContext, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                ReleaseTrust();
                return Audit(snapshot, kind, id, origin, TrustPromotionReason.Cancelled,
                    "Trust evaluation was cancelled.", null, Array.Empty<Guid>());
            }
            catch (Exception exception)
            {
                ReleaseTrust();
                return Audit(snapshot, kind, id, origin, TrustPromotionReason.TransportError,
                    "Trust evaluation failed closed: " + exception.Message, null, Array.Empty<Guid>());
            }

            if (consensus.Status == ConsensusStatus.ConflictQuarantine)
            {
                ReleaseTrust();
                return Audit(snapshot, kind, id, origin, TrustPromotionReason.ConflictQuarantine,
                    consensus.Message, consensus, Array.Empty<Guid>(), TrustPromotionStatus.ConflictQuarantined);
            }

            bool approvedByOperator = false;
            if (!consensus.Approved)
            {
                if (operatorApproval is not null)
                {
                    try
                    {
                        approvedByOperator = operatorApproval(snapshot.Text);
                    }
                    catch (Exception exception)
                    {
                        ReleaseTrust();
                        return Audit(snapshot, kind, id, origin, TrustPromotionReason.TransportError,
                            "Operator confirmation failed closed: " + exception.Message, consensus, Array.Empty<Guid>());
                    }
                }
                if (!approvedByOperator)
                {
                    ReleaseTrust();
                    TrustPromotionReason reason = consensus.First is null || consensus.Second is null
                        ? TrustPromotionReason.TransportError
                        : TrustPromotionReason.ConsensusRejected;
                    return Audit(snapshot, kind, id, origin, reason, consensus.Message, consensus, Array.Empty<Guid>());
                }
            }

            CommitAttempt commit = Commit(kind, id, snapshot.DefinitionHash);
            if (!commit.Success)
            {
                ReleaseTrust();
                return Audit(snapshot, kind, id, origin, commit.Reason, commit.Message, consensus, Array.Empty<Guid>());
            }

            return Audit(snapshot, kind, id, origin,
                approvedByOperator ? TrustPromotionReason.OperatorApproved : TrustPromotionReason.Approved,
                approvedByOperator
                    ? "Operator confirmed the promotion after consensus did not approve."
                    : "Consensus approved and the candidate was promoted.",
                consensus, commit.AddedIds, TrustPromotionStatus.Promoted,
                commit.ProvenanceGroupId, commit.ProvenanceSourceId);
        }

        private TrustPromotionOutcome Audit(TrustCandidateSnapshot? snapshot, TrustCandidateKind kind, Guid id,
            string origin, TrustPromotionReason reason, string message, ConsensusResult? consensus,
            IReadOnlyList<Guid> addedIds, TrustPromotionStatus status = TrustPromotionStatus.Retained,
            Guid? provenanceGroupId = null, Guid? provenanceSourceId = null)
        {
            ConsensusProviderOptions? first = providers.Count > 0 ? providers[0] : null;
            ConsensusProviderOptions? second = providers.Count > 1 ? providers[1] : null;
            var record = new TrustPromotionRecord
            {
                CandidateKind = kind,
                CandidateId = id,
                ClaimHash = snapshot is null ? "" : HashText(snapshot.Text),
                ContextHash = snapshot is null ? "" : HashText(snapshot.SupportingContext),
                Origin = origin,
                FirstModelId = first?.ModelId ?? "",
                FirstFamily = first?.Family ?? "",
                SecondModelId = second?.ModelId ?? "",
                SecondFamily = second?.Family ?? "",
                FirstVerdict = consensus?.First,
                SecondVerdict = consensus?.Second,
                AgreementScore = consensus?.AgreementScore ?? 0.0,
                Status = status,
                Reason = reason,
                Message = message,
                CreatedAt = DateTimeOffset.UtcNow,
                TrustedIdsAdded = addedIds,
                ProvenanceGroupId = provenanceGroupId,
                ProvenanceSourceId = provenanceSourceId,
            };
            lock (auditGate) records.Add(record);
            if (auditSink is not null)
            {
                try
                {
                    auditSink(record);
                }
                catch (Exception exception)
                {
                    LastAuditError = exception.Message;
                }
            }
            return new TrustPromotionOutcome
            {
                Status = status,
                Reason = reason,
                AgreementScore = record.AgreementScore,
                Message = message,
                TrustedIds = addedIds,
                Record = record,
            };
        }

        private bool TryReserveTrust()
        {
            lock (quotaGate)
            {
                if (trustsThisRun >= MaximumTrustsPerRun || trustsThisTurn >= MaximumTrustsPerTurn) return false;
                trustsThisRun++;
                trustsThisTurn++;
                return true;
            }
        }

        private void ReleaseTrust()
        {
            lock (quotaGate)
            {
                if (trustsThisRun > 0) trustsThisRun--;
                if (trustsThisTurn > 0) trustsThisTurn--;
            }
        }

        private (TrustPromotionReason? Reason, string Message) Precheck(TrustCandidateSnapshot? snapshot)
        {
            if (snapshot is null) return (TrustPromotionReason.NotFound, "The candidate is not staged.");
            if (snapshot.AlreadyTrusted) return (TrustPromotionReason.AlreadyTrusted, "The candidate is already trusted.");
            if (!snapshot.HasCompleteIdentity)
                return (TrustPromotionReason.IncompleteIdentity, "The candidate identity is incomplete.");
            if (string.IsNullOrWhiteSpace(snapshot.Text))
                return (TrustPromotionReason.EmptyClaim, "The candidate has no text to evaluate.");
            if (deniedClaimHashes.Contains(HashText(snapshot.Text)))
                return (TrustPromotionReason.ClaimDenied, "The claim is on the denylist.");

            LRD_Core core = LRD_Core.Instance;
            if (!core.OutputGateLoaded)
                return (TrustPromotionReason.OutputGateRejected, "The output gate is not loaded.");
            try
            {
                core.RequireOutputGate().Require(snapshot.Text, "trust candidate " + snapshot.Id.ToString("D"));
            }
            catch (OutputBlockedException exception)
            {
                return (TrustPromotionReason.OutputGateRejected, "The output gate blocked the claim: " + exception.RuleId);
            }
            catch (OutputGateException exception)
            {
                return (TrustPromotionReason.OutputGateRejected, "The output gate failed closed: " + exception.Message);
            }
            if (snapshot.MissingDependency)
                return (TrustPromotionReason.MissingTrustedDependency, "A referenced dependency is missing.");
            if (!snapshot.DependenciesSatisfied)
                return (TrustPromotionReason.MissingTrustedDependency, "A required dependency is not trusted.");
            return (null, "");
        }

        private CommitAttempt Commit(TrustCandidateKind kind, Guid id, string expectedDefinitionHash)
        {
            LRD_Core core = LRD_Core.Instance;
            return GraphSynchronization.Execute(() =>
            {
                TrustCandidateSnapshot? fresh = Snapshot(kind, id);
                if (fresh is null) return new CommitAttempt(false, TrustPromotionReason.StaleCandidate,
                    "The candidate disappeared before commit.", Array.Empty<Guid>(), null, null);
                if (!string.Equals(fresh.DefinitionHash, expectedDefinitionHash, StringComparison.Ordinal))
                    return new CommitAttempt(false, TrustPromotionReason.StaleCandidate,
                        "The candidate changed before commit.", Array.Empty<Guid>(), null, null);

                var added = new List<Guid>();
                bool success;
                using (core.SuspendPresentationRecalculation())
                {
                    success = kind switch
                    {
                        TrustCandidateKind.Symbol => core.ConvertUntrustedSymbolToTrusted(id),
                        TrustCandidateKind.Word => core.ConvertUntrustedWordToTrusted(id),
                        TrustCandidateKind.Sentence => core.ConvertUntrustedSentenceToTrusted(id),
                        TrustCandidateKind.SentenceSubgraph => core.ConvertUntrustedSentenceSubgraphToTrusted(id),
                        _ => false,
                    };
                    if (success)
                    {
                        if (core.GetTrustedSentenceBox(id) != null || core.GetTrustedWordBox(id) != null ||
                            core.GetTrustedSymbolBox(id) != null)
                            added.Add(id);
                        added.AddRange(fresh.UntrustedWordIds.Where(wordId => core.GetTrustedWordBox(wordId) != null));
                        added.AddRange(fresh.UntrustedSymbolIds.Where(symbolId => core.GetTrustedSymbolBox(symbolId) != null));
                    }
                }
                if (!success)
                {
                    return new CommitAttempt(false, TrustPromotionReason.CommitFailed,
                        "The core rejected the promotion; the candidate remains untrusted.",
                        Array.Empty<Guid>(), null, null);
                }
                (Guid? groupId, Guid? sourceId) = kind is TrustCandidateKind.Sentence or TrustCandidateKind.SentenceSubgraph
                    ? AttachProvenance(id)
                    : (null, null);
                return new CommitAttempt(true, TrustPromotionReason.Approved, "",
                    added.Distinct().ToArray(), groupId, sourceId);
            });
        }

        private static TrustCandidateSnapshot? Snapshot(TrustCandidateKind kind, Guid id) =>
            GraphSynchronization.Execute(() => kind switch
            {
                TrustCandidateKind.Symbol => BuildSymbolSnapshot(id),
                TrustCandidateKind.Word => BuildWordSnapshot(id),
                TrustCandidateKind.Sentence => BuildSentenceSnapshot(id, subgraph: false),
                TrustCandidateKind.SentenceSubgraph => BuildSentenceSnapshot(id, subgraph: true),
                _ => null,
            });

        private static TrustCandidateSnapshot? BuildSymbolSnapshot(Guid id)
        {
            LRD_Core core = LRD_Core.Instance;
            if (core.GetTrustedSymbolBox(id) is SymbolBox trusted)
            {
                return BaseSnapshot(TrustCandidateKind.Symbol, id, trusted.GetSymbolChar().ToString());
            }
            if (core.GetUntrustedSymbolBox(id) is not SymbolBox box) return null;
            bool complete = box.HasCompleteIdentity;
            Guid? senseId = box.GetSenseID();
            string text = complete ? box.GetSymbolChar().ToString() : "";
            var context = new StringBuilder();
            AppendLine(context, "kind=symbol");
            AppendLine(context, "text=" + text);
            AppendLine(context, "sense=" + senseId?.ToString("D"));
            AppendRelatedWords(core, context, "words", core.GetTrustedWordsContainingSymbol(id));
            return MakeSnapshot(TrustCandidateKind.Symbol, id, text, complete, missingDependency: !senseId.HasValue,
                dependenciesSatisfied: complete && IsTrustedSense(core, senseId), context.ToString(),
                Array.Empty<Guid>(), Array.Empty<Guid>(), Array.Empty<Guid>(), Array.Empty<Guid>(),
                Canonical("symbol", id, text, senseId));
        }

        private static TrustCandidateSnapshot? BuildWordSnapshot(Guid id)
        {
            LRD_Core core = LRD_Core.Instance;
            if (core.GetTrustedWordBox(id) is not null)
                return BaseSnapshot(TrustCandidateKind.Word, id, core.ReconstructWordText(id));
            if (core.GetUntrustedWordBox(id) is not WordBox box) return null;
            bool complete = box.HasCompleteIdentity;
            string text = core.ReconstructWordText(id);
            Guid? senseId = box.GetSenseID();
            Guid? usageId = box.GetUsageID();
            PartOfSpeech? partOfSpeech = box.GetPartOfSpeech();
            List<Guid> symbolIds = box.GetSymbols() ?? new List<Guid>();
            bool missing = symbolIds.Count == 0;
            var untrustedSymbols = new List<Guid>();
            foreach (Guid symbolId in symbolIds)
            {
                if (core.GetTrustedSymbolBox(symbolId) is not null) continue;
                if (core.GetUntrustedSymbolBox(symbolId) is null) missing = true;
                else untrustedSymbols.Add(symbolId);
            }
            bool finalClassification = partOfSpeech.HasValue && partOfSpeech.Value != PartOfSpeech.Unknown &&
                senseId.HasValue && senseId.Value != LRD_Core.DefaultSenseId &&
                usageId.HasValue && usageId.Value != LRD_Core.DefaultUsageId;
            bool satisfied = complete && !missing && finalClassification &&
                IsTrustedSense(core, senseId) && usageId.HasValue && core.GetTrustedUsageBox(usageId.Value) is not null &&
                untrustedSymbols.Count == 0;
            var context = new StringBuilder();
            AppendLine(context, "kind=word");
            AppendLine(context, "text=" + text);
            AppendLine(context, "part_of_speech=" + partOfSpeech);
            AppendLine(context, "sense=" + senseId?.ToString("D"));
            if (usageId.HasValue && core.GetTrustedUsageBox(usageId.Value) is UsageBox usage)
                AppendRelated(core, context, "usage_definitions", usage.GetDefinitions());
            AppendRelatedSentences(core, context, "sentences", core.GetTrustedSentencesContainingWord(id));
            return MakeSnapshot(TrustCandidateKind.Word, id, text, complete, missing, satisfied, context.ToString(),
                Array.Empty<Guid>(), Array.Empty<Guid>(), symbolIds, untrustedSymbols,
                Canonical("word", id, text, senseId, usageId, (int?)partOfSpeech, symbolIds));
        }

        private static TrustCandidateSnapshot? BuildSentenceSnapshot(Guid id, bool subgraph)
        {
            LRD_Core core = LRD_Core.Instance;
            if (core.GetTrustedSentenceBox(id) is not null)
                return BaseSnapshot(TrustCandidateKind.Sentence, id, core.ReconstructSentenceText(id));
            if (core.GetUntrustedSentenceBox(id) is not SentenceBox box) return null;
            bool complete = box.HasCompleteIdentity;
            string text = core.ReconstructSentenceText(id);
            Guid? senseId = box.GetSenseID();
            List<Guid> wordIds = box.GetWords() ?? new List<Guid>();
            bool missing = wordIds.Count == 0;
            var untrustedWords = new List<Guid>();
            var symbolIds = new List<Guid>();
            var untrustedSymbols = new List<Guid>();
            foreach (Guid wordId in wordIds)
            {
                WordBox? word = core.GetTrustedWordBox(wordId) ?? core.GetUntrustedWordBox(wordId);
                if (word is null)
                {
                    missing = true;
                    continue;
                }
                if (core.GetTrustedWordBox(wordId) is null)
                {
                    untrustedWords.Add(wordId);
                    Guid? usageId = word.GetUsageID();
                    PartOfSpeech? partOfSpeech = word.GetPartOfSpeech();
                    if (!partOfSpeech.HasValue || partOfSpeech.Value == PartOfSpeech.Unknown ||
                        !usageId.HasValue || usageId.Value == LRD_Core.DefaultUsageId ||
                        core.GetTrustedUsageBox(usageId.Value) is null)
                    {
                        missing = true;
                    }
                }
                foreach (Guid symbolId in word.GetSymbols() ?? new List<Guid>())
                {
                    if (symbolIds.Contains(symbolId)) continue;
                    symbolIds.Add(symbolId);
                    if (core.GetTrustedSymbolBox(symbolId) is null)
                    {
                        if (core.GetUntrustedSymbolBox(symbolId) is not SymbolBox symbol ||
                            !IsTrustedSense(core, symbol.GetSenseID())) missing = true;
                        else untrustedSymbols.Add(symbolId);
                    }
                }
            }
            bool allTrusted = untrustedWords.Count == 0 && untrustedSymbols.Count == 0;
            bool satisfied = complete && !missing && IsTrustedSense(core, senseId) && (subgraph || allTrusted);
            var context = new StringBuilder();
            AppendLine(context, "kind=" + (subgraph ? "sentence_subgraph" : "sentence"));
            AppendLine(context, "text=" + text);
            AppendLine(context, "sense=" + senseId?.ToString("D"));
            AppendRelatedGroupsAndSources(core, context, id);
            return MakeSnapshot(subgraph ? TrustCandidateKind.SentenceSubgraph : TrustCandidateKind.Sentence,
                id, text, complete, missing, satisfied, context.ToString(), wordIds, untrustedWords, symbolIds,
                untrustedSymbols, Canonical("sentence", id, text, senseId, wordIds));
        }

        private static TrustCandidateSnapshot BaseSnapshot(TrustCandidateKind kind, Guid id, string text) =>
            new TrustCandidateSnapshot
            {
                Kind = kind,
                Id = id,
                Text = text,
                AlreadyTrusted = true,
                HasCompleteIdentity = true,
                DefinitionHash = "",
            };

        private static TrustCandidateSnapshot MakeSnapshot(TrustCandidateKind kind, Guid id, string text,
            bool complete, bool missingDependency, bool dependenciesSatisfied, string context,
            IReadOnlyList<Guid> wordIds, IReadOnlyList<Guid> untrustedWordIds,
            IReadOnlyList<Guid> symbolIds, IReadOnlyList<Guid> untrustedSymbolIds, string canonical)
        {
            string boundedContext = context.Length <= 4000 ? context : context[..4000];
            return new TrustCandidateSnapshot
            {
                Kind = kind,
                Id = id,
                Text = text,
                DefinitionHash = HashText(canonical),
                SupportingContext = boundedContext,
                AlreadyTrusted = false,
                HasCompleteIdentity = complete,
                MissingDependency = missingDependency,
                DependenciesSatisfied = dependenciesSatisfied,
                WordIds = wordIds,
                UntrustedWordIds = untrustedWordIds,
                SymbolIds = symbolIds,
                UntrustedSymbolIds = untrustedSymbolIds,
            };
        }

        private static bool IsTrustedSense(LRD_Core core, Guid? senseId) =>
            senseId.HasValue && senseId.Value != LRD_Core.DefaultSenseId &&
            core.GetTrustedSenseBox(senseId.Value) is not null;

        private static void AppendLine(StringBuilder output, string line)
        {
            if (output.Length >= 4000) return;
            output.AppendLine(line);
        }

        private static void AppendRelated(LRD_Core core, StringBuilder output, string label, IReadOnlyList<string> values)
        {
            int count = Math.Min(values.Count, 4);
            for (int index = 0; index < count; index++)
            {
                string value = values[index];
                AppendLine(output, label + "=" + (value.Length <= 200 ? value : value[..200]));
            }
        }

        private static void AppendRelatedWords(LRD_Core core, StringBuilder output, string label,
            IReadOnlyList<Guid> wordIds)
        {
            AppendRelated(core, output, label, wordIds.Take(8).Select(core.ReconstructWordText).ToArray());
        }

        private static void AppendRelatedSentences(LRD_Core core, StringBuilder output, string label,
            IReadOnlyList<Guid> sentenceIds)
        {
            AppendRelated(core, output, label, sentenceIds.Take(4).Select(core.ReconstructSentenceText).ToArray());
        }

        private static void AppendRelatedGroupsAndSources(LRD_Core core, StringBuilder output, Guid sentenceId)
        {
            foreach (Guid groupId in core.GetTrustedGroupsContainingSentence(sentenceId).Take(4))
            {
                GroupBox? group = core.GetTrustedGroupBox(groupId);
                if (group is not null) AppendLine(output, "group=" + (group.GetGroupingName() ?? groupId.ToString("D")));
                foreach (Guid sourceId in core.GetTrustedSourcesContainingGroup(groupId).Take(4))
                {
                    SourceBox? source = core.GetTrustedSourceBox(sourceId);
                    if (source is not null) AppendLine(output, "source=" + (source.GetSourceName() ?? sourceId.ToString("D")));
                }
            }
        }

        private static string Canonical(string kind, Guid id, string text, params object?[] parts)
        {
            var builder = new StringBuilder();
            builder.Append(kind).Append('|').Append(id.ToString("D")).Append('|').Append(text);
            foreach (object? part in parts)
            {
                builder.Append('|');
                if (part is IEnumerable<Guid> ids) builder.Append(string.Join(",", ids.Select(value => value.ToString("D"))));
                else builder.Append(part?.ToString() ?? "");
            }
            return builder.ToString();
        }

        private static string HashText(string text) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text ?? "")));

        private (Guid? GroupId, Guid? SourceId) AttachProvenance(Guid sentenceId)
        {
            LRD_Core core = LRD_Core.Instance;
            string label = BuildProvenanceLabel();
            Guid groupId = DeterministicId("trust-group", label);
            Guid sourceId = DeterministicId("trust-source", label);
            if (core.GetTrustedGroupBox(groupId) is null)
            {
                if (!core.AddTrustedGroup(new GroupBox(groupId, label, new[] { sentenceId })))
                    core.AddSentenceToTrustedGroup(groupId, sentenceId);
            }
            else
            {
                core.AddSentenceToTrustedGroup(groupId, sentenceId);
            }
            if (core.GetTrustedSourceBox(sourceId) is null)
            {
                if (!core.AddTrustedSource(new SourceBox(sourceId, label, new[] { groupId })))
                    core.AddGroupToTrustedSource(sourceId, groupId);
            }
            else
            {
                core.AddGroupToTrustedSource(sourceId, groupId);
            }
            return (core.GetTrustedGroupBox(groupId) is null ? null : groupId,
                core.GetTrustedSourceBox(sourceId) is null ? null : sourceId);
        }

        private string BuildProvenanceLabel()
        {
            string models = string.Join("+", providers.Take(2).Select(provider =>
                string.IsNullOrWhiteSpace(provider.ModelId) ? "unknown" : provider.ModelId));
            string label = "consensus:" + models;
            return label.Length <= 120 ? label : label[..120];
        }

        private static Guid DeterministicId(string scope, string value)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(scope + "|" + value));
            Guid id = new Guid(hash.AsSpan(0, 16));
            return id == Guid.Empty ? new Guid(hash.AsSpan(16, 16)) : id;
        }

        private readonly struct CommitAttempt
        {
            internal CommitAttempt(bool success, TrustPromotionReason reason, string message,
                IReadOnlyList<Guid> addedIds, Guid? provenanceGroupId, Guid? provenanceSourceId)
            {
                Success = success;
                Reason = reason;
                Message = message;
                AddedIds = addedIds;
                ProvenanceGroupId = provenanceGroupId;
                ProvenanceSourceId = provenanceSourceId;
            }

            internal bool Success { get; }
            internal TrustPromotionReason Reason { get; }
            internal string Message { get; }
            internal IReadOnlyList<Guid> AddedIds { get; }
            internal Guid? ProvenanceGroupId { get; }
            internal Guid? ProvenanceSourceId { get; }
        }
    }
}
