using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace OPEN_LRD.Reasoning.Consensus
{
    /// <summary>
    /// Append-only JSON-lines audit outbox for trust decisions. Each record is one line so a partial write cannot
    /// corrupt earlier entries. The log never receives credentials; verdicts and rationale are model output only.
    /// </summary>
    internal sealed class TrustPromotionAuditLog
    {
        private static readonly JsonSerializerOptions SerializerOptions = new JsonSerializerOptions
        {
            WriteIndented = false,
        };

        private readonly object gate = new object();
        private readonly string path;

        internal TrustPromotionAuditLog(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            this.path = path;
        }

        /// <summary>Full path of the audit file.</summary>
        internal string Path => path;

        /// <summary>Most recent append failure, or null after a successful append.</summary>
        internal string? LastError { get; private set; }

        internal void Append(TrustPromotionRecord record)
        {
            ArgumentNullException.ThrowIfNull(record);
            string line = JsonSerializer.Serialize(ToPayload(record), SerializerOptions);
            lock (gate)
            {
                try
                {
                    string? directory = System.IO.Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                    using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                    using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                    writer.Write(line);
                    writer.Write('\n');
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                    LastError = null;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    LastError = exception.Message;
                    throw;
                }
            }
        }

        private static object ToPayload(TrustPromotionRecord record) => new
        {
            timestamp = record.CreatedAt,
            candidate_kind = record.CandidateKind.ToString(),
            candidate_id = record.CandidateId.ToString("D"),
            claim_hash = record.ClaimHash,
            context_hash = record.ContextHash,
            origin = record.Origin,
            models = new[]
            {
                new { model_id = record.FirstModelId, family = record.FirstFamily },
                new { model_id = record.SecondModelId, family = record.SecondFamily },
            },
            first_verdict = ToVerdict(record.FirstVerdict),
            second_verdict = ToVerdict(record.SecondVerdict),
            agreement_score = record.AgreementScore,
            status = record.Status.ToString(),
            reason = record.Reason.ToString(),
            message = record.Message,
            trusted_ids_added = record.TrustedIdsAdded.Select(id => id.ToString("D")).ToArray(),
            provenance_group_id = record.ProvenanceGroupId?.ToString("D"),
            provenance_source_id = record.ProvenanceSourceId?.ToString("D"),
        };

        private static object? ToVerdict(ConsensusModelVerdict? verdict) => verdict is null
            ? null
            : new
            {
                verdict = verdict.Verdict.ToString().ToUpperInvariant(),
                confidence = verdict.Confidence,
                normalized_claim = verdict.NormalizedClaim,
                rationale = verdict.Rationale,
                contradictions = verdict.Contradictions.ToArray(),
            };
    }
}
