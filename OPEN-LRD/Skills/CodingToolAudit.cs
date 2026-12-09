using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OPEN_LRD.Skills
{
    /// <summary>One bounded record of a coding-tool call. It never contains file content or regex patterns.</summary>
    public sealed class CodingToolAuditRecord
    {
        /// <summary>Run identifier shared by every call in one RC run.</summary>
        public string RunId { get; init; } = "";
        /// <summary>Monotonic call sequence within the run.</summary>
        public long Sequence { get; init; }
        /// <summary>Registry key of the tool.</summary>
        public string Tool { get; init; } = "";
        /// <summary>Workspace-relative path, or an empty string when the call had no valid path.</summary>
        public string RelativePath { get; init; } = "";
        /// <summary>SHA-256 over the call's path and scalar arguments.</summary>
        public string ArgsSha256 { get; init; } = "";
        /// <summary>Declared effect; read for v1 coding tools.</summary>
        public string Effect { get; init; } = "read";
        /// <summary>True when the call produced a normal result.</summary>
        public bool Ok { get; init; }
        /// <summary>Hash of the file before the call when available.</summary>
        public string FileSha256Before { get; init; } = "";
        /// <summary>Hash of the file after the call when available; v1 reads leave it empty.</summary>
        public string FileSha256After { get; init; } = "";
        /// <summary>Bytes read or scanned.</summary>
        public long Bytes { get; init; }
        /// <summary>Matches reported by GREP.</summary>
        public int Matches { get; init; }
        /// <summary>Elapsed milliseconds.</summary>
        public double DurationMs { get; init; }
        /// <summary>Approval identifier; empty in read-only v1.</summary>
        public string ApprovalId { get; init; } = "";
        /// <summary>Short outcome or failure category, without content.</summary>
        public string Message { get; init; } = "";
        /// <summary>UTC timestamp.</summary>
        public DateTimeOffset TimestampUtc { get; init; }
    }

    /// <summary>
    /// Bounded in-memory audit ring for coding-tool calls plus an optional append-only JSONL log. The log is capped at
    /// one MiB per run, and audit failures never fail a tool call.
    /// </summary>
    public sealed class CodingToolAudit
    {
        /// <summary>Maximum records retained in memory.</summary>
        public const int RingCapacity = 256;

        /// <summary>Maximum bytes written to the optional log per run.</summary>
        public const long MaximumLogBytes = 1024 * 1024;

        private readonly object gate = new object();
        private readonly Queue<CodingToolAuditRecord> ring = new Queue<CodingToolAuditRecord>(RingCapacity);
        private readonly string? logPath;
        private long sequence;
        private long logBytes;

        /// <summary>Creates a ring buffer and an optional JSONL log at <paramref name="logPath"/>.</summary>
        /// <param name="logPath">Log path, or null to disable the file log. A null log leaves the ring active.</param>
        public CodingToolAudit(string? logPath = null)
        {
            this.logPath = string.IsNullOrWhiteSpace(logPath) ? null : logPath;
            if (this.logPath is not null)
            {
                try
                {
                    FileInfo info = new FileInfo(this.logPath);
                    if (info.Exists) logBytes = Math.Min(info.Length, MaximumLogBytes);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>Identifier shared by every record produced by this audit instance.</summary>
        public string RunId { get; } = Guid.NewGuid().ToString("N");

        /// <summary>Returns a snapshot of retained records in call order.</summary>
        public IReadOnlyList<CodingToolAuditRecord> Snapshot()
        {
            lock (gate) return ring.ToArray();
        }

        /// <summary>Hashes arguments for audit without storing their values.</summary>
        /// <param name="values">Values to include, separated by a unit separator.</param>
        public static string HashArguments(params string?[] values)
        {
            var text = new StringBuilder();
            foreach (string? value in values)
            {
                text.Append(value ?? "").Append('\u001f');
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
        }

        internal void Record(CodingToolAuditRecord record)
        {
            lock (gate)
            {
                sequence++;
                var stored = new CodingToolAuditRecord
                {
                    RunId = RunId,
                    Sequence = sequence,
                    Tool = record.Tool,
                    RelativePath = record.RelativePath,
                    ArgsSha256 = record.ArgsSha256,
                    Effect = record.Effect,
                    Ok = record.Ok,
                    FileSha256Before = record.FileSha256Before,
                    FileSha256After = record.FileSha256After,
                    Bytes = record.Bytes,
                    Matches = record.Matches,
                    DurationMs = record.DurationMs,
                    ApprovalId = record.ApprovalId,
                    Message = record.Message,
                    TimestampUtc = record.TimestampUtc,
                };
                if (ring.Count == RingCapacity) ring.Dequeue();
                ring.Enqueue(stored);
                WriteLog(stored);
            }
        }

        private void WriteLog(CodingToolAuditRecord record)
        {
            if (logPath is null || logBytes >= MaximumLogBytes) return;
            try
            {
                string directory = Path.GetDirectoryName(logPath) ?? "";
                if (directory.Length > 0) Directory.CreateDirectory(directory);
                string line = JsonSerializer.Serialize(record) + "\n";
                int bytes = Encoding.UTF8.GetByteCount(line);
                if (logBytes + bytes > MaximumLogBytes) return;
                File.AppendAllText(logPath, line, new UTF8Encoding(false));
                logBytes += bytes;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
