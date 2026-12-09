using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OPEN_LRD.ModelFormats;
using OPEN_LRD.ModelFormats.A12;
using OPEN_LRD.ModelFormats.Gguf;

namespace HardInspector
{
    /// <summary>Non-weight region checks: padding, gaps, metadata, and tokenizer structure (HardInspector H4, H6).</summary>
    public static class RegionChecks
    {
        private const int MaxReported = 100;

        /// <summary>Checks GGUF padding/gaps and metadata/tokenizer structure.</summary>
        /// <param name="path">GGUF path.</param>
        /// <param name="header">Parsed header, preferably read with string arrays kept.</param>
        /// <param name="report">Report to append findings to.</param>
        public static void ScanGguf(string path, GgufHeader header, HardReport report)
        {
            ScanGaps(path, header, report);
            ScanTokenizer(header, report);
        }

        /// <summary>Checks A12 tokenizer structure after the trailer has been verified.</summary>
        /// <param name="header">Verified A12 header.</param>
        /// <param name="report">Report to append findings to.</param>
        public static void ScanA12(A12Header header, HardReport report)
        {
            if (header.GroupSize != A12HeaderReader.GroupSize)
            {
                report.Findings.Add(new Finding
                {
                    Severity = Severity.Suspect, Check = "a12-group-size", Target = "header",
                    Value = header.GroupSize.ToString(CultureInfo.InvariantCulture),
                    Threshold = A12HeaderReader.GroupSize.ToString(CultureInfo.InvariantCulture),
                    Message = "A12 quantization group size does not match the runtime.",
                });
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            int duplicates = 0, control = 0, empty = 0;
            foreach (string token in header.Tokens)
            {
                if (token.Length == 0) { empty++; continue; }
                if (!seen.Add(token)) duplicates++;
                if (token.Any(c => c < 0x20 && c != '\n' && c != '\r' && c != '\t')) control++;
            }
            AddTokenizerFindings(report, "A12", duplicates, control, empty, header.Tokens.Count);
        }

        private static void ScanGaps(string path, GgufHeader header, HardReport report)
        {
            var ordered = header.Tensors.Where(t => t.Bytes is not null).OrderBy(t => t.Offset).ToList();
            long fileLength = new FileInfo(path).Length;
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            long expected = 0;
            foreach (GgufTensor t in ordered)
            {
                long start = checked((long)t.Offset);
                if (start > expected) CheckGap(fs, header.DataStart + expected, start - expected, $"gap before {t.Name}", report);
                expected = Math.Max(expected, checked(start + (long)t.Bytes!.Value));
            }
            long dataEnd = header.DataStart + expected;
            if (dataEnd < fileLength) CheckGap(fs, dataEnd, fileLength - dataEnd, "trailing data", report);
        }

        private static void CheckGap(FileStream fs, long offset, long length, string target, HardReport report)
        {
            if (length <= 0) return;
            fs.Position = offset;
            byte[] buffer = new byte[1 << 16];
            long remaining = length, nonzero = 0;
            while (remaining > 0)
            {
                int n = fs.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (n <= 0) break;
                for (int i = 0; i < n; i++)
                {
                    if (buffer[i] != 0) nonzero++;
                }
                remaining -= n;
            }
            if (nonzero > 0)
            {
                report.Findings.Add(new Finding
                {
                    Severity = Severity.Warn, Check = "padding", Target = target,
                    Value = nonzero.ToString(CultureInfo.InvariantCulture),
                    Threshold = "0 non-zero bytes",
                    Message = "Non-zero bytes exist outside the tensor payloads.",
                });
            }
        }

        private static void ScanTokenizer(GgufHeader header, HardReport report)
        {
            if (!header.Metadata.TryGetValue("tokenizer.ggml.tokens", out GgufValue? tokens) || tokens.Elements is null) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int duplicates = 0, control = 0, empty = 0;
            var tokenList = new List<string>(tokens.Elements.Count);
            foreach (object? element in tokens.Elements)
            {
                if (element is not string token) continue;
                tokenList.Add(token);
                if (token.Length == 0) { empty++; continue; }
                if (!seen.Add(token)) duplicates++;
                if (token.Any(c => c < 0x20 && c != '\n' && c != '\r' && c != '\t')) control++;
            }
            AddTokenizerFindings(report, "GGUF", duplicates, control, empty, tokenList.Count);

            if (header.Metadata.TryGetValue("tokenizer.ggml.merges", out GgufValue? merges) && merges.Elements is not null)
            {
                int bad = 0, reported = 0;
                foreach (object? element in merges.Elements)
                {
                    if (element is not string merge) continue;
                    int sp = merge.IndexOf(' ');
                    if (sp <= 0 || sp != merge.LastIndexOf(' ') || sp == merge.Length - 1)
                    {
                        bad++;
                        if (reported++ < MaxReported)
                        {
                            report.Findings.Add(new Finding
                            {
                                Severity = Severity.Suspect, Check = "tokenizer-merge", Target = "merges",
                                Value = merge, Threshold = "two tokens separated by one space",
                                Message = "Merge entry is malformed.",
                            });
                        }
                        continue;
                    }
                    string left = merge.Substring(0, sp), right = merge.Substring(sp + 1);
                    if (!seen.Contains(left) || !seen.Contains(right))
                    {
                        bad++;
                        if (reported++ < MaxReported)
                        {
                            report.Findings.Add(new Finding
                            {
                                Severity = Severity.Warn, Check = "tokenizer-merge", Target = "merges",
                                Value = merge, Threshold = "left and right tokens must exist",
                                Message = "Merge references an unknown token.",
                            });
                        }
                    }
                }
                if (bad > reported)
                {
                    report.Findings.Add(new Finding
                    {
                        Severity = Severity.Warn, Check = "tokenizer-merge", Target = "merges",
                        Value = bad.ToString(CultureInfo.InvariantCulture), Threshold = "0",
                        Message = $"Additional malformed or unresolved merges were not listed ({bad - reported}).",
                    });
                }
            }
        }

        private static void AddTokenizerFindings(HardReport report, string format, int duplicates, int control, int empty, int count)
        {
            if (duplicates > 0)
            {
                report.Findings.Add(new Finding
                {
                    Severity = Severity.Suspect, Check = "tokenizer-duplicate", Target = format,
                    Value = duplicates.ToString(CultureInfo.InvariantCulture), Threshold = "0",
                    Message = "Duplicate token strings are present.",
                });
            }
            if (control > 0)
            {
                report.Findings.Add(new Finding
                {
                    Severity = Severity.Warn, Check = "tokenizer-control-char", Target = format,
                    Value = control.ToString(CultureInfo.InvariantCulture), Threshold = "0",
                    Message = "Token strings contain control characters.",
                });
            }
            if (empty > 0)
            {
                report.Findings.Add(new Finding
                {
                    Severity = Severity.Warn, Check = "tokenizer-empty", Target = format,
                    Value = empty.ToString(CultureInfo.InvariantCulture), Threshold = "0",
                    Message = "Empty token strings are present.",
                });
            }
            report.Findings.Add(new Finding
            {
                Severity = Severity.Info, Check = "tokenizer-summary", Target = format,
                Value = count.ToString(CultureInfo.InvariantCulture), Threshold = "n/a",
                Message = "Tokenizer vocabulary size.",
            });
        }
    }
}
