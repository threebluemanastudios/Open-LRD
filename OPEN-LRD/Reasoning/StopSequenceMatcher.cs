using System;
using System.Collections.Generic;
using System.Linq;

namespace OPEN_LRD.Reasoning
{
    /// <summary>
    /// Detects text stop sequences in streamed completion text. Matches are case-sensitive and deterministic: the
    /// earliest match wins, and ties are broken by the longest sequence, then ordinal order.
    /// </summary>
    public sealed class StopSequenceMatcher
    {
        private readonly string[] sequences;

        /// <summary>Creates a matcher. Empty or whitespace sequences are ignored.</summary>
        /// <param name="sequences">Stop sequences to detect.</param>
        public StopSequenceMatcher(IEnumerable<string>? sequences)
        {
            this.sequences = (sequences ?? Array.Empty<string>())
                .Where(s => !string.IsNullOrEmpty(s))
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(s => s.Length)
                .ThenBy(s => s, StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>True when the matcher has at least one sequence.</summary>
        public bool HasSequences => sequences.Length > 0;

        /// <summary>The configured sequences in deterministic order.</summary>
        public IReadOnlyList<string> Sequences => sequences;

        /// <summary>
        /// Finds the earliest stop sequence in <paramref name="text"/>.
        /// </summary>
        /// <param name="text">Accumulated completion text.</param>
        /// <param name="matchStart">Index where the matched sequence begins, or -1.</param>
        /// <param name="sequence">The matched sequence, or null.</param>
        /// <returns>True when a sequence matched.</returns>
        public bool TryFind(string text, out int matchStart, out string? sequence)
        {
            matchStart = -1;
            sequence = null;
            if (text.Length == 0 || sequences.Length == 0) return false;
            foreach (string candidate in sequences)
            {
                int index = text.IndexOf(candidate, StringComparison.Ordinal);
                if (index < 0) continue;
                if (matchStart < 0 || index < matchStart ||
                    (index == matchStart && candidate.Length > (sequence?.Length ?? 0)))
                {
                    matchStart = index;
                    sequence = candidate;
                }
            }
            return matchStart >= 0;
        }
    }
}
