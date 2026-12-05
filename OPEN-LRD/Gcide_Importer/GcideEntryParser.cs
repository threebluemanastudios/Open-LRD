using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace OPEN_LRD.Gcide_Importer
{
    /// <summary>A parsed canonical GCIDE headword and its POS mapping metadata.</summary>
    internal sealed class GcideParsedHeadword
    {
        internal GcideParsedHeadword(
            string text,
            GcidePartOfSpeechMapping partOfSpeech,
            bool usedHwFallback)
        {
            Text = text;
            PartOfSpeech = partOfSpeech;
            UsedHwFallback = usedHwFallback;
        }

        internal string Text { get; }

        internal GcidePartOfSpeechMapping PartOfSpeech { get; }

        internal bool UsedHwFallback { get; }
    }

    /// <summary>An XML entry's headwords and shared, cleaned definition strings.</summary>
    internal sealed class GcideParsedEntry
    {
        internal GcideParsedEntry(
            IReadOnlyList<GcideParsedHeadword> headwords,
            IReadOnlyList<string> definitions,
            IReadOnlyList<string>? legacyEntityFallbacks = null)
        {
            Headwords = headwords;
            Definitions = definitions;
            LegacyEntityFallbacks = legacyEntityFallbacks ?? Array.Empty<string>();
        }

        internal IReadOnlyList<GcideParsedHeadword> Headwords { get; }

        internal IReadOnlyList<string> Definitions { get; }

        internal IReadOnlyList<string> LegacyEntityFallbacks { get; }
    }

    /// <summary>Parses one well-formed GCIDE XML entry into canonical headwords, POS, and definition text.</summary>
    internal static class GcideEntryParser
    {
        private static readonly HashSet<string> ExcludedDefinitionElements = new(StringComparer.OrdinalIgnoreCase)
        {
            "q", "qex", "xex", "source", "pr", "ety", "fld", "pos"
        };

        /// <summary>Parses one XML entry; all <c>&lt;ent&gt;</c> headwords share the entry's cleaned definitions.</summary>
        /// <param name="xml">A well-formed XML fragment with an entry root.</param>
        /// <returns>The headwords, raw/mapped POS metadata, and cleaned definitions.</returns>
        internal static GcideParsedEntry Parse(string xml)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(xml);
            XElement root = XElement.Parse(xml, LoadOptions.PreserveWhitespace);

            XElement[] entElements = NamedElements(root, "ent").ToArray();
            bool usedHwFallback = entElements.Length == 0;
            XElement[] sourceHeadwords = usedHwFallback ? NamedElements(root, "hw").ToArray() : entElements;
            XElement[] posElements = NamedElements(root, "pos").ToArray();
            XElement? posElement = posElements
                .FirstOrDefault(element => !element.Ancestors().Any(ancestor => IsNamed(ancestor, "def")));
            // In legacy GCIDE entries an irregular derivative may encode its POS immediately inside <def>
            // and omit the external POS field. The definition extractor still excludes that nested POS text.
            posElement ??= posElements.FirstOrDefault();
            string? rawPos = posElement is null ? null : NormalizeWhitespace(posElement.Value);
            GcidePartOfSpeechMapping posMapping = GcidePartOfSpeechMapper.Map(rawPos);

            var headwords = new List<GcideParsedHeadword>(sourceHeadwords.Length);
            foreach (XElement element in sourceHeadwords)
            {
                string text = usedHwFallback
                    ? StripHwMarkers(element.Value)
                    : NormalizeWhitespace(element.Value);
                if (text.Length > 0)
                {
                    headwords.Add(new GcideParsedHeadword(text, posMapping, usedHwFallback));
                }
            }

            string[] definitions = NamedElements(root, "def")
                .Where(element => !element.Ancestors().Any(ancestor => ExcludedDefinitionElements.Contains(ancestor.Name.LocalName)))
                .Select(ExtractDefinitionText)
                .Where(text => text.Length > 0)
                .ToArray();

            return new GcideParsedEntry(headwords.AsReadOnly(), Array.AsReadOnly(definitions));
        }

        private static IEnumerable<XElement> NamedElements(XElement root, string localName) =>
            root.DescendantsAndSelf().Where(element => IsNamed(element, localName));

        private static bool IsNamed(XElement element, string localName) =>
            string.Equals(element.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase);

        private static string ExtractDefinitionText(XElement definition)
        {
            var text = new StringBuilder();
            AppendIncludedText(definition, text);
            return NormalizeWhitespace(text.ToString());
        }

        private static void AppendIncludedText(XElement element, StringBuilder destination)
        {
            foreach (XNode node in element.Nodes())
            {
                if (node is XText text)
                {
                    destination.Append(text.Value);
                }
                else if (node is XElement child && !ExcludedDefinitionElements.Contains(child.Name.LocalName))
                {
                    AppendIncludedText(child, destination);
                }
            }
        }

        private static string StripHwMarkers(string value)
        {
            var cleaned = new StringBuilder(value.Length);
            foreach (char character in value)
            {
                if (character is not '*' and not '"') cleaned.Append(character);
            }
            return NormalizeWhitespace(cleaned.ToString());
        }

        private static string NormalizeWhitespace(string value) =>
            string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
