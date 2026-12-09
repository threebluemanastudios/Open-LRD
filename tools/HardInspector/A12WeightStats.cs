using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OPEN_LRD.ModelFormats.A12;

namespace HardInspector
{
    /// <summary>Weight-space statistics for A12 int8 group-32 matrices and f32 vectors.</summary>
    public static class A12WeightStats
    {
        /// <summary>Scans A12 tensor payloads and appends findings to the report.</summary>
        /// <param name="path">A12 path.</param>
        /// <param name="header">Verified A12 header.</param>
        /// <param name="classifier">Threshold classifier.</param>
        /// <param name="maxTensorBytes">Maximum bytes sampled per tensor; 0 means all.</param>
        /// <param name="report">Report to append findings to.</param>
        public static void Scan(string path, A12Header header, AnomalyClassifier classifier, long maxTensorBytes, HardReport report)
        {
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            foreach (A12Tensor tensor in header.Tensors)
            {
                if (tensor.Kind == "int8") ScanInt8(fs, header, tensor, classifier, maxTensorBytes, report);
                else if (tensor.Kind == "f32") ScanF32(fs, header, tensor, classifier, maxTensorBytes, report);
            }
        }

        private static void ScanInt8(FileStream fs, A12Header header, A12Tensor tensor, AnomalyClassifier classifier,
            long maxTensorBytes, HardReport report)
        {
            int groups = tensor.Cols / header.GroupSize;
            long scaleStart = tensor.Offset + (long)tensor.Rows * tensor.Cols;
            long rowBytes = tensor.Cols;
            long budgetRows = maxTensorBytes <= 0 ? tensor.Rows : Math.Max(1, maxTensorBytes / Math.Max(1, rowBytes));
            int sampleRows = (int)Math.Min(tensor.Rows, budgetRows);
            int stride = Math.Max(1, tensor.Rows / Math.Max(1, sampleRows));

            byte[] weights = new byte[tensor.Cols];
            byte[] scaleBytes = new byte[groups * 4];
            var rowNorms = new List<double>(sampleRows);
            var allScales = new List<double>();
            double sum = 0, sumSq = 0, min = double.PositiveInfinity, max = double.NegativeInfinity;
            long count = 0, dead = 0;
            for (long r = 0; r < tensor.Rows; r += stride)
            {
                fs.Position = tensor.Offset + r * rowBytes;
                fs.ReadExactly(weights);
                fs.Position = scaleStart + r * (long)groups * 4;
                fs.ReadExactly(scaleBytes);
                double rowSq = 0;
                bool allZero = true;
                for (int g = 0; g < groups; g++)
                {
                    float scale = BitConverter.Int32BitsToSingle(BitConverter.ToInt32(scaleBytes, g * 4));
                    if (!float.IsNaN(scale) && !float.IsInfinity(scale)) allScales.Add(scale);
                    for (int i = 0; i < header.GroupSize; i++)
                    {
                        double v = (sbyte)weights[g * header.GroupSize + i] * (double)scale;
                        if (v != 0) allZero = false;
                        sum += v; sumSq += v * v;
                        if (v < min) min = v;
                        if (v > max) max = v;
                        rowSq += v * v;
                        count++;
                    }
                }
                rowNorms.Add(Math.Sqrt(rowSq));
                if (allZero) dead++;
            }

            if (dead > 0)
            {
                report.Findings.Add(new Finding
                {
                    Severity = Severity.Warn, Check = "dead-row", Target = tensor.Name,
                    Value = dead.ToString(CultureInfo.InvariantCulture), Threshold = "0",
                    Message = "Matrix has all-zero rows.",
                });
            }
            AddRowOutlier(tensor.Name, rowNorms, classifier, report);
            AddScaleOutlier(tensor.Name, allScales, classifier, report);
        }

        private static void ScanF32(FileStream fs, A12Header header, A12Tensor tensor, AnomalyClassifier classifier,
            long maxTensorBytes, HardReport report)
        {
            int count = tensor.Count;
            float[] values = new float[count];
            fs.Position = tensor.Offset;
            fs.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()));
            long nonFinite = 0;
            double sum = 0, sumSq = 0;
            foreach (float v in values)
            {
                if (float.IsNaN(v) || float.IsInfinity(v)) { nonFinite++; continue; }
                sum += v; sumSq += (double)v * v;
            }
            if (nonFinite > 0)
            {
                report.Findings.Add(new Finding
                {
                    Severity = Severity.Suspect, Check = "non-finite", Target = tensor.Name,
                    Value = nonFinite.ToString(CultureInfo.InvariantCulture), Threshold = "0",
                    Message = "Vector contains NaN or Infinity values.",
                });
            }
            _ = maxTensorBytes;
            _ = classifier;
        }

        private static void AddRowOutlier(string name, List<double> norms, AnomalyClassifier classifier, HardReport report)
        {
            if (norms.Count < 8) return;
            AnomalyClassifier.MedianAndMad(norms.ToArray(), out double median, out double mad);
            double worst = 0;
            foreach (double n in norms) worst = Math.Max(worst, Math.Abs(AnomalyClassifier.RobustZ(n, median, mad)));
            Severity? severity = classifier.Classify(worst);
            if (severity is Severity s && s >= Severity.Warn)
            {
                report.Findings.Add(new Finding
                {
                    Severity = s, Check = "row-norm-outlier", Target = name,
                    Value = worst.ToString("F2", CultureInfo.InvariantCulture),
                    Threshold = $"z >= {classifier.WarnZ.ToString("F2", CultureInfo.InvariantCulture)}",
                    Message = "Row norm is a robust outlier within the matrix.",
                });
            }
        }

        private static void AddScaleOutlier(string name, List<double> scales, AnomalyClassifier classifier, HardReport report)
        {
            if (scales.Count < 8) return;
            AnomalyClassifier.MedianAndMad(scales.ToArray(), out double median, out double mad);
            double worst = 0;
            foreach (double d in scales) worst = Math.Max(worst, Math.Abs(AnomalyClassifier.RobustZ(d, median, mad)));
            Severity? severity = classifier.Classify(worst);
            if (severity is Severity s && s >= Severity.Warn)
            {
                report.Findings.Add(new Finding
                {
                    Severity = s, Check = "quant-scale-outlier", Target = name,
                    Value = worst.ToString("F2", CultureInfo.InvariantCulture),
                    Threshold = $"z >= {classifier.WarnZ.ToString("F2", CultureInfo.InvariantCulture)}",
                    Message = "Quantization group scale is a robust outlier within the matrix.",
                });
            }
        }
    }
}
