using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace OPEN_LRD.Reasoning
{
    /// <summary>
    /// Renders a versioned prompt template with named placeholders written as <c>{name}</c> (plan C7).
    /// Strict: every placeholder in the template must be supplied, and every supplied value must be used.
    /// Literal braces are written as <c>{{</c> and <c>}}</c>. Values are inserted verbatim and never re-scanned.
    /// </summary>
    public static class PromptTemplate
    {
        private static readonly Regex Token = new Regex(@"\{\{|\}\}|\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.CultureInvariant);

        /// <summary>Returns the placeholder names used by a template, in first-use order, without duplicates.</summary>
        public static IReadOnlyList<string> Placeholders(string template)
        {
            ArgumentNullException.ThrowIfNull(template);
            var names = new List<string>();
            foreach (Match m in Token.Matches(template))
            {
                if (!m.Success || !m.Groups[1].Success) continue;
                if (!names.Contains(m.Groups[1].Value)) names.Add(m.Groups[1].Value);
            }
            return names;
        }

        /// <summary>
        /// Renders the template, but first removes the whole "### HEADER" section of any placeholder whose value is empty.
        /// This keeps empty context (for example, no previous summary on the first RC turn) from appearing as a blank section.
        /// </summary>
        public static string RenderSkippingEmpty(string template, IReadOnlyDictionary<string, string> values)
        {
            ArgumentNullException.ThrowIfNull(template);
            ArgumentNullException.ThrowIfNull(values);
            string text = template;
            var kept = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> kv in values)
            {
                if (kv.Value.Length == 0)
                {
                    var section = new Regex(@"(?m)^### [^\r\n]*\r?\n\{" + Regex.Escape(kv.Key) + @"\}\r?\n(\r?\n)?");
                    if (section.IsMatch(text))
                    {
                        text = section.Replace(text, string.Empty, 1);
                        continue;
                    }
                }
                kept[kv.Key] = kv.Value;
            }
            return Render(text, kept);
        }

        /// <summary>Renders the template with the given values.</summary>
        /// <param name="template">Template text.</param>
        /// <param name="values">Placeholder values.</param>
        /// <exception cref="ArgumentException">A placeholder has no value, or a value has no placeholder.</exception>
        public static string Render(string template, IReadOnlyDictionary<string, string> values)
        {
            ArgumentNullException.ThrowIfNull(template);
            ArgumentNullException.ThrowIfNull(values);
            var used = new HashSet<string>(StringComparer.Ordinal);
            var sb = new StringBuilder(template.Length);
            int pos = 0;
            foreach (Match m in Token.Matches(template))
            {
                sb.Append(template, pos, m.Index - pos);
                pos = m.Index + m.Length;
                if (m.Value == "{{") { sb.Append('{'); continue; }
                if (m.Value == "}}") { sb.Append('}'); continue; }
                string name = m.Groups[1].Value;
                if (!values.TryGetValue(name, out string? value))
                    throw new ArgumentException($"Template placeholder '{{{name}}}' has no value.", nameof(values));
                used.Add(name);
                sb.Append(value);
            }
            sb.Append(template, pos, template.Length - pos);
            foreach (string key in values.Keys)
            {
                if (!used.Contains(key)) throw new ArgumentException($"Value '{key}' is not used by the template.", nameof(values));
            }
            return sb.ToString();
        }
    }
}
