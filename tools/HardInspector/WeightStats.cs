using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OPEN_LRD.ModelFormats;
using OPEN_LRD.ModelFormats.Architecture;
using OPEN_LRD.ModelFormats.Gguf;

namespace HardInspector
{
    /// <summary>Per-tensor feature summary used by the cross-layer pass.</summary>
    public sealed class TensorStats
    {
        /// <summary>Tensor name.</summary>
        public string Name { get; init; } = "";
        /// <summary>Canonical tensor role.</summary>
        public string Role { get; init; } = TensorRole.Unknown;
        /// <summary>Layer index, or -1 for non-layer tensors.</summary>
        public int Layer { get; init; } = -1;
        /// <summary>Root-mean-square of sampled values.</summary>
        public double Rms { get; init; }
        /// <summary>Mean of sampled values.</summary>
        public double Mean { get; init; }
        /// <summary>Number of sampled values.</summary>
        public long SampleCount { get; init; }
    }

    /// <summary>
    /// Weight-space statistics: moments, NaN/Inf, dead rows, row-norm outliers, and quant-scale outliers
    /// (HardInspector H5, H6, H10). Reads are streamed and bounded by <c>maxTensorBytes</c>.
    /// </summary>
    public static class WeightStats
    {
        /// <summary>Scans every supported GGUF tensor and appends findings to the report.</summary>
        /// <param name="path">GGUF path.</param>
        /// <param name="header">Parsed header.</param>
        /// <param name="descriptor">Architecture descriptor.</param>
        /// <param name="classifier">Threshold classifier.</param>
        /// <param name="maxTensorBytes">Maximum bytes sampled per tensor; 0 means all.</param>
        /// <param name="report">Report to append findings to.</param>
        public static List<TensorStats> Scan(string path, GgufHeader header, ModelDescriptor descriptor,
            AnomalyClassifier classifier, long maxTensorBytes, HardReport report)
        {
            var results = new List<TensorStats>();
            using GgufTensorReader reader = GgufTensorReader.Open(path, header);
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            foreach (GgufTensor tensor in header.Tensors)
            {
                if (tensor.Bytes is null)
                {
                    report.Findings.Add(new Finding
                    {
                        Severity = Severity.Info, Check = "tensor-type", Target = tensor.Name,
                        Value = tensor.GgmlType.ToString(CultureInfo.InvariantCulture), Threshold = "supported",
                        Message = "Tensor type is descriptor-only; float statistics were skipped.",
                    });
                    continue;
                }
                long rowElements = GgufTensorReader.RowElements(tensor);
                long rowCount = GgufTensorReader.RowCount(tensor);
                if (rowElements <= 0 || rowCount <= 0 || rowElements > 10_000_000)
                {
                    report.Findings.Add(new Finding
                    {
                        Severity = Severity.Info, Check = "tensor-shape", Target = tensor.Name,
                        Value = $"{rowElements}x{rowCount}", Threshold = "<= 10000000 per row",
                        Message = "Tensor shape is too large to sample safely; statistics were skipped.",
                    });
                    continue;
                }

                int blockBytes = GgmlType.BytesPerBlock(tensor.GgmlType);
                long bytesPerRow = rowElements / GgmlType.ElementsPerBlock(tensor.GgmlType) * blockBytes;
                long budgetRows = maxTensorBytes <= 0 ? rowCount : Math.Max(1, maxTensorBytes / Math.Max(1, bytesPerRow));
                int sampleRows = (int)Math.Min(rowCount, budgetRows);
                int stride = sampleRows == 0 ? 1 : (int)Math.Max(1, rowCount / sampleRows);

                float[] row = new float[rowElements];
                double sum = 0, sumSq = 0, min = double.PositiveInfinity, max = double.NegativeInfinity;
                long count = 0, nonFinite = 0, deadRows = 0;
                var rowNorms = new List<double>(sampleRows);
                for (long r = 0; r < rowCount; r += stride)
                {
                    reader.ReadRow(tensor, checked((int)r), row);
                    double rowSq = 0;
                    bool allZero = true;
                    for (int i = 0; i < row.Length; i++)
                    {
                        float v = row[i];
                        if (float.IsNaN(v) || float.IsInfinity(v)) { nonFinite++; continue; }
                        if (v != 0f) allZero = false;
                        sum += v;
                        sumSq += (double)v * v;
                        if (v < min) min = v;
                        if (v > max) max = v;
                        rowSq += (double)v * v;
                        count++;
                    }
                    rowNorms.Add(Math.Sqrt(rowSq));
                    if (allZero) deadRows++;
                }

                string target = tensor.Name;
                if (nonFinite > 0)
                {
                    report.Findings.Add(new Finding
                    {
                        Severity = Severity.Suspect, Check = "non-finite", Target = target,
                        Value = nonFinite.ToString(CultureInfo.InvariantCulture), Threshold = "0",
                        Message = "Tensor contains NaN or Infinity values.",
                    });
                }

                double rms = count > 0 ? Math.Sqrt(sumSq / count) : 0;
                double mean = count > 0 ? sum / count : 0;
                if (deadRows > 0)
                {
                    report.Findings.Add(new Finding
                    {
                        Severity = Severity.Warn, Check = "dead-row", Target = target,
                        Value = deadRows.ToString(CultureInfo.InvariantCulture), Threshold = "0",
                        Message = "Tensor has all-zero rows.",
                    });
                }

                if (rowNorms.Count >= 8)
                {
                    AnomalyClassifier.MedianAndMad(rowNorms.ToArray(), out double median, out double mad);
                    double worstZ = 0;
                    int worstRow = -1;
                    for (int i = 0; i < rowNorms.Count; i++)
                    {
                        double z = Math.Abs(AnomalyClassifier.RobustZ(rowNorms[i], median, mad));
                        if (z > worstZ) { worstZ = z; worstRow = i * stride; }
                    }
                    Severity? severity = classifier.Classify(worstZ);
                    if (severity is Severity s && s >= Severity.Warn)
                    {
                        report.Findings.Add(new Finding
                        {
                            Severity = s, Check = "row-norm-outlier", Target = $"{target} row {worstRow}",
                            Value = worstZ.ToString("F2", CultureInfo.InvariantCulture),
                            Threshold = $"z >= {classifier.WarnZ.ToString("F2", CultureInfo.InvariantCulture)}",
                            Message = "Row norm is a robust outlier within the tensor.",
                        });
                    }
                }

                ScanQuantScales(fs, header, tensor, rowCount, stride, classifier, report);

                results.Add(new TensorStats
                {
                    Name = tensor.Name,
                    Role = descriptor.TensorRoles.TryGetValue(tensor.Name, out string? role) ? role : TensorRole.Classify(tensor.Name),
                    Layer = TensorRole.LayerOf(tensor.Name) ?? -1,
                    Rms = rms,
                    Mean = mean,
                    SampleCount = count,
                });
            }
            return results;
        }

        private static void ScanQuantScales(FileStream fs, GgufHeader header, GgufTensor tensor, long rowCount,
            int stride, AnomalyClassifier classifier, HardReport report)
        {
            int scaleOffset = MainScaleOffset(tensor.GgmlType);
            int blockBytes = GgmlType.BytesPerBlock(tensor.GgmlType);
            int blockElements = GgmlType.ElementsPerBlock(tensor.GgmlType);
            if (scaleOffset < 0 || blockBytes <= 0 || blockElements <= 0) return;
            long rowElements = GgufTensorReader.RowElements(tensor);
            if (rowElements % blockElements != 0) return;

            long blocksPerRow = rowElements / blockElements;
            var scales = new List<double>();
            byte[] raw = new byte[blockBytes];
            for (long r = 0; r < rowCount; r += stride)
            {
                long rowOffset = header.DataStart + checked((long)tensor.Offset) + r * blocksPerRow * blockBytes;
                for (long b = 0; b < blocksPerRow; b++)
                {
                    fs.Position = rowOffset + b * blockBytes;
                    fs.ReadExactly(raw);
                    double d = ReadScale(tensor.GgmlType, raw, scaleOffset);
                    if (!double.IsNaN(d) && !double.IsInfinity(d)) scales.Add(d);
                }
            }
            if (scales.Count < 8) return;
            AnomalyClassifier.MedianAndMad(scales.ToArray(), out double median, out double mad);
            double worst = 0;
            foreach (double d in scales)
            {
                double z = Math.Abs(AnomalyClassifier.RobustZ(d, median, mad));
                if (z > worst) worst = z;
            }
            Severity? severity = classifier.Classify(worst);
            if (severity is Severity s && s >= Severity.Warn)
            {
                report.Findings.Add(new Finding
                {
                    Severity = s, Check = "quant-scale-outlier", Target = tensor.Name,
                    Value = worst.ToString("F2", CultureInfo.InvariantCulture),
                    Threshold = $"z >= {classifier.WarnZ.ToString("F2", CultureInfo.InvariantCulture)}",
                    Message = "Quantization block scale is a robust outlier within the tensor.",
                });
            }
        }

        private static int MainScaleOffset(uint type) => type switch
        {
            GgmlType.Q4_0 or GgmlType.Q4_1 or GgmlType.Q5_0 or GgmlType.Q5_1 or GgmlType.Q8_0 or GgmlType.Q8_1 => 0,
            GgmlType.Q2_K => 80,
            GgmlType.Q3_K => 108,
            GgmlType.Q4_K or GgmlType.Q5_K => 0,
            GgmlType.Q6_K => 208,
            GgmlType.Q8_K => 0,
            GgmlType.IQ2_XXS or GgmlType.IQ2_XS or GgmlType.IQ2_S or GgmlType.IQ3_XXS or GgmlType.IQ3_S or
                GgmlType.IQ1_S or GgmlType.IQ4_NL or GgmlType.IQ4_XS or GgmlType.MXFP4 => 0,
            GgmlType.TQ1_0 => 52,
            GgmlType.TQ2_0 => 64,
            // IQ1_M carries its scale coded across four u16 words and NVFP4 has per-sub-block scales;
            // neither has a single main-scale offset, so quant-scale scanning skips them.
            _ => -1,
        };

        private static double ReadScale(uint type, byte[] raw, int offset) => type switch
        {
            GgmlType.Q8_K => BitConverter.Int32BitsToSingle(BitConverter.ToInt32(raw, offset)),
            GgmlType.MXFP4 => GgmlBlockDecoder.E8M0HalfToFloat(raw[offset]),
            _ => GgmlBlockDecoder.HalfToFloat(BitConverter.ToUInt16(raw, offset)),
        };
    }
}
