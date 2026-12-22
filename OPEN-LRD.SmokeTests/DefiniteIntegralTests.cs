using System;
using OPEN_LRD.Skills;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    /// <summary>Definite-integral edge cases: interior poles versus convergent endpoint singularities.</summary>
    internal static class DefiniteIntegralTests
    {
        public static void RunAll()
        {
            Run("Definite integral: interior pole is not reported as a finite value", TestInteriorPole);
            Run("Definite integral: steep but smooth integrand is not mistaken for a pole", TestSteepButSmooth);
            Run("Definite integral: pole-free integrands are unchanged", TestRegularIntegrals);
        }

        private static void TestInteriorPole()
        {
            // The antiderivative -1/x is finite at both endpoints, but the integrand diverges at 0.
            double result = Math_3.DefiniteIntegral("x^(-2)", "x", -1.0, 1.0);
            Assert(double.IsNaN(result), $"x^-2 over [-1, 1] must be indeterminate, got {result}");
        }

        private static void TestSteepButSmooth()
        {
            // x^50 has an antiderivative that is flat for most of [0, 1] and then rises sharply.
            // It is continuous, so it must not be classified as a pole.
            double result = Math_3.DefiniteIntegral("x^50", "x", 0.0, 1.0);
            Assert(!double.IsNaN(result), "a steep but smooth antiderivative must not be reported as a pole");
            AssertEqual(result, 1.0 / 51.0, "integral of x^50 over [0, 1]", 1e-9);
        }

        private static void TestRegularIntegrals()
        {
            AssertEqual(Math_3.DefiniteIntegral("x^2", "x", 0.0, 1.0), 1.0 / 3.0, "integral of x^2 over [0, 1]", 1e-12);
            AssertEqual(Math_3.DefiniteIntegral("sin(x)", "x", 0.0, Math.PI), 2.0, "integral of sin over [0, pi]", 1e-12);
            AssertEqual(Math_3.DefiniteIntegral("2*x + 1", "x", 0.0, 1.0), 2.0, "integral of 2x+1 over [0, 1]", 1e-12);
        }
    }
}
