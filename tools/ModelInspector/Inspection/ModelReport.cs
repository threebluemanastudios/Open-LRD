using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using OPEN_LRD.ModelFormats;

namespace ModelInspector.Inspection
{
    /// <summary>One shape check against the expected Phi-4-mini-reasoning configuration.</summary>
    public sealed class ShapeCheck
    {
        /// <summary>What is checked.</summary>
        public string Item { get; init; } = "";

        /// <summary>Expected value, as text.</summary>
        public string Expected { get; init; } = "";

        /// <summary>Value found in the file, or "missing".</summary>
        public string Found { get; init; } = "";

        /// <summary>True when Found equals Expected.</summary>
        public bool Matches { get; init; }
    }

    /// <summary>Everything the inspector reports about one model file.</summary>
    public sealed class ModelReport
    {
        /// <summary>File name (without directory).</summary>
        public string FileName { get; init; } = "";

        /// <summary>File size in bytes.</summary>
        public long FileBytes { get; init; }

        /// <summary>SHA-256 of the whole file, lowercase hex.</summary>
        public string Sha256 { get; init; } = "";

        /// <summary>"GGUF" or "safetensors".</summary>
        public string Format { get; init; } = "";

        /// <summary>GGUF version, or null for safetensors.</summary>
        public uint? Version { get; init; }

        /// <summary>Header bytes, or null when not applicable.</summary>
        public long? HeaderBytes { get; init; }

        /// <summary>Scalar metadata in file order (GGUF), or string metadata (safetensors). Arrays are shown as counts.</summary>
        public List<KeyValuePair<string, string>> Metadata { get; } = new List<KeyValuePair<string, string>>();

        /// <summary>Tensor descriptors in file order.</summary>
        public List<TensorInfo> Tensors { get; } = new List<TensorInfo>();

        /// <summary>Tokenizer summary (vocabulary, merges, special IDs). Empty when the file has no tokenizer.</summary>
        public List<KeyValuePair<string, string>> Tokenizer { get; } = new List<KeyValuePair<string, string>>();

        /// <summary>Shape checks against the expected configuration. Empty for non-GGUF or unknown architectures.</summary>
        public List<ShapeCheck> Checks { get; } = new List<ShapeCheck>();

        /// <summary>Total parameter count over all tensors with known shapes.</summary>
        public ulong TotalElements => Tensors.Aggregate(0UL, (a, t) => a + t.Elements);

        /// <summary>Total bytes over tensors with known sizes.</summary>
        public ulong TotalKnownBytes => Tensors.Where(t => t.Bytes is not null).Aggregate(0UL, (a, t) => a + t.Bytes!.Value);

        /// <summary>Number of tensors whose type size is unknown to the inspector.</summary>
        public int UnknownTypeCount => Tensors.Count(t => t.Bytes is null);

        /// <summary>Renders the report as Markdown. The output is deterministic for a given file.</summary>
        public string ToMarkdown()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"### {FileName}");
            sb.AppendLine();
            sb.AppendLine("| Item | Value |");
            sb.AppendLine("|---|---|");
            sb.AppendLine($"| Format | {Format}{(Version is null ? "" : " v" + Version)} |");
            sb.AppendLine($"| File size | {FileBytes.ToString("N0", CultureInfo.InvariantCulture)} bytes |");
            sb.AppendLine($"| SHA-256 | `{Sha256}` |");
            if (HeaderBytes is not null) sb.AppendLine($"| Header size | {HeaderBytes} bytes |");
            sb.AppendLine($"| Tensors | {Tensors.Count} |");
            sb.AppendLine($"| Parameters (known shapes) | {TotalElements.ToString("N0", CultureInfo.InvariantCulture)} |");
            sb.AppendLine($"| Tensor bytes (known types) | {TotalKnownBytes.ToString("N0", CultureInfo.InvariantCulture)} |");
            if (UnknownTypeCount > 0) sb.AppendLine($"| Tensors with unknown type size | {UnknownTypeCount} |");
            sb.AppendLine();

            if (Metadata.Count > 0)
            {
                sb.AppendLine("**Metadata**");
                sb.AppendLine();
                sb.AppendLine("| Key | Value |");
                sb.AppendLine("|---|---|");
                foreach (var kv in Metadata) sb.AppendLine($"| `{Escape(kv.Key)}` | {Escape(kv.Value)} |");
                sb.AppendLine();
            }

            if (Tokenizer.Count > 0)
            {
                sb.AppendLine("**Tokenizer**");
                sb.AppendLine();
                sb.AppendLine("| Item | Value |");
                sb.AppendLine("|---|---|");
                foreach (var kv in Tokenizer) sb.AppendLine($"| {Escape(kv.Key)} | {Escape(kv.Value)} |");
                sb.AppendLine();
            }

            if (Checks.Count > 0)
            {
                sb.AppendLine("**Shape checks (Phi-4-mini-reasoning, D1 and D13)**");
                sb.AppendLine();
                sb.AppendLine("| Item | Expected | Found | Result |");
                sb.AppendLine("|---|---|---|---|");
                foreach (ShapeCheck c in Checks)
                    sb.AppendLine($"| {Escape(c.Item)} | {Escape(c.Expected)} | {Escape(c.Found)} | {(c.Matches ? "match" : "MISMATCH")} |");
                sb.AppendLine();
            }

            var histogram = Tensors.GroupBy(t => t.Type).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal);
            sb.AppendLine("**Tensor types**");
            sb.AppendLine();
            sb.AppendLine("| Type | Count | Bytes |");
            sb.AppendLine("|---|---|---|");
            foreach (var g in histogram)
            {
                ulong bytes = g.Where(t => t.Bytes is not null).Aggregate(0UL, (a, t) => a + t.Bytes!.Value);
                sb.AppendLine($"| {Escape(g.Key)} | {g.Count()} | {bytes.ToString("N0", CultureInfo.InvariantCulture)} |");
            }
            sb.AppendLine();

            sb.AppendLine("**Tensors**");
            sb.AppendLine();
            sb.AppendLine(Format == "GGUF"
                ? "Shape is in GGUF order (innermost dimension first)."
                : "Shape is in safetensors order (outermost dimension first).");
            sb.AppendLine();
            sb.AppendLine("| Name | Type | Shape | Bytes |");
            sb.AppendLine("|---|---|---|---|");
            foreach (TensorInfo t in Tensors)
            {
                string shape = "[" + string.Join(", ", t.Shape.Select(d => d.ToString(CultureInfo.InvariantCulture))) + "]";
                string bytes = t.Bytes is null ? "unknown" : t.Bytes.Value.ToString("N0", CultureInfo.InvariantCulture);
                sb.AppendLine($"| `{Escape(t.Name)}` | {Escape(t.Type)} | {shape} | {bytes} |");
            }
            sb.AppendLine();
            return sb.ToString();
        }

        private static string Escape(string s) => s.Replace("|", "\\|").Replace("\n", " ").Replace("\r", " ");
    }
}
