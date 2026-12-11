using System;
using Complex = System.Numerics.Complex;

namespace OPEN_LRD.SmokeTests
{
    internal static class SmokeHarnessTests
    {
        internal static void RunAll()
        {
            Program.Run("Smoke assertion helpers handle failures and extreme magnitudes", AssertionHelpersHandleEdgeCases);
        }

        private static void AssertionHelpersHandleEdgeCases()
        {
            Program.AssertThrows<InvalidOperationException>(
                () => Program.AssertThrows<ArgumentException>(() => throw new InvalidOperationException("wrong"), "wrong type"),
                "AssertThrows should fail when the action throws the wrong exception type.");
            Program.AssertThrows<InvalidOperationException>(
                () => Program.AssertThrows<ArgumentException>(() => { }, "missing exception"),
                "AssertThrows should fail when the action does not throw.");

            Program.AssertEqual(1e300, 1e300 + 1e285, "relative tolerance at extreme magnitude", 1e-14);
            Program.AssertEqual(double.PositiveInfinity, double.PositiveInfinity, "matching positive infinities");
            Program.AssertEqual(double.NegativeInfinity, double.NegativeInfinity, "matching negative infinities");
            Program.AssertThrows<InvalidOperationException>(
                () => Program.AssertEqual(1e300, 1.01e300, "large relative mismatch", 1e-8),
                "AssertEqual should reject a relative mismatch at extreme magnitude.");
            Program.AssertThrows<InvalidOperationException>(
                () => Program.AssertEqual(double.NaN, double.NaN, "NaN comparison"),
                "AssertEqual should reject NaN values rather than treating them as equal.");

            Program.AssertThrows<InvalidOperationException>(
                () => Program.AssertMatrixEqual(
                    new double[,] { { 1.0, double.NaN } }, new double[,] { { 1.0, 0.0 } }, "matrix NaN entry"),
                "AssertMatrixEqual should reject NaN entries rather than treating them as within tolerance.");
            Program.AssertThrows<InvalidOperationException>(
                () => Program.AssertMatrixEqual(
                    new double[,] { { double.NaN } }, new double[,] { { double.NaN } }, "matrix NaN both sides"),
                "AssertMatrixEqual should reject NaN even when both sides contain it.");
            Program.AssertMatrixEqual(
                new double[,] { { double.PositiveInfinity } }, new double[,] { { double.PositiveInfinity } },
                "matching positive infinities in matrices");

            Program.AssertThrows<InvalidOperationException>(
                () => Program.AssertComplexEqual(new Complex(double.NaN, 0.0), Complex.Zero, "complex NaN real"),
                "AssertComplexEqual should reject NaN components rather than treating them as within tolerance.");
            Program.AssertThrows<InvalidOperationException>(
                () => Program.AssertComplexEqual(new Complex(0.0, double.NaN), new Complex(0.0, double.NaN), "complex NaN both sides"),
                "AssertComplexEqual should reject NaN even when both sides contain it.");
            Program.AssertThrows<InvalidOperationException>(
                () => Program.AssertComplexEqual(
                    new Complex(double.PositiveInfinity, 0.0), new Complex(0.0, 0.0), "complex infinity mismatch"),
                "AssertComplexEqual should reject mismatched infinities.");
            Program.AssertComplexEqual(
                new Complex(double.PositiveInfinity, 1.0), new Complex(double.PositiveInfinity, 1.0),
                "matching complex infinities");
        }
    }
}
