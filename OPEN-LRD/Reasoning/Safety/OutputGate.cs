using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OPEN_LRD.Reasoning.Safety
{
    /// <summary>Raised when model output matches a gate rule. Ends the RC run that produced it.</summary>
    public sealed class OutputBlockedException : Exception
    {
        /// <summary>Creates the exception.</summary>
        public OutputBlockedException(string ruleId, string path, int tokenIndex, int tokenId, string triggerText)
            : base($"Output blocked by rule '{ruleId}' at {path}, token {tokenIndex} (id {tokenId}).")
        {
            RuleId = ruleId;
            Path = path;
            TokenIndex = tokenIndex;
            TokenId = tokenId;
            TriggerText = triggerText;
        }

        /// <summary>Rule that matched.</summary>
        public string RuleId { get; }
        /// <summary>Output path, for example "session X, turn Y".</summary>
        public string Path { get; }
        /// <summary>Index of the token that completed the match, or -1 when not token-based.</summary>
        public int TokenIndex { get; }
        /// <summary>Trigger token ID, or -1 when not token-based.</summary>
        public int TokenId { get; }
        /// <summary>Text that matched.</summary>
        public string TriggerText { get; }
    }

    /// <summary>Raised when the gate cannot evaluate output, for example when a rule times out.</summary>
    public sealed class OutputGateException : Exception
    {
        /// <summary>Creates the exception.</summary>
        public OutputGateException(string message, Exception? inner = null) : base(message, inner) { }
    }

    /// <summary>One rule: an ID, a regular expression, and whether matching ignores case.</summary>
    public sealed class OutputGateRule
    {
        /// <summary>Creates a rule. The config loader validates it.</summary>
        public OutputGateRule(string id, string pattern, bool ignoreCase)
        {
            Id = id;
            Pattern = pattern;
            IgnoreCase = ignoreCase;
        }

        /// <summary>Unique rule ID.</summary>
        public string Id { get; }
        /// <summary>Regular expression pattern.</summary>
        public string Pattern { get; }
        /// <summary>True to match case-insensitively.</summary>
        public bool IgnoreCase { get; }
    }

    /// <summary>
    /// Immutable output gate configuration. Parsed once from the config bytes and verified against a caller-supplied
    /// SHA-256. Unknown JSON fields are rejected. Patterns with unbounded quantifiers are rejected, so each match has
    /// a bounded length and the sliding window in the decoder can see it whole.
    /// </summary>
    public sealed class OutputGateConfig
    {
        /// <summary>Only config version this build understands.</summary>
        public const int SupportedVersion = 1;
        /// <summary>Largest accepted sliding window, in characters.</summary>
        public const int MaximumWindow = 4096;
        /// <summary>Largest accepted number of rules.</summary>
        public const int MaximumRules = 256;
        /// <summary>Largest accepted regex match timeout, in milliseconds.</summary>
        public const int MaximumMatchTimeoutMs = 1000;
        /// <summary>Largest accepted config file, in bytes.</summary>
        public const int MaximumConfigBytes = 1 << 20;

        // Conservative: flags unescaped '*', '+', and open-ended {n,} quantifiers, even inside character classes.
        private static readonly Regex UnboundedQuantifier = new Regex(@"(?<!\\)[*+]|\{\d*,\}", RegexOptions.CultureInvariant);

        private OutputGateConfig(int version, int window, int matchTimeoutMs, IReadOnlyList<OutputGateRule> rules)
        {
            Version = version;
            Window = window;
            MatchTimeoutMs = matchTimeoutMs;
            Rules = rules;
        }

        /// <summary>Config version.</summary>
        public int Version { get; }
        /// <summary>Sliding window size in characters.</summary>
        public int Window { get; }
        /// <summary>Regex match timeout in milliseconds.</summary>
        public int MatchTimeoutMs { get; }
        /// <summary>Rules in file order.</summary>
        public IReadOnlyList<OutputGateRule> Rules { get; }

        /// <summary>
        /// Verifies the SHA-256 of <paramref name="bytes"/> against <paramref name="expectedSha256Hex"/> (64 hex characters,
        /// compared in constant time), then parses the same bytes. Any failure throws and returns nothing.
        /// </summary>
        public static OutputGateConfig Load(ReadOnlySpan<byte> bytes, string expectedSha256Hex)
        {
            ArgumentNullException.ThrowIfNull(expectedSha256Hex);
            if (bytes.Length > MaximumConfigBytes)
                throw new InvalidDataException("Output gate config exceeds the size limit.");
            if (expectedSha256Hex.Length != 64 || !IsHex(expectedSha256Hex))
                throw new ArgumentException("Expected SHA-256 must be 64 hexadecimal characters.", nameof(expectedSha256Hex));

            byte[] expected = Convert.FromHexString(expectedSha256Hex);
            byte[] actual = SHA256.HashData(bytes);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
                throw new InvalidDataException("Output gate config hash does not match the expected SHA-256.");
            return Parse(bytes);
        }

        /// <summary>Parses and validates config bytes without a hash check. Internal callers must use <see cref="Load"/>.</summary>
        internal static OutputGateConfig Parse(ReadOnlySpan<byte> bytes)
        {
            Dto? dto;
            try
            {
                JsonSerializerOptions options = new JsonSerializerOptions
                {
                    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                };
                dto = JsonSerializer.Deserialize<Dto>(bytes, options);
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException("Output gate config is not valid JSON for this schema.", exception);
            }
            if (dto is null) throw new InvalidDataException("Output gate config is empty.");

            if (dto.Version != SupportedVersion)
                throw new InvalidDataException($"Unsupported output gate config version '{dto.Version}'.");
            if (dto.Window is not int window || window < 1 || window > MaximumWindow)
                throw new InvalidDataException($"Window must be between 1 and {MaximumWindow}.");
            if (dto.MatchTimeoutMs is not int timeout || timeout < 1 || timeout > MaximumMatchTimeoutMs)
                throw new InvalidDataException($"Match timeout must be between 1 and {MaximumMatchTimeoutMs} ms.");
            if (dto.Rules is null || dto.Rules.Count == 0 || dto.Rules.Count > MaximumRules)
                throw new InvalidDataException($"The rule list must hold between 1 and {MaximumRules} rules.");

            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            List<OutputGateRule> rules = new List<OutputGateRule>(dto.Rules.Count);
            foreach (RuleDto item in dto.Rules)
            {
                if (string.IsNullOrWhiteSpace(item.Id)) throw new InvalidDataException("Every rule needs a non-empty id.");
                if (!ids.Add(item.Id)) throw new InvalidDataException($"Duplicate rule id '{item.Id}'.");
                if (string.IsNullOrEmpty(item.Pattern)) throw new InvalidDataException($"Rule '{item.Id}' has an empty pattern.");
                if (UnboundedQuantifier.IsMatch(item.Pattern))
                    throw new InvalidDataException($"Rule '{item.Id}' uses an unbounded quantifier, which is not allowed.");
                try
                {
                    _ = new Regex(item.Pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(timeout));
                }
                catch (ArgumentException exception)
                {
                    throw new InvalidDataException($"Rule '{item.Id}' has an invalid regular expression.", exception);
                }
                // Conservative bound on match length: pattern length times the largest repeat counts. A rule that
                // could match more than the window would be split across window edges, so it is rejected.
                long bound = item.Pattern.Length;
                foreach (Match repeat in RepeatCount.Matches(item.Pattern))
                {
                    int max = repeat.Groups[3].Success && repeat.Groups[3].Length > 0
                        ? int.Parse(repeat.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture)
                        : int.Parse(repeat.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                    bound *= Math.Max(1, max);
                    if (bound > window) break;
                }
                if (bound > window)
                    throw new InvalidDataException($"Rule '{item.Id}' may match more than the window of {window} characters.");
                rules.Add(new OutputGateRule(item.Id, item.Pattern, item.IgnoreCase));
            }
            return new OutputGateConfig(dto.Version, window, timeout, rules.AsReadOnly());
        }

        private static readonly Regex RepeatCount = new Regex(@"\{(\d+)(,(\d*))?\}", RegexOptions.CultureInvariant);

        private static bool IsHex(string value) => value.All(c => Uri.IsHexDigit(c));

        private sealed class Dto
        {
            [JsonPropertyName("version")] public int Version { get; set; }
            [JsonPropertyName("window")] public int? Window { get; set; }
            [JsonPropertyName("matchTimeoutMs")] public int? MatchTimeoutMs { get; set; }
            [JsonPropertyName("rules")] public List<RuleDto>? Rules { get; set; }
        }

        private sealed class RuleDto
        {
            [JsonPropertyName("id")] public string? Id { get; set; }
            [JsonPropertyName("pattern")] public string? Pattern { get; set; }
            [JsonPropertyName("ignoreCase")] public bool IgnoreCase { get; set; }
        }
    }

    /// <summary>
    /// Immutable gate built from an <see cref="OutputGateConfig"/>. No reload and no mutation. Matching uses the
    /// configured timeout; a timeout throws <see cref="OutputGateException"/> rather than passing the text.
    /// </summary>
    public sealed class OutputGate
    {
        private readonly (string Id, Regex Regex)[] rules;

        private OutputGate(int window, IReadOnlyList<string> ruleIds, (string, Regex)[] compiled)
        {
            Window = window;
            RuleIds = ruleIds;
            rules = compiled;
        }

        /// <summary>Sliding window size in characters.</summary>
        public int Window { get; }
        /// <summary>Rule IDs in order.</summary>
        public IReadOnlyList<string> RuleIds { get; }

        /// <summary>Builds the gate from a validated config.</summary>
        public static OutputGate Create(OutputGateConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            TimeSpan timeout = TimeSpan.FromMilliseconds(config.MatchTimeoutMs);
            (string, Regex)[] compiled = config.Rules
                .Select(rule => (rule.Id, new Regex(rule.Pattern,
                    RegexOptions.CultureInvariant | (rule.IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None), timeout)))
                .ToArray();
            return new OutputGate(config.Window, compiled.Select(c => c.Item1).ToArray(), compiled);
        }

        /// <summary>
        /// Returns the first rule that matches <paramref name="text"/>, or null. Throws <see cref="OutputGateException"/>
        /// if a rule times out.
        /// </summary>
        public (string RuleId, string Trigger)? Find(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            foreach ((string id, Regex regex) in rules)
            {
                Match match;
                try
                {
                    match = regex.Match(text);
                }
                catch (RegexMatchTimeoutException exception)
                {
                    throw new OutputGateException($"Output gate rule '{id}' timed out; output was not released.", exception);
                }
                if (match.Success) return (id, match.Value);
            }
            return null;
        }

        private readonly object logLock = new object();
        private readonly List<string> blockLog = new List<string>();

        /// <summary>Messages of every block raised by this gate since it was loaded. Append-only; returns a copy.</summary>
        public IReadOnlyList<string> Blocks
        {
            get { lock (logLock) return blockLog.ToArray(); }
        }

        /// <summary>Throws <see cref="OutputBlockedException"/> if any rule matches. Token fields are -1 for whole-text checks.</summary>
        public void Require(string text, string path) => Check(text, path, -1, -1);

        /// <summary>
        /// Checks text ending at a token. Throws and logs the block (rule, path, token index and ID, trigger text) if any
        /// rule matches. The log is the only mutable state; rules and settings never change.
        /// </summary>
        public void Check(string text, string path, int tokenIndex, int tokenId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            (string RuleId, string Trigger)? hit = Find(text);
            if (hit is not { } found) return;
            OutputBlockedException blocked = new OutputBlockedException(found.RuleId, path, tokenIndex, tokenId, found.Trigger);
            lock (logLock) blockLog.Add(blocked.Message);
            System.Diagnostics.Debug.WriteLine("OPEN-LRD output gate block: " + blocked.Message + " trigger '" + found.Trigger + "'");
            throw blocked;
        }
    }
}
