using System;

namespace HardInspector
{
    /// <summary>Deterministic robust-z thresholding (HardInspector H7).</summary>
    public sealed class AnomalyClassifier
    {
        /// <summary>Creates a classifier with a sensitivity in [0, 1].</summary>
        /// <param name="sensitivity">Higher values produce lower thresholds.</param>
        public AnomalyClassifier(double sensitivity)
        {
            Sensitivity = Math.Clamp(sensitivity, 0.0, 1.0);
            SuspectZ = 8.0 - 6.0 * Sensitivity;
            WarnZ = SuspectZ / 2.0;
        }

        /// <summary>Clamped sensitivity.</summary>
        public double Sensitivity { get; }

        /// <summary>Robust-z threshold for a suspect finding.</summary>
        public double SuspectZ { get; }

        /// <summary>Robust-z threshold for a warning.</summary>
        public double WarnZ { get; }

        /// <summary>Computes robust z = (x - median) / (1.4826 * MAD), or 0 when the MAD is zero.</summary>
        /// <param name="value">Observed value.</param>
        /// <param name="median">Median of the sample.</param>
        /// <param name="mad">Median absolute deviation of the sample.</param>
        public static double RobustZ(double value, double median, double mad)
        {
            if (!(mad > 1e-12) || double.IsNaN(mad) || double.IsInfinity(mad)) return 0.0;
            double z = (value - median) / (1.4826 * mad);
            return double.IsNaN(z) || double.IsInfinity(z) ? 0.0 : z;
        }

        /// <summary>Returns the severity for an absolute robust z, or null when below the warning threshold.</summary>
        /// <param name="absoluteZ">Absolute robust z.</param>
        public Severity? Classify(double absoluteZ)
        {
            if (double.IsNaN(absoluteZ) || absoluteZ <= WarnZ) return null;
            return absoluteZ >= SuspectZ ? Severity.Suspect : Severity.Warn;
        }

        /// <summary>Computes the median and MAD of a sample in place-sorted order.</summary>
        /// <param name="values">Sample values.</param>
        /// <param name="median">Sample median.</param>
        /// <param name="mad">Median absolute deviation.</param>
        public static void MedianAndMad(double[] values, out double median, out double mad)
        {
            if (values.Length == 0)
            {
                median = 0.0;
                mad = 0.0;
                return;
            }
            double[] sorted = (double[])values.Clone();
            Array.Sort(sorted);
            median = Median(sorted);
            double[] deviations = new double[sorted.Length];
            for (int i = 0; i < sorted.Length; i++) deviations[i] = Math.Abs(sorted[i] - median);
            Array.Sort(deviations);
            mad = Median(deviations);
        }

        private static double Median(double[] sorted)
        {
            int n = sorted.Length;
            return (n & 1) == 1 ? sorted[n / 2] : 0.5 * (sorted[n / 2 - 1] + sorted[n / 2]);
        }
    }
}
