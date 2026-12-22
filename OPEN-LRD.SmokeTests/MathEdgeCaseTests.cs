using System;
using System.Collections.Generic;
using OPEN_LRD.Skills;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    /// <summary>Numeric edge cases for the math skills: overflow, cancellation, and non-finite inputs.</summary>
    internal static class MathEdgeCaseTests
    {
        public static void RunAll()
        {
            Run("Math edge cases: exact combinations and permutation overflow", TestCombinatorics);
            Run("Math edge cases: statistics of huge values stay finite", TestStatistics);
            Run("Math edge cases: adaptive integration stops on non-finite estimates", TestAdaptiveIntegral);
        }

        private static void TestCombinatorics()
        {
            // The running product overflows long even though the final binomial fits.
            Assert(Math_1.CalculateCombinations(62, 31) == (long)DiscreteMath.Binomial(62, 31),
                "C(62, 31) is exact, not wrapped");
            AssertThrows<OverflowException>(() => Math_1.CalculatePermutations(21, 20),
                "21P20 exceeds the Int64 range");
            Assert(Math_1.CalculatePermutations(20, 20) == 2432902008176640000L, "20! fits Int64");
        }

        private static void TestStatistics()
        {
            var constant = new List<float> { 3f, 3f, 3f };
            Assert(Math_1.CalculateR2Score(constant, new List<float> { 3f, 3f, 3f }) == 1f,
                "perfect prediction on constant data scores 1");
            Assert(Math_1.CalculateR2Score(constant, new List<float> { 1f, 2f, 3f }) == 0f,
                "imperfect prediction on constant data scores 0");

            // Cubed deviations overflow float for 1e20-scale values; the double accumulator keeps them finite.
            float skewness = Math_1.CalculateSkewness(new List<float> { 1e20f, 1e20f, -1e20f });
            Assert(float.IsFinite(skewness), $"skewness of huge values stays finite, got {skewness}");
        }

        private static void TestAdaptiveIntegral()
        {
            double result = Math_3.AdaptiveIntegral(_ => double.NaN, 0.0, 1.0);
            Assert(double.IsNaN(result), "a non-finite integrand yields NaN, not a bogus value");
        }
    }
}
