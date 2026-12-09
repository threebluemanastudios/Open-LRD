using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OPEN_LRD.ModelFormats.Architecture;

namespace HardInspector
{
    /// <summary>Cross-layer drift checks over per-tensor feature vectors (HardInspector H5, H6).</summary>
    public static class CrossLayer
    {
        /// <summary>Compares the RMS of each tensor role across layers and reports outlier layers.</summary>
        /// <param name="stats">Per-tensor statistics from <see cref="WeightStats.Scan"/>.</param>
        /// <param name="classifier">Threshold classifier.</param>
        /// <param name="report">Report to append findings to.</param>
        public static void Scan(IReadOnlyList<TensorStats> stats, AnomalyClassifier classifier, HardReport report)
        {
            var groups = stats
                .Where(s => s.Layer >= 0 && s.Role != TensorRole.Unknown && s.Rms > 0)
                .GroupBy(s => s.Role, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal);
            foreach (var group in groups)
            {
                var ordered = group.OrderBy(s => s.Layer).ToList();
                if (ordered.Count < 3) continue;
                double[] rms = ordered.Select(s => s.Rms).ToArray();
                AnomalyClassifier.MedianAndMad(rms, out double median, out double mad);
                if (!(mad > 0)) continue;
                foreach (TensorStats s in ordered)
                {
                    double z = AnomalyClassifier.RobustZ(s.Rms, median, mad);
                    Severity? severity = classifier.Classify(Math.Abs(z));
                    if (severity is Severity sev && sev >= Severity.Warn)
                    {
                        report.Findings.Add(new Finding
                        {
                            Severity = sev, Check = "cross-layer-drift", Target = s.Name,
                            Value = $"layer {s.Layer} rms {s.Rms.ToString("G6", CultureInfo.InvariantCulture)} z {z.ToString("F2", CultureInfo.InvariantCulture)}",
                            Threshold = $"|z| >= {classifier.WarnZ.ToString("F2", CultureInfo.InvariantCulture)}",
                            Message = $"Tensor RMS differs from the {group.Key} layer baseline.",
                        });
                    }
                }
            }
        }
    }
}
