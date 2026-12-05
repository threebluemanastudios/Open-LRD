using System;
using OPEN_LRD.Foundations;
using OPEN_LRD.Skills;

namespace OPEN_LRD.SmokeTests
{
    // R-18: expressions may only call an explicit allowlist of bounded scalar functions.
    internal static class ExpressionAllowlistTests
    {
        internal static void RunAll()
        {
            Program.Run("Expression allowlist: non-allowlisted skill methods are rejected", NonAllowlistedMethodsAreRejected());
            Program.Run("Expression allowlist: unbounded integer arguments are rejected", UnboundedArgumentsAreRejected());
            Program.Run("Expression allowlist: allowlisted calls within caps still evaluate", AllowlistedCallsStillEvaluate());
        }

        private static Action NonAllowlistedMethodsAreRejected()
        {
            return () =>
            {
                // Loop-heavy Math_1 methods are deliberately excluded from the allowlist.
                Program.AssertThrows<FormatException>(
                    () => Math_3.Evaluate("Math_1.CalculateFactorial(5)", "x", 0.0),
                    "A non-allowlisted Math_1 method must not be callable from an expression.");
                Program.AssertThrows<FormatException>(
                    () => Math_3.Evaluate("Math_1.CalculateCombinations(10, 3)", "x", 0.0),
                    "A non-allowlisted combinations method must not be callable from an expression.");

                // Domain skills are dispatchable as FunctionBoxes but are not expression-callable.
                Program.AssertThrows<FormatException>(
                    () => Math_3.Evaluate("BasicPhysics.Force(1, 2)", "x", 0.0),
                    "A domain skill method must not be callable from an expression.");

                // The allowlist still resolves the ordinary math helpers.
                Program.AssertEqual(Math_3.Evaluate("Math_2.CalculateHypotenuse(3, 4)", "x", 0.0), 5.0,
                    "An allowlisted geometry helper should evaluate.");
            };
        }

        private static Action UnboundedArgumentsAreRejected()
        {
            return () =>
            {
                Program.AssertThrows<ExpressionCallLimitException>(
                    () => Math_3.Evaluate("Math_1.CalculatePowerInt(2, 1000000000)", "x", 0.0),
                    "An unbounded integer exponent must be rejected by the expression cap.");
                Program.AssertThrows<ExpressionCallLimitException>(
                    () => Math_3.Evaluate("Math_1.CalculatePowerInt(2, 100001)", "x", 0.0),
                    "An exponent above the fixed cap must be rejected.");
                Program.AssertThrows<ExpressionCallLimitException>(
                    () => Math_3.Evaluate("DiscreteMath.Binomial(1000000000, 2)", "x", 0.0),
                    "A discrete-math loop argument above the cap must be rejected.");
            };
        }

        private static Action AllowlistedCallsStillEvaluate()
        {
            return () =>
            {
                Program.AssertEqual(Math_3.Evaluate("Math_1.CalculatePowerInt(2, 10)", "x", 0.0), 1024.0,
                    "An exponent at or below the cap should still evaluate.");
                Program.AssertEqual(Math_3.Evaluate("Math_1.CalculateGCD(12, 18)", "x", 0.0), 6.0,
                    "An allowlisted integer helper should still evaluate.");
                Program.AssertEqual(Math_3.Evaluate("Math_1.AddDouble(1, 2) + Math_1.SquareDouble(4)", "x", 0.0), 19.0,
                    "Multiple allowlisted calls should compose.");
                Program.AssertEqual(Math_3.Evaluate("ProbabilityAndStatistics.NormalCdf(0, 0, 1)", "x", 0.0), 0.5,
                    "An allowlisted probability function should still evaluate.");
            };
        }
    }
}
