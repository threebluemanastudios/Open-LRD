using System;
using System.Collections.Generic;

namespace OPEN_LRD.Reasoning
{
    /// <summary>
    /// Token-level repetition heuristic for decoder loops. Reports a repetition when the most recent
    /// tokens consist of a block of length L (MinPeriod..MaxPeriod) repeated at least Repeats times in a row.
    /// No checks run until MinGenerated tokens have been observed, so short legitimate patterns are not cut off.
    /// </summary>
    public sealed class RepetitionGuard
    {
        /// <summary>Shortest repeating block length checked.</summary>
        public const int MinPeriod = 4;
        /// <summary>Longest repeating block length checked.</summary>
        public const int MaxPeriod = 64;
        /// <summary>Number of consecutive repetitions of the block required to trigger.</summary>
        public const int Repeats = 4;
        /// <summary>No detection is attempted before this many tokens have been generated.</summary>
        public const int MinGenerated = 64;

        private readonly List<int> history = new List<int>();

        /// <summary>Appends a generated token and returns true if the output now ends in a repeating loop.</summary>
        public bool Observe(int token)
        {
            history.Add(token);
            int n = history.Count;
            if (n < MinGenerated) return false;

            for (int period = MinPeriod; period <= MaxPeriod; period++)
            {
                int span = period * Repeats;
                if (n < span) break;
                if (IsPeriodic(n - span, period)) return true;
            }
            return false;
        }

        /// <summary>Copies the observed token history so a forked decode branch can continue independently.</summary>
        internal RepetitionGuard Clone()
        {
            var copy = new RepetitionGuard();
            copy.history.AddRange(history);
            return copy;
        }

        // True if history[start..n) has period `period`, i.e. history[i] == history[i + period] for every valid i.
        private bool IsPeriodic(int start, int period)
        {
            int n = history.Count;
            for (int i = start; i + period < n; i++)
            {
                if (history[i] != history[i + period]) return false;
            }
            return true;
        }
    }
}
