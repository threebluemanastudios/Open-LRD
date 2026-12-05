using System;
using System.Collections.Generic;
using OPEN_LRD.Foundations;

namespace OPEN_LRD.Gcide_Importer
{
    /// <summary>Result of mapping one raw GCIDE part-of-speech string.</summary>
    internal readonly record struct GcidePartOfSpeechMapping(
        string? RawValue,
        PartOfSpeech PartOfSpeech,
        bool IsRecognized,
        string? MatchedCode);

    /// <summary>Maps the explicitly supported GCIDE POS codes without discarding the source text.</summary>
    internal static class GcidePartOfSpeechMapper
    {
        private static readonly IReadOnlyDictionary<string, PartOfSpeech> Codes =
            new Dictionary<string, PartOfSpeech>(StringComparer.OrdinalIgnoreCase)
            {
                ["n."] = PartOfSpeech.Noun,
                ["prop. n."] = PartOfSpeech.Noun,
                ["n. pl."] = PartOfSpeech.Noun,
                ["v."] = PartOfSpeech.Verb,
                ["v. t."] = PartOfSpeech.Verb,
                ["v. i."] = PartOfSpeech.Verb,
                ["v. t. & i."] = PartOfSpeech.Verb,
                ["a."] = PartOfSpeech.Adjective,
                ["adj."] = PartOfSpeech.Adjective,
                ["adj. prenom."] = PartOfSpeech.Adjective,
                ["comp."] = PartOfSpeech.Adjective,
                ["superl."] = PartOfSpeech.Adjective,
                ["adv."] = PartOfSpeech.Adverb,
                ["pron."] = PartOfSpeech.Pronoun,
                ["prep."] = PartOfSpeech.Preposition,
                ["conj."] = PartOfSpeech.Conjunction,
                ["interj."] = PartOfSpeech.Interjection,
                ["p. pr. & vb. n."] = PartOfSpeech.Verb,
                ["imp. & p. p."] = PartOfSpeech.Verb,
                ["p. p."] = PartOfSpeech.Verb,
                ["pret."] = PartOfSpeech.Verb,
                ["3d sing. pres."] = PartOfSpeech.Verb
            };

        /// <summary>Maps a raw GCIDE POS value, choosing the first recognized component of a compound value.</summary>
        /// <param name="rawValue">Unmodified source value, or <see langword="null"/> when GCIDE has no POS.</param>
        /// <returns>The mapped POS, recognition flag, original value, and matched code.</returns>
        internal static GcidePartOfSpeechMapping Map(string? rawValue)
        {
            string normalized = rawValue?.Trim() ?? string.Empty;
            if (normalized.Length == 0)
            {
                return new GcidePartOfSpeechMapping(rawValue, PartOfSpeech.Unknown, false, null);
            }

            if (normalized.IndexOf('&') >= 0)
            {
                foreach (string component in normalized.Split('&'))
                {
                    string candidate = component.Trim();
                    if (Codes.TryGetValue(candidate, out PartOfSpeech componentMatch))
                    {
                        return new GcidePartOfSpeechMapping(rawValue, componentMatch, true, candidate);
                    }
                }
            }

            if (Codes.TryGetValue(normalized, out PartOfSpeech exactMatch))
            {
                return new GcidePartOfSpeechMapping(rawValue, exactMatch, true, normalized);
            }

            return new GcidePartOfSpeechMapping(rawValue, PartOfSpeech.Unknown, false, null);
        }
    }
}
