using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace OPEN_LRD.Reasoning
{
    internal readonly record struct ScratchpadStageResult(int Id, int Count, bool Duplicate);

    /// <summary>
    /// Ephemeral per-<see cref="RcDecoder"/>-run scratchpad. Entries are bounded, normalized for duplicate
    /// detection, never persisted, and visible only while the run scope is active.
    /// </summary>
    internal sealed class ScratchpadStore
    {
        internal const int MaximumEntries = 32;
        internal const int MaximumEntryCharacters = 1_000;
        internal const int MaximumSnapshotCharacters = 4_000;

        private static readonly AsyncLocal<ScratchpadStore?> Ambient = new AsyncLocal<ScratchpadStore?>();

        private readonly List<ScratchpadEntry> entries = new List<ScratchpadEntry>(MaximumEntries);
        private readonly Dictionary<string, int> idsByContent = new Dictionary<string, int>(StringComparer.Ordinal);

        internal static ScratchpadStore? Current => Ambient.Value;

        internal int Count => entries.Count;

        internal static IDisposable Use(ScratchpadStore store)
        {
            ArgumentNullException.ThrowIfNull(store);
            ScratchpadStore? previous = Ambient.Value;
            Ambient.Value = store;
            return new Scope(previous);
        }

        internal ScratchpadStageResult Stage(string content)
        {
            ArgumentNullException.ThrowIfNull(content);
            if (content.Contains("\\boxed", StringComparison.Ordinal))
                throw new ArgumentException("Staged content must not contain \\boxed{}.", nameof(content));
            if (content.Length > MaximumEntryCharacters)
                throw new ArgumentException("Staged content exceeds 1,000 characters.", nameof(content));
            string normalized = Normalize(content);
            if (normalized.Length == 0)
                throw new ArgumentException("Staged content cannot be empty or whitespace.", nameof(content));
            if (idsByContent.TryGetValue(normalized, out int existing))
                return new ScratchpadStageResult(existing, entries.Count, Duplicate: true);
            if (entries.Count >= MaximumEntries)
                throw new InvalidOperationException("The scratchpad already holds 32 entries; no more can be staged.");

            int id = entries.Count + 1;
            entries.Add(new ScratchpadEntry(id, normalized));
            idsByContent[normalized] = id;
            return new ScratchpadStageResult(id, entries.Count, Duplicate: false);
        }

        internal string Snapshot()
        {
            if (entries.Count == 0) return string.Empty;
            var builder = new StringBuilder("Staged answers: ").Append(entries.Count);
            bool truncated = false;
            foreach (ScratchpadEntry entry in entries)
            {
                string line = "\n[" + entry.Id + "] " + entry.Content;
                if (builder.Length + line.Length + 40 > MaximumSnapshotCharacters)
                {
                    truncated = true;
                    break;
                }
                builder.Append(line);
            }
            if (truncated) builder.Append("\n[TRUNCATED entries=").Append(entries.Count).Append(']');
            return builder.ToString();
        }

        private static string Normalize(string content)
        {
            string text = content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
            var builder = new StringBuilder(text.Length);
            bool pendingSpace = false;
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = builder.Length > 0;
                    continue;
                }
                if (pendingSpace)
                {
                    builder.Append(' ');
                    pendingSpace = false;
                }
                builder.Append(c);
            }
            return builder.ToString();
        }

        private sealed class Scope : IDisposable
        {
            private readonly ScratchpadStore? previous;
            private bool disposed;

            internal Scope(ScratchpadStore? previous) => this.previous = previous;

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                Ambient.Value = previous;
            }
        }

        private readonly record struct ScratchpadEntry(int Id, string Content);
    }
}
