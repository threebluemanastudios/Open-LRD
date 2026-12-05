using System;
using OPEN_LRD.Reasoning;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class NormalizeTests
    {
        public static void RunAll()
        {
            Run("Normalize: accepted numeric forms match the generator selftest", AcceptedForms());
            Run("Normalize: non-numeric and out-of-tolerance forms are rejected", RejectedForms());
        }

        private static Action AcceptedForms()
        {
            return () =>
            {
                Assert(Normalize.Matches("1,234", "1234"), "thousands separator");
                Assert(Normalize.Matches("$12.50", "12.5"), "currency sign");
                Assert(Normalize.Matches("3/4", "0.75"), "fraction equals decimal");
                Assert(Normalize.Matches("50%", "50"), "percent sign");
                Assert(Normalize.Matches("2.0000001", "2"), "within relative tolerance");
                Assert(Normalize.IsNumeric("-4.5"), "negative decimal");
                Assert(Normalize.TryValue(" 7 ", out double seven) && seven == 7.0, "whitespace is trimmed");
            };
        }

        private static Action RejectedForms()
        {
            return () =>
            {
                Assert(!Normalize.Matches("2.01", "2"), "outside tolerance rejected");
                Assert(!Normalize.Matches("abc", "2"), "non-numeric rejected");
                Assert(!Normalize.Matches("1/0", "2"), "division by zero rejected");
                Assert(!Normalize.IsNumeric(""), "empty rejected");
                Assert(!Normalize.IsNumeric("NaN"), "NaN rejected");
                Assert(!Normalize.IsNumeric("Infinity"), "infinity rejected");
            };
        }
    }
}
