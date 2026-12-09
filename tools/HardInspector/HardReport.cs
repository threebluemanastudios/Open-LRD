using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HardInspector
{
    /// <summary>Deterministic markdown report for one scan (HardInspector H12, H13).</summary>
    public sealed class HardReport
    {
        /// <summary>File name without directory.</summary>
        public string FileName { get; init; } = "";

        /// <summary>Detected format label.</summary>
        public string Format { get; set; } = "";

        /// <summary>File size in bytes.</summary>
        public long FileBytes { get; init; }

        /// <summary>SHA-256 of the whole file, lowercase hex.</summary>
        public string Sha256 { get; init; } = "";

        /// <summary>True when the deep scan ran.</summary>
        public bool Deep { get; init; }

        /// <summary>Findings in discovery order.</summary>
        public List<Finding> Findings { get; } = new List<Finding>();

        /// <summary>True when any finding is at or above the given severity.</summary>
        /// <param name="minimum">Minimum severity.</param>
        public bool HasAtLeast(Severity minimum) => Findings.Any(f => f.Severity >= minimum);

        /// <summary>Renders the report as deterministic markdown.</summary>
        public string ToMarkdown()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"### {FileName}");
            sb.AppendLine();
            sb.AppendLine("| Item | Value |");
            sb.AppendLine("|---|---|");
            sb.AppendLine($"| Format | {Format} |");
            sb.AppendLine($"| File size | {FileBytes.ToString("N0", CultureInfo.InvariantCulture)} bytes |");
            sb.AppendLine($"| SHA-256 | `{Sha256}` |");
            sb.AppendLine($"| Scan | {(Deep ? "deep" : "header only")} |");
            sb.AppendLine();
            sb.AppendLine("**Summary**");
            sb.AppendLine();
            sb.AppendLine("| Severity | Count |");
            sb.AppendLine("|---|---|");
            foreach (Severity s in Enum.GetValues<Severity>())
                sb.AppendLine($"| {s} | {Findings.Count(f => f.Severity == s)} |");
            sb.AppendLine();
            sb.AppendLine("| Check | Count |");
            sb.AppendLine("|---|---|");
            foreach (var group in Findings.GroupBy(f => f.Check, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
                sb.AppendLine($"| {Escape(group.Key)} | {group.Count()} |");
            sb.AppendLine();

            sb.AppendLine("**Findings**");
            sb.AppendLine();
            sb.AppendLine("| Severity | Check | Target | Value | Threshold | Message |");
            sb.AppendLine("|---|---|---|---|---|---|");
            foreach (Finding f in Findings
                .OrderByDescending(f => f.Severity)
                .ThenBy(f => f.Check, StringComparer.Ordinal)
                .ThenBy(f => f.Target, StringComparer.Ordinal)
                .ThenBy(f => f.Message, StringComparer.Ordinal))
            {
                sb.AppendLine($"| {f.Severity} | {Escape(f.Check)} | {Escape(f.Target)} | {Escape(f.Value)} | {Escape(f.Threshold)} | {Escape(f.Message)} |");
            }
            sb.AppendLine();
            return sb.ToString();
        }

        private static string Escape(string s) => s.Replace("|", "\\|").Replace("\n", " ").Replace("\r", " ");
    }
}
