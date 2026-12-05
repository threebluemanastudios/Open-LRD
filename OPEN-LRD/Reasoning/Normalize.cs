using System;
using System.Globalization;

namespace OPEN_LRD.Reasoning
{
    /// <summary>
    /// Numeric answer normalization with relative tolerance (decision 3). Shared by the corpus generator and the
    /// C9 <c>QualityGate</c> scorer so both accept the same answer forms: plain decimals, thousands separators,
    /// currency and percent signs, and <c>a/b</c> fractions.
    /// </summary>
    public static class Normalize
    {
        /// <summary>Relative tolerance used by <see cref="Matches"/>.</summary>
        public const double RelativeTolerance = 1e-6;

        /// <summary>Returns true when the text parses as a finite number or a valid fraction.</summary>
        /// <param name="s">Candidate text.</param>
        /// <returns>True when a value can be parsed.</returns>
        public static bool IsNumeric(string s) => TryValue(s, out _);

        /// <summary>Returns true when the candidate equals the reference within <see cref="RelativeTolerance"/>.</summary>
        /// <param name="candidate">Candidate answer text.</param>
        /// <param name="reference">Reference answer text.</param>
        /// <returns>True when both parse and are numerically close.</returns>
        public static bool Matches(string candidate, string reference)
        {
            if (!TryValue(reference, out double want)) return false;
            if (!TryValue(candidate, out double got)) return false;
            return Math.Abs(got - want) <= RelativeTolerance * Math.Max(1.0, Math.Abs(want));
        }

        /// <summary>Parses the supported numeric forms.</summary>
        /// <param name="raw">Raw answer text.</param>
        /// <param name="value">Parsed value when successful.</param>
        /// <returns>True when the text parses to a finite value.</returns>
        public static bool TryValue(string raw, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim().Replace(",", "").Replace("$", "").Replace("%", "").Trim();
            int slash = s.IndexOf('/');
            if (slash >= 0)
            {
                if (!double.TryParse(s[..slash], NumberStyles.Float, CultureInfo.InvariantCulture, out double num)) return false;
                if (!double.TryParse(s[(slash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out double den)) return false;
                if (den == 0) return false;
                value = num / den;
                return true;
            }
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        }
    }
}
