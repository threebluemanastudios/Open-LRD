using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OPEN_LRD.ModelFormats;
using OPEN_LRD.ModelFormats.Architecture;
using OPEN_LRD.ModelFormats.Safetensors;

namespace HardInspector
{
    /// <summary>
    /// Weight-space statistics for safetensors tensors: moments, NaN/Inf, dead rows, and row-norm outliers
    /// (HardInspector H5, H6, H10). Reads are streamed and bounded by <c>maxTensorBytes</c>.
    /// </summary>
    public static class SafetensorsWeightStats
    {
        private static readonly Dictionary<string, int> DtypeBytes = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["F64"] = 8, ["I64"] = 8, ["U64"] = 8,
            ["F32"] = 4, ["I32"] = 4, ["U32"] = 4,
            ["F16"] = 2, ["BF16"] = 2, ["I16"] = 2, ["U16"] = 2,
            ["I8"] = 1, ["U8"] = 1, ["BOOL"] = 1, ["F8_E4M3"] = 1, ["F8_E5M2"] = 1,
        };

        /// <summary>Scans every supported safetensors tensor and appends findings to the report.</summary>
        /// <param name="path">safetensors path.</param>
        /// <param name="header">Parsed header.</param>
        /// <param name="classifier">Threshold classifier.</param>
        /// <param name="maxTensorBytes">Maximum bytes sampled per tensor; 0 means all.</param>
        /// <param name="report">Report to append findings to.</param>
        public static List<TensorStats> Scan(string path, SafetensorsHeader header, AnomalyClassifier classifier,
            long maxTensorBytes, HardReport report)
        {
            var results = new List<TensorStats>();
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            foreach (TensorInfo tensor in header.Tensors)
            {
                if (!DtypeBytes.TryGetValue(tensor.Type, out int dtypeBytes))
                {
                    report.Findings.Add(new Finding
                    {
                        Severity = Severity.Info, Check = "tensor-type", Target = tensor.Name,
                        Value = tensor.Type, Threshold = "supported",
                        Message = "Tensor dtype is descriptor-only; float statistics were skipped.",
                    });
                    continue;
                }
                if (!TryGetRows(tensor, out long rowElements, out long rowCount))
                {
                    report.Findings.Add(new Finding
                    {
                        Severity = Severity.Info, Check = "tensor-shape", Target = tensor.Name,
                        Value = string.Join('x', tensor.Shape), Threshold = "non-empty",
                        Message = "Tensor shape is empty or too large to sample safely; statistics were skipped.",
                    });
                    continue;
                }
                if (rowElements > 10_000_000)
                {
                    report.Findings.Add(new Finding
                    {
                        Severity = Severity.Info, Check = "tensor-shape", Target = tensor.Name,
                        Value = $"{rowElements}x{rowCount}", Threshold = "<= 10000000 per row",
                        Message = "Tensor row is too large to sample safely; statistics were skipped.",
                    });
                    continue;
                }

                long rowBytes = checked(rowElements * dtypeBytes);
                long budgetRows = maxTensorBytes <= 0 ? rowCount : Math.Max(1, maxTensorBytes / Math.Max(1, rowBytes));
                int sampleRows = (int)Math.Min(rowCount, Math.Min(budgetRows, int.MaxValue));
                int stride = sampleRows == 0 ? 1 : (int)Math.Max(1, rowCount / sampleRows);

                byte[] raw = new byte[rowBytes];
                double[] row = new double[rowElements];
                double sum = 0, sumSq = 0, min = double.PositiveInfinity, max = double.NegativeInfinity;
                long count = 0, nonFinite = 0, deadRows = 0;
                var rowNorms = new List<double>(sampleRows);
                for (long r = 0; r < rowCount; r += stride)
                {
                    fs.Position = checked(header.DataStart + (long)tensor.DataOffset + r * rowBytes);
                    fs.ReadExactly(raw);
                    Decode(tensor.Type, raw, row);
                    double rowSq = 0;
                    bool allZero = true;
                    for (int i = 0; i < row.Length; i++)
                    {
                        double v = row[i];
                        if (double.IsNaN(v) || double.IsInfinity(v)) { nonFinite++; continue; }
                        if (v != 0) allZero = false;
                        sum += v;
                        sumSq += v * v;
                        if (v < min) min = v;
                        if (v > max) max = v;
                        rowSq += v * v;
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

                AddRowOutlier(target, rowNorms, stride, classifier, report);

                results.Add(new TensorStats
                {
                    Name = tensor.Name,
                    Role = TensorRole.Classify(tensor.Name),
                    Layer = TensorRole.LayerOf(tensor.Name) ?? -1,
                    Rms = rms,
                    Mean = mean,
                    SampleCount = count,
                });
            }
            return results;
        }

        private static bool TryGetRows(TensorInfo tensor, out long rowElements, out long rowCount)
        {
            rowElements = 0;
            rowCount = 0;
            if (tensor.Shape.Length == 0)
            {
                rowElements = 1;
                rowCount = 1;
                return true;
            }
            if (tensor.Shape[^1] == 0) return false;
            if (tensor.Shape[^1] > long.MaxValue) return false;
            rowElements = (long)tensor.Shape[^1];
            ulong rows = 1;
            for (int i = 0; i < tensor.Shape.Length - 1; i++)
            {
                if (tensor.Shape[i] != 0 && rows > ulong.MaxValue / tensor.Shape[i]) return false;
                rows *= tensor.Shape[i];
            }
            if (rows == 0 || rows > long.MaxValue) return false;
            rowCount = (long)rows;
            return true;
        }

        private static void AddRowOutlier(string name, List<double> norms, int stride, AnomalyClassifier classifier, HardReport report)
        {
            if (norms.Count < 8) return;
            AnomalyClassifier.MedianAndMad(norms.ToArray(), out double median, out double mad);
            double worstZ = 0;
            int worstRow = -1;
            for (int i = 0; i < norms.Count; i++)
            {
                double z = Math.Abs(AnomalyClassifier.RobustZ(norms[i], median, mad));
                if (z > worstZ) { worstZ = z; worstRow = i * stride; }
            }
            Severity? severity = classifier.Classify(worstZ);
            if (severity is Severity s && s >= Severity.Warn)
            {
                report.Findings.Add(new Finding
                {
                    Severity = s, Check = "row-norm-outlier", Target = $"{name} row {worstRow}",
                    Value = worstZ.ToString("F2", CultureInfo.InvariantCulture),
                    Threshold = $"z >= {classifier.WarnZ.ToString("F2", CultureInfo.InvariantCulture)}",
                    Message = "Row norm is a robust outlier within the tensor.",
                });
            }
        }

        private static void Decode(string dtype, ReadOnlySpan<byte> raw, double[] values)
        {
            switch (dtype)
            {
                case "F64":
                    for (int i = 0; i < values.Length; i++) values[i] = BitConverter.ToDouble(raw.Slice(i * 8, 8));
                    break;
                case "F32":
                    for (int i = 0; i < values.Length; i++) values[i] = BitConverter.ToSingle(raw.Slice(i * 4, 4));
                    break;
                case "F16":
                    for (int i = 0; i < values.Length; i++) values[i] = (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(raw.Slice(i * 2, 2)));
                    break;
                case "BF16":
                    for (int i = 0; i < values.Length; i++)
                        values[i] = BitConverter.Int32BitsToSingle(BitConverter.ToUInt16(raw.Slice(i * 2, 2)) << 16);
                    break;
                case "I64":
                    for (int i = 0; i < values.Length; i++) values[i] = BitConverter.ToInt64(raw.Slice(i * 8, 8));
                    break;
                case "U64":
                    for (int i = 0; i < values.Length; i++) values[i] = BitConverter.ToUInt64(raw.Slice(i * 8, 8));
                    break;
                case "I32":
                    for (int i = 0; i < values.Length; i++) values[i] = BitConverter.ToInt32(raw.Slice(i * 4, 4));
                    break;
                case "U32":
                    for (int i = 0; i < values.Length; i++) values[i] = BitConverter.ToUInt32(raw.Slice(i * 4, 4));
                    break;
                case "I16":
                    for (int i = 0; i < values.Length; i++) values[i] = BitConverter.ToInt16(raw.Slice(i * 2, 2));
                    break;
                case "U16":
                    for (int i = 0; i < values.Length; i++) values[i] = BitConverter.ToUInt16(raw.Slice(i * 2, 2));
                    break;
                case "I8":
                    for (int i = 0; i < values.Length; i++) values[i] = (sbyte)raw[i];
                    break;
                case "U8":
                case "BOOL":
                    for (int i = 0; i < values.Length; i++) values[i] = raw[i];
                    break;
                case "F8_E4M3":
                    for (int i = 0; i < values.Length; i++) values[i] = DecodeFloat8(raw[i], 4, 3, 7, e4m3: true);
                    break;
                case "F8_E5M2":
                    for (int i = 0; i < values.Length; i++) values[i] = DecodeFloat8(raw[i], 5, 2, 15, e4m3: false);
                    break;
                default:
                    throw new InvalidOperationException("Unsupported safetensors dtype passed the descriptor gate: " + dtype);
            }
        }

        private static double DecodeFloat8(byte bits, int exponentBits, int mantissaBits, int bias, bool e4m3)
        {
            int sign = (bits >> 7) & 1;
            int exponent = (bits >> mantissaBits) & ((1 << exponentBits) - 1);
            int mantissa = bits & ((1 << mantissaBits) - 1);
            int maxExponent = (1 << exponentBits) - 1;
            int maxMantissa = (1 << mantissaBits) - 1;
            double signFactor = sign == 0 ? 1.0 : -1.0;

            if (e4m3)
            {
                if (exponent == maxExponent && mantissa == maxMantissa) return double.NaN;
            }
            else if (exponent == maxExponent)
            {
                return mantissa == 0 ? signFactor * double.PositiveInfinity : double.NaN;
            }

            if (exponent == 0)
            {
                if (mantissa == 0) return signFactor * 0.0;
                return signFactor * Math.ScaleB(mantissa / Math.Pow(2, mantissaBits), 1 - bias);
            }
            return signFactor * Math.ScaleB(1.0 + mantissa / Math.Pow(2, mantissaBits), exponent - bias);
        }
    }
}
