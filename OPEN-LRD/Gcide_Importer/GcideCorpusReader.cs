using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace OPEN_LRD.Gcide_Importer
{
    /// <summary>Streams GCIDE 0.54 CIDE letter files and adapts their legacy SGML fragments to the entry parser.</summary>
    internal static class GcideCorpusReader
    {
        private static readonly Regex CommentPattern = new(
            @"<!--.*?-->|<--.*?-->", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        private static readonly Regex ParagraphTagPattern = new(
            @"</?p\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex LegacyVoidTagPattern = new(
            @"<br/(?=\s|<|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex LegacyEntityPattern = new(
            @"<(?<entity>[A-Za-z0-9?][A-Za-z0-9?]*)/(?=[^>]|$)", RegexOptions.CultureInvariant);
        private static readonly Regex WebFontMappingPattern = new(
            @"^\s*\d+\s+\d+\s+[0-9a-fA-F]{2}\s+<(?<entity>[A-Za-z0-9?][A-Za-z0-9?]*)/",
            RegexOptions.CultureInvariant);

        /// <summary>Returns the 26 CIDE letter files in deterministic A-to-Z order.</summary>
        /// <param name="corpusDirectory">Directory containing <c>CIDE.A</c> through <c>CIDE.Z</c>.</param>
        internal static IReadOnlyList<string> GetLetterFiles(string corpusDirectory)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(corpusDirectory);
            string[] files = Directory.EnumerateFiles(corpusDirectory, "CIDE.*", SearchOption.TopDirectoryOnly)
                .Where(path => Path.GetExtension(path).Length == 2 &&
                               char.ToUpperInvariant(Path.GetExtension(path)[1]) is >= 'A' and <= 'Z')
                .OrderBy(path => char.ToUpperInvariant(Path.GetExtension(path)[1]))
                .ToArray();
            if (files.Length != 26 || files.Select(path => char.ToUpperInvariant(Path.GetExtension(path)[1])).Distinct().Count() != 26)
            {
                throw new DirectoryNotFoundException(
                    $"Expected all 26 CIDE.A–CIDE.Z files in '{corpusDirectory}', found {files.Length}.");
            }
            return files;
        }

        /// <summary>Enumerates dictionary entry paragraphs from the actual CIDE letter files.</summary>
        /// <param name="corpusDirectory">Directory containing the GCIDE 0.54 <c>CIDE.*</c> files.</param>
        /// <returns>Parsed entry paragraphs that contain a headword field.</returns>
        internal static IEnumerable<GcideParsedEntry> ReadEntries(string corpusDirectory)
        {
            IReadOnlyDictionary<string, string> legacyEntities = ReadLegacyEntities(corpusDirectory);
            foreach (string file in GetLetterFiles(corpusDirectory))
            {
                string contents = ReadCideText(file);
                string withoutComments = CommentPattern.Replace(contents, string.Empty);
                foreach (ParagraphMatch paragraph in EnumerateParagraphs(withoutComments))
                {
                    string fragment = paragraph.Content;
                    if (!fragment.Contains("<ent", StringComparison.OrdinalIgnoreCase) &&
                        !fragment.Contains("<hw", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var legacyEntityFallbacks = new List<string>();
                    string xmlFragment = RepairLegacyMarkup(fragment, legacyEntities, legacyEntityFallbacks);
                    GcideParsedEntry parsed;
                    try
                    {
                        GcideParsedEntry parsedXml = GcideEntryParser.Parse("<entry>" + xmlFragment + "</entry>");
                        parsed = legacyEntityFallbacks.Count == 0
                            ? parsedXml
                            : new GcideParsedEntry(
                                parsedXml.Headwords,
                                parsedXml.Definitions,
                                legacyEntityFallbacks.AsReadOnly());
                    }
                    catch (Exception exception) when (exception is System.Xml.XmlException or ArgumentException)
                    {
                        string residualEntities = string.Join(",", LegacyEntityPattern.Matches(xmlFragment)
                            .Select(match => match.Groups["entity"].Value)
                            .Distinct(StringComparer.Ordinal));
                        throw new InvalidDataException(
                            $"Unable to parse a GCIDE entry paragraph in '{Path.GetFileName(file)}' at character offset {paragraph.Index}: {exception.Message}; residual legacy entities: {residualEntities}; repaired fragment: {xmlFragment}",
                            exception);
                    }

                    if (parsed.Headwords.Count > 0) yield return parsed;
                }
            }
        }

        private static string ReadCideText(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            try
            {
                return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                // Legacy CIDE letter files are predominantly ASCII but can contain isolated ISO-8859-1 bytes.
                return Encoding.Latin1.GetString(bytes);
            }
        }

        /// <summary>Computes a stable aggregate SHA-256 over sorted CIDE filenames and their exact bytes.</summary>
        /// <param name="corpusDirectory">Directory containing the corpus letter files.</param>
        /// <returns>Lowercase SHA-256 hex string.</returns>
        internal static string ComputeCorpusSha256(string corpusDirectory)
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[1024 * 1024];
            foreach (string file in GetLetterFiles(corpusDirectory))
            {
                hash.AppendData(Encoding.UTF8.GetBytes(Path.GetFileName(file) + "\0"));
                using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length,
                    FileOptions.SequentialScan);
                int bytesRead;
                while ((bytesRead = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    hash.AppendData(buffer, 0, bytesRead);
                }
            }
            string webFontPath = Path.Combine(corpusDirectory, "webfont.txt");
            if (File.Exists(webFontPath))
            {
                hash.AppendData(Encoding.UTF8.GetBytes("webfont.txt\0"));
                using FileStream stream = new(webFontPath, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length,
                    FileOptions.SequentialScan);
                int bytesRead;
                while ((bytesRead = stream.Read(buffer, 0, buffer.Length)) > 0) hash.AppendData(buffer, 0, bytesRead);
            }
            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }

        /// <summary>Repairs the CIDE SGML comment, void-tag, and bare-ampersand conventions for XML parsing.</summary>
        /// <param name="fragment">Content from one legacy <c>&lt;p&gt;</c> paragraph.</param>
        /// <returns>Well-formed XML-compatible fragment text for recognized CIDE tag syntax.</returns>
        internal static string RepairLegacyMarkup(string fragment)
            => RepairLegacyMarkup(fragment, legacyEntities: null, legacyEntityFallbacks: null);

        private static string RepairLegacyMarkup(
            string fragment,
            IReadOnlyDictionary<string, string>? legacyEntities,
            List<string>? legacyEntityFallbacks)
        {
            ArgumentNullException.ThrowIfNull(fragment);
            string repairedVoids = LegacyVoidTagPattern.Replace(fragment, "<br/>");
            string repairedEntities = LegacyEntityPattern.Replace(repairedVoids, match =>
            {
                string entityName = match.Groups["entity"].Value;
                if (legacyEntities is not null && legacyEntities.TryGetValue(entityName, out string? glyph)) return glyph;
                if (entityName is "and" or "or" or "th") return entityName;
                legacyEntityFallbacks?.Add(entityName);
                return entityName;
            });
            return EscapeBareAmpersands(repairedEntities);
        }

        private static IReadOnlyDictionary<string, string> ReadLegacyEntities(string corpusDirectory)
        {
            string path = Path.Combine(corpusDirectory, "webfont.txt");
            if (!File.Exists(path)) return new Dictionary<string, string>(StringComparer.Ordinal);
            var entities = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in File.ReadLines(path, Encoding.Latin1))
            {
                Match match = WebFontMappingPattern.Match(line);
                if (!match.Success) continue;
                string entity = match.Groups["entity"].Value;
                const int glyphColumnStart = 43;
                const int glyphColumnWidth = 8;
                string encodedGlyph = line.Length <= glyphColumnStart
                    ? string.Empty
                    : line.Substring(glyphColumnStart, Math.Min(glyphColumnWidth, line.Length - glyphColumnStart)).Trim();
                string glyph = DecodeWebFontGlyph(encodedGlyph);
                if (glyph.Length > 0 && glyph[0] is not '*' and not '-')
                {
                    glyph = System.Globalization.StringInfo.GetNextTextElement(glyph);
                    entities.TryAdd(entity, glyph);
                }
            }
            entities.TryAdd("ait", "a");
            entities.TryAdd("eit", "e");
            entities.TryAdd("iit", "i");
            entities.TryAdd("oit", "o");
            entities.TryAdd("uit", "u");
            entities.TryAdd("2dot", "2\u0307");
            entities.TryAdd("3dot", "3\u0307");
            return entities;
        }

        private static string DecodeWebFontGlyph(string encodedGlyph)
        {
            if (encodedGlyph.Length == 0) return string.Empty;
            byte[] bytes = Encoding.Latin1.GetBytes(encodedGlyph);
            try
            {
                return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.Latin1.GetString(bytes);
            }
        }

        private static IEnumerable<ParagraphMatch> EnumerateParagraphs(string content)
        {
            int depth = 0;
            int outerStart = -1;
            int outerContentStart = -1;
            foreach (Match tag in ParagraphTagPattern.Matches(content))
            {
                bool isClosing = tag.Value.StartsWith("</", StringComparison.Ordinal);
                if (!isClosing)
                {
                    if (depth == 0)
                    {
                        outerStart = tag.Index;
                        outerContentStart = tag.Index + tag.Length;
                    }
                    depth++;
                }
                else if (depth > 0)
                {
                    depth--;
                    if (depth == 0)
                    {
                        yield return new ParagraphMatch(
                            outerStart,
                            content.Substring(outerContentStart, tag.Index - outerContentStart));
                        outerStart = -1;
                        outerContentStart = -1;
                    }
                }
            }
        }

        private readonly record struct ParagraphMatch(int Index, string Content);

        private static string EscapeBareAmpersands(string value)
        {
            var result = new StringBuilder(value.Length);
            bool insideTag = false;
            for (int index = 0; index < value.Length; index++)
            {
                char character = value[index];
                if (character == '<') insideTag = true;
                if (character == '>' && insideTag)
                {
                    insideTag = false;
                    result.Append(character);
                    continue;
                }

                if (character == '&' && !insideTag)
                {
                    int semicolon = value.IndexOf(';', index + 1);
                    if (semicolon > index && semicolon - index <= 16 && IsXmlEntity(value.AsSpan(index, semicolon - index + 1)))
                    {
                        result.Append(value, index, semicolon - index + 1);
                        index = semicolon;
                        continue;
                    }
                    result.Append("&amp;");
                    continue;
                }
                result.Append(character);
            }
            return result.ToString();
        }

        private static bool IsXmlEntity(ReadOnlySpan<char> entity)
        {
            if (entity.SequenceEqual("&amp;".AsSpan()) || entity.SequenceEqual("&lt;".AsSpan()) ||
                entity.SequenceEqual("&gt;".AsSpan()) || entity.SequenceEqual("&apos;".AsSpan()) ||
                entity.SequenceEqual("&quot;".AsSpan())) return true;
            if (entity.Length < 4 || entity[0] != '&' || entity[1] != '#' || entity[^1] != ';') return false;
            int digitStart = 2;
            bool hexadecimal = digitStart < entity.Length - 1 && entity[digitStart] is 'x' or 'X';
            if (hexadecimal) digitStart++;
            if (digitStart >= entity.Length - 1) return false;
            for (int index = digitStart; index < entity.Length - 1; index++)
            {
                char c = entity[index];
                bool digit = c is >= '0' and <= '9' || hexadecimal && c is >= 'a' and <= 'f' || hexadecimal && c is >= 'A' and <= 'F';
                if (!digit) return false;
            }
            return true;
        }
    }
}
