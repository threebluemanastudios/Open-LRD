using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OPEN_LRD.Skills
{
    /// <summary>One permitted function: its registry key, whether it writes files, and per-call limits.</summary>
    public sealed class ToolAllowEntry
    {
        /// <summary>Registry key, for example <c>SymbolicSkills.Differentiate</c>.</summary>
        public string Function { get; init; } = "";

        /// <summary>True when the function writes files (simulation runs). Such calls count against the run budget.</summary>
        public bool WritesFiles { get; init; }

        /// <summary>Maximum calls to this function per RC run.</summary>
        public int MaxCallsPerRun { get; init; }

        /// <summary>Capability tier the call belongs to. Missing in version-1 entries, where it defaults to <see cref="DictionaryToolEffect.Read"/>.</summary>
        public DictionaryToolEffect Effect { get; init; } = DictionaryToolEffect.Read;
    }

    /// <summary>
    /// The explicit allowlist of functions the model may call (plan, decision 4). Loaded once at init, like the output
    /// gate: the file must match a caller-supplied SHA-256, parse strictly (unknown fields are rejected), and name only
    /// registered functions. Any failure leaves the allowlist unset, so no tool call can run.
    /// </summary>
    public sealed class ToolAllowlist
    {
        /// <summary>Largest allowlist file accepted, in bytes.</summary>
        public const int MaximumFileBytes = 64 * 1024;

        /// <summary>Largest number of entries.</summary>
        public const int MaximumEntries = 64;

        private readonly Dictionary<string, ToolAllowEntry> entries;

        private ToolAllowlist(IEnumerable<ToolAllowEntry> items)
        {
            entries = items.ToDictionary(e => e.Function, StringComparer.Ordinal);
        }

        /// <summary>Number of allowed functions.</summary>
        public int Count => entries.Count;

        /// <summary>Returns the entry for a function, or null if it is not allowed. Lookup is exact (case-sensitive).</summary>
        /// <param name="function">Registry key.</param>
        public ToolAllowEntry? Find(string function) => function is null ? null : entries.GetValueOrDefault(function);

        /// <summary>Returns a filtered allowlist containing only the named functions. Unknown names are ignored.</summary>
        /// <param name="functions">Function keys to keep.</param>
        public ToolAllowlist Only(params string[] functions)
        {
            ArgumentNullException.ThrowIfNull(functions);
            var keep = new HashSet<string>(functions, StringComparer.Ordinal);
            return new ToolAllowlist(entries.Values.Where(entry => keep.Contains(entry.Function)));
        }

        /// <summary>Returns a filtered allowlist without the named functions. Unknown names are ignored.</summary>
        /// <param name="functions">Function keys to remove.</param>
        public ToolAllowlist Excluding(params string[] functions)
        {
            ArgumentNullException.ThrowIfNull(functions);
            var remove = new HashSet<string>(functions, StringComparer.Ordinal);
            return new ToolAllowlist(entries.Values.Where(entry => !remove.Contains(entry.Function)));
        }

        /// <summary>Verifies the hash, parses the bytes, and checks every entry against the function registry.</summary>
        /// <param name="bytes">File contents.</param>
        /// <param name="expectedSha256Hex">Expected SHA-256, 64 hex characters.</param>
        /// <param name="registeredFunctions">Registry keys that exist. Entries outside this set are refused.</param>
        /// <returns>The allowlist.</returns>
        /// <exception cref="InvalidDataException">Hash mismatch, invalid content, or an unregistered function.</exception>
        public static ToolAllowlist Load(ReadOnlySpan<byte> bytes, string expectedSha256Hex, IReadOnlySet<string> registeredFunctions)
        {
            ArgumentNullException.ThrowIfNull(expectedSha256Hex);
            ArgumentNullException.ThrowIfNull(registeredFunctions);
            if (bytes.Length > MaximumFileBytes) throw new InvalidDataException("Tool allowlist exceeds the size limit.");
            if (expectedSha256Hex.Length != 64 || !expectedSha256Hex.All(Uri.IsHexDigit))
                throw new ArgumentException("Expected SHA-256 must be 64 hexadecimal characters.", nameof(expectedSha256Hex));

            byte[] expected = Convert.FromHexString(expectedSha256Hex);
            byte[] actual = SHA256.HashData(bytes);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
                throw new InvalidDataException("Tool allowlist hash does not match the expected SHA-256.");
            return Parse(bytes, registeredFunctions);
        }

        /// <summary>Parses and validates without a hash check. Internal callers must use <see cref="Load"/>.</summary>
        internal static ToolAllowlist Parse(ReadOnlySpan<byte> bytes, IReadOnlySet<string> registeredFunctions)
        {
            Dto? dto;
            try
            {
                dto = JsonSerializer.Deserialize<Dto>(bytes, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = false,
                    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                });
            }
            catch (JsonException e)
            {
                throw new InvalidDataException("Tool allowlist is not valid JSON: " + e.Message);
            }
            if (dto is null) throw new InvalidDataException("Tool allowlist is empty.");
            if (dto.Version is not (1 or 2)) throw new InvalidDataException("Unsupported tool allowlist version.");
            if (dto.Tools is null || dto.Tools.Count == 0) throw new InvalidDataException("Tool allowlist lists no functions.");
            if (dto.Tools.Count > MaximumEntries) throw new InvalidDataException($"Tool allowlist exceeds {MaximumEntries} entries.");

            var items = new List<ToolAllowEntry>(dto.Tools.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (EntryDto e in dto.Tools)
            {
                if (string.IsNullOrWhiteSpace(e.Function)) throw new InvalidDataException("Each entry needs a 'function' name.");
                if (!seen.Add(e.Function)) throw new InvalidDataException($"Duplicate entry '{e.Function}'.");
                if (!registeredFunctions.Contains(e.Function))
                    throw new InvalidDataException($"'{e.Function}' is not a registered function.");
                if (e.MaxCallsPerRun is null || e.MaxCallsPerRun < 1 || e.MaxCallsPerRun > 1000)
                    throw new InvalidDataException($"'{e.Function}' needs maxCallsPerRun between 1 and 1000.");
                if (e.WritesFiles is null) throw new InvalidDataException($"'{e.Function}' needs writesFiles true or false.");
                DictionaryToolEffect effect = ParseEffect(dto.Version, e);
                items.Add(new ToolAllowEntry
                {
                    Function = e.Function,
                    WritesFiles = e.WritesFiles.Value,
                    MaxCallsPerRun = e.MaxCallsPerRun.Value,
                    Effect = effect,
                });
            }
            return new ToolAllowlist(items);
        }

        private static DictionaryToolEffect ParseEffect(int version, EntryDto entry)
        {
            if (string.IsNullOrWhiteSpace(entry.Effect))
            {
                if (version >= 2) throw new InvalidDataException($"'{entry.Function}' needs an 'effect' in version 2.");
                return DictionaryToolEffect.Read;
            }
            return entry.Effect switch
            {
                "read" => DictionaryToolEffect.Read,
                "stage" => DictionaryToolEffect.Stage,
                "trust" => DictionaryToolEffect.Trust,
                "write" => DictionaryToolEffect.Write,
                _ => throw new InvalidDataException($"'{entry.Function}' has an unknown effect '{entry.Effect}'."),
            };
        }

        private sealed class Dto
        {
            [JsonPropertyName("version")] public int Version { get; set; }
            [JsonPropertyName("tools")] public List<EntryDto>? Tools { get; set; }
        }

        private sealed class EntryDto
        {
            [JsonPropertyName("function")] public string? Function { get; set; }
            [JsonPropertyName("writesFiles")] public bool? WritesFiles { get; set; }
            [JsonPropertyName("maxCallsPerRun")] public int? MaxCallsPerRun { get; set; }
            [JsonPropertyName("effect")] public string? Effect { get; set; }
        }
    }
}
