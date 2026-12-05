using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using OPEN_LRD.Reasoning;

namespace QualityGate
{
    internal sealed class C9Score
    {
        public string Extracted { get; set; } = "";
        public bool Correct { get; set; }
        public double TokenF1 { get; set; }
        public string ExpectedNormalized { get; set; } = "";
        public string CandidateNormalized { get; set; } = "";
    }

    internal static class C9Scoring
    {
        private static readonly Regex NumberPattern = new Regex(@"[-+]?\d[\d,]*(?:\.\d+)?(?:/\d+)?", RegexOptions.CultureInvariant);
        private static readonly Regex ChoicePattern = new Regex(@"(?<![A-Za-z])([A-Ea-e])(?![A-Za-z])", RegexOptions.CultureInvariant);
        private static readonly Regex Whitespace = new Regex(@"\s+", RegexOptions.CultureInvariant);

        public static string? Extract(string text, string answerType)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string? boxed = ExtractLastBoxed(text);
            if (boxed is not null) return boxed.Trim();
            return answerType switch
            {
                "number" => LastMatch(NumberPattern, text),
                "choice" => LastMatch(ChoicePattern, text),
                _ => LastNonEmptyLine(text),
            };
        }

        public static string? ExtractLastBoxed(string text)
        {
            const string marker = "\\boxed{";
            int search = text.Length;
            while (search > 0)
            {
                int start = text.LastIndexOf(marker, search - 1, StringComparison.Ordinal);
                if (start < 0) return null;
                int contentStart = start + marker.Length;
                int depth = 1;
                for (int index = contentStart; index < text.Length; index++)
                {
                    if (text[index] == '{') depth++;
                    else if (text[index] == '}' && --depth == 0)
                        return text.Substring(contentStart, index - contentStart);
                }
                search = start;
            }
            return null;
        }

        public static C9Score Score(string answerType, string expected, string? candidate)
        {
            string candidateText = candidate?.Trim() ?? "";
            var score = new C9Score
            {
                Extracted = candidateText,
                ExpectedNormalized = NormalizeForType(expected, answerType),
                CandidateNormalized = NormalizeForType(candidateText, answerType),
            };
            if (candidateText.Length == 0) return score;

            switch (answerType)
            {
                case "number":
                    score.Correct = Normalize.Matches(candidateText, expected);
                    break;
                case "choice":
                    score.Correct = string.Equals(
                        candidateText.Trim().TrimEnd('.').ToUpperInvariant(),
                        expected.Trim().TrimEnd('.').ToUpperInvariant(),
                        StringComparison.Ordinal);
                    break;
                case "span":
                case "text":
                    score.Correct = string.Equals(score.CandidateNormalized, score.ExpectedNormalized, StringComparison.Ordinal);
                    score.TokenF1 = TokenF1(score.ExpectedNormalized, score.CandidateNormalized);
                    break;
                default:
                    score.Correct = string.Equals(score.CandidateNormalized, score.ExpectedNormalized, StringComparison.Ordinal);
                    score.TokenF1 = TokenF1(score.ExpectedNormalized, score.CandidateNormalized);
                    break;
            }
            return score;
        }

        public static (double Low, double High) Wilson(int successes, int count)
        {
            if (count <= 0) return (0, 0);
            const double z = 1.959963984540054;
            double n = count;
            double p = successes / n;
            double denom = 1.0 + z * z / n;
            double center = (p + z * z / (2.0 * n)) / denom;
            double margin = z * Math.Sqrt(p * (1.0 - p) / n + z * z / (4.0 * n * n)) / denom;
            return (Math.Max(0, center - margin), Math.Min(1, center + margin));
        }

        // Exact two-sided McNemar p-value for discordant pairs b and c.
        public static double McNemarExact(int b, int c)
        {
            int n = b + c;
            if (n == 0) return 1.0;
            int k = Math.Min(b, c);
            double probability = Math.Pow(0.5, n);
            double tail = probability;
            for (int i = 0; i < k; i++)
            {
                probability *= (double)(n - i) / (i + 1);
                tail += probability;
            }
            return Math.Min(1.0, 2.0 * tail);
        }

        private static string NormalizeForType(string text, string answerType)
        {
            return answerType switch
            {
                "number" => NormalizeNumber(text),
                "choice" => text.Trim().TrimEnd('.').ToUpperInvariant(),
                "text" => NormalizeText(text, stripLatex: true),
                _ => NormalizeText(text, stripLatex: false),
            };
        }

        private static string NormalizeNumber(string text) =>
            text.Trim().Replace(",", "").Replace("$", "").Replace("%", "").Trim();

        private static string NormalizeText(string text, bool stripLatex)
        {
            string value = text.Replace("$", "").Replace("\\left", "").Replace("\\right", "");
            if (stripLatex) value = value.Replace("\\text", "").Replace("{", "").Replace("}", "");
            var builder = new StringBuilder(value.Length);
            bool space = false;
            foreach (char c in value)
            {
                if (char.IsLetterOrDigit(c))
                {
                    if (space && builder.Length > 0) builder.Append(' ');
                    builder.Append(char.ToLowerInvariant(c));
                    space = false;
                }
                else
                {
                    space = true;
                }
            }
            return Whitespace.Replace(builder.ToString(), " ").Trim();
        }

        private static double TokenF1(string expected, string candidate)
        {
            string[] a = expected.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] b = candidate.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (a.Length == 0 && b.Length == 0) return 1.0;
            if (a.Length == 0 || b.Length == 0) return 0.0;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string token in a) counts[token] = counts.GetValueOrDefault(token) + 1;
            int overlap = 0;
            foreach (string token in b)
            {
                if (counts.TryGetValue(token, out int remaining) && remaining > 0)
                {
                    overlap++;
                    counts[token] = remaining - 1;
                }
            }
            return 2.0 * overlap / (a.Length + b.Length);
        }

        private static string? LastMatch(Regex regex, string text)
        {
            Match? last = null;
            foreach (Match match in regex.Matches(text))
            {
                if (match.Groups[1].Success) last = match;
                else last = match;
            }
            return last?.Value;
        }

        private static string? LastNonEmptyLine(string text)
        {
            string[] lines = text.Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string line = lines[i].Trim();
                if (line.Length > 0) return line;
            }
            return null;
        }
    }
}
