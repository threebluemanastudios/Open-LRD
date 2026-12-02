using System;
using System.Linq;
using OPEN_LRD.Reasoning;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class RepetitionGuardTests
    {
        internal static void RunAll()
        {
            Program.Run("Repetition guard: a looping block stops output, but not before the minimum", RepetitionFires());
            Program.Run("Repetition guard: varied text never triggers", RepetitionIgnoresVariedText());
            Program.Run("Repetition guard: a short pattern repeated fewer than the required times does not trigger", RepetitionNeedsRepeats());
        }

        private static Action RepetitionFires()
        {
            return () =>
            {
                var guard = new RepetitionGuard();
                int[] block = { 11, 22, 33, 44, 55 };
                int firedAt = -1;
                for (int i = 0; i < 400 && firedAt < 0; i++)
                {
                    if (guard.Observe(block[i % block.Length])) firedAt = i + 1;
                }
                Program.Assert(firedAt > 0, "A 5-token loop should be detected.");
                Program.Assert(firedAt >= RepetitionGuard.MinGenerated, "Detection must not run before the minimum token count.");
                Program.Assert(firedAt <= RepetitionGuard.MinGenerated + 5 * RepetitionGuard.Repeats + 5,
                    "Detection should fire soon after the minimum count is reached.");
            };
        }

        private static Action RepetitionIgnoresVariedText()
        {
            return () =>
            {
                var guard = new RepetitionGuard();
                for (int i = 0; i < 2000; i++)
                {
                    Program.Assert(!guard.Observe(i % 997), "Non-repeating output must not be flagged.");
                }
            };
        }

        private static Action RepetitionNeedsRepeats()
        {
            return () =>
            {
                var guard = new RepetitionGuard();
                // Varied prefix long enough to pass the minimum, then a pattern repeated only three times.
                for (int i = 0; i < RepetitionGuard.MinGenerated + 10; i++)
                {
                    Program.Assert(!guard.Observe(1000 + i), "Varied prefix must not be flagged.");
                }
                int[] block = { 1, 2, 3, 4 };
                for (int r = 0; r < RepetitionGuard.Repeats - 1; r++)
                {
                    foreach (int t in block)
                    {
                        Program.Assert(!guard.Observe(t), "Fewer than the required repeats must not trigger.");
                    }
                }
            };
        }
    }
}
