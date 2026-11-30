using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace OPEN_LRD.Reasoning.Tools
{
    /// <summary>A tool call found in model output.</summary>
    public sealed class ToolCall
    {
        /// <summary>Creates a call.</summary>
        public ToolCall(string name, IReadOnlyDictionary<string, JsonElement> args, int start, int end)
        {
            Name = name;
            Args = args;
            Start = start;
            End = end;
        }

        /// <summary>Registry key requested by the model.</summary>
        public string Name { get; }

        /// <summary>Named arguments as raw JSON values.</summary>
        public IReadOnlyDictionary<string, JsonElement> Args { get; }

        /// <summary>Start offset of the block in the text.</summary>
        public int Start { get; }

        /// <summary>End offset (exclusive) of the block in the text.</summary>
        public int End { get; }
    }

    /// <summary>
    /// Parser for the tool-call text protocol.
    /// Call:   <c>&lt;tool_call&gt;{"name":"SymbolicSkills.Differentiate","args":{"expr":"x^3","var":"x","order":1}}&lt;/tool_call&gt;</c>
    /// Result: <c>&lt;tool_result id="1"&gt;{"ok":true,"value":"3 * x ^ 2"}&lt;/tool_result&gt;</c> (fed back to the model)
    /// Blocks are complete only when the closing tag is present. Nested or unterminated blocks are errors.
    /// </summary>
    public static class ToolCallProtocol
    {
        /// <summary>Opening tag of a call block.</summary>
        public const string OpenTag = "<tool_call>";

        /// <summary>Closing tag of a call block.</summary>
        public const string CloseTag = "</tool_call>";

        /// <summary>Largest call block accepted, in characters.</summary>
        public const int MaximumBlockLength = 8_192;

        /// <summary>Finds the complete call blocks in text, in order.</summary>
        /// <param name="text">Model output.</param>
        /// <returns>The parsed calls. Malformed blocks throw <see cref="FormatException"/>.</returns>
        public static IReadOnlyList<ToolCall> Find(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            var calls = new List<ToolCall>();
            int pos = 0;
            while (true)
            {
                int open = text.IndexOf(OpenTag, pos, StringComparison.Ordinal);
                if (open < 0) break;
                int bodyStart = open + OpenTag.Length;
                int close = text.IndexOf(CloseTag, bodyStart, StringComparison.Ordinal);
                if (close < 0)
                {
                    // An unterminated block is only an error once it cannot still complete.
                    if (text.Length - open > MaximumBlockLength) throw new FormatException("Tool call block is unterminated or too long.");
                    break;
                }
                int blockLength = close - bodyStart;
                if (blockLength > MaximumBlockLength) throw new FormatException("Tool call block exceeds the length limit.");
                if (text.IndexOf(OpenTag, bodyStart, close - bodyStart, StringComparison.Ordinal) >= 0)
                    throw new FormatException("Tool call blocks cannot be nested.");
                calls.Add(ParseBody(text.Substring(bodyStart, blockLength), open, close + CloseTag.Length));
                pos = close + CloseTag.Length;
            }
            return calls;
        }

        /// <summary>Builds a result block for the model.</summary>
        /// <param name="id">Call number within the run.</param>
        /// <param name="ok">True when the call succeeded.</param>
        /// <param name="payload">Result text, or an error message.</param>
        /// <param name="maxChars">Largest payload kept; longer payloads are cut and marked.</param>
        public static string FormatResult(int id, bool ok, string payload, int maxChars)
        {
            ArgumentNullException.ThrowIfNull(payload);
            bool truncated = payload.Length > maxChars;
            string kept = truncated ? payload.Substring(0, maxChars) : payload;
            var obj = new Dictionary<string, object?> { ["ok"] = ok, [ok ? "value" : "error"] = kept };
            if (truncated) obj["truncated"] = true;
            return "<tool_result id=\"" + id.ToString(CultureInfo.InvariantCulture) + "\">" +
                JsonSerializer.Serialize(obj) + "</tool_result>";
        }

        private static ToolCall ParseBody(string body, int start, int end)
        {
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(body);
            }
            catch (JsonException e)
            {
                throw new FormatException("Tool call is not valid JSON: " + e.Message);
            }
            using (doc)
            {
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new FormatException("Tool call must be a JSON object.");
                if (!root.TryGetProperty("name", out JsonElement nameEl) || nameEl.ValueKind != JsonValueKind.String)
                    throw new FormatException("Tool call needs a string 'name'.");
                var args = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                if (root.TryGetProperty("args", out JsonElement argsEl))
                {
                    if (argsEl.ValueKind != JsonValueKind.Object) throw new FormatException("'args' must be an object.");
                    foreach (JsonProperty p in argsEl.EnumerateObject())
                    {
                        if (!args.TryAdd(p.Name, p.Value.Clone())) throw new FormatException($"Duplicate argument '{p.Name}'.");
                    }
                }
                foreach (JsonProperty p in root.EnumerateObject())
                {
                    if (p.Name != "name" && p.Name != "args") throw new FormatException($"Unknown field '{p.Name}' in tool call.");
                }
                return new ToolCall(nameEl.GetString() ?? "", args, start, end);
            }
        }
    }
}
