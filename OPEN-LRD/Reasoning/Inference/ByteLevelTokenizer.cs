using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>
    /// GPT-style byte-level BPE with a vocabulary and ordered merges (plan C4). Text is split by the pre-tokenizer
    /// (the GPT-4o expression used by the Phi-4-mini tokenizer, "gpt-4o" in the GGUF), each piece is mapped to the
    /// GPT-2 byte alphabet, and merges are applied lowest rank first. <c>&lt;|...|&gt;</c> strings that exist in the
    /// vocabulary are matched whole before pre-tokenization.
    /// </summary>
    public sealed class ByteLevelTokenizer : IRcTokenizer
    {
        /// <summary>GPT-4o pre-tokenizer expression (llama.cpp LLAMA_VOCAB_PRE_TYPE_GPT4O, original form).</summary>
        public const string PreTokenizerPattern =
            @"[^\r\n\p{L}\p{N}]?[\p{Lu}\p{Lt}\p{Lm}\p{Lo}\p{M}]*[\p{Ll}\p{Lm}\p{Lo}\p{M}]+(?i:'s|'t|'re|'ve|'m|'ll|'d)?" +
            @"|[^\r\n\p{L}\p{N}]?[\p{Lu}\p{Lt}\p{Lm}\p{Lo}\p{M}]+[\p{Ll}\p{Lm}\p{Lo}\p{M}]*(?i:'s|'t|'re|'ve|'m|'ll|'d)?" +
            @"|\p{N}{1,3}| ?[^\s\p{L}\p{N}]+[\r\n/]*|\s*[\r\n]+|\s+(?!\S)|\s+";

        private static readonly Regex PreTokenizer = new Regex(PreTokenizerPattern, RegexOptions.CultureInvariant);
        private static readonly Regex SpecialShape = new Regex(@"<\|[^|<>\s]{1,64}\|>", RegexOptions.CultureInvariant);

        private static readonly string[] ByteChars = BuildByteChars();
        private static readonly Dictionary<char, byte> CharToByte = BuildCharToByte();

        private readonly VocabData vocab;
        private readonly Dictionary<string, int> idOf = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<(string, string), int> rank = new Dictionary<(string, string), int>();
        private readonly Dictionary<string, int> specials = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>Creates a tokenizer over the given vocabulary.</summary>
        /// <param name="vocab">Vocabulary and merges.</param>
        public ByteLevelTokenizer(VocabData vocab)
        {
            this.vocab = vocab ?? throw new ArgumentNullException(nameof(vocab));
            for (int i = 0; i < vocab.Tokens.Count; i++) idOf[vocab.Tokens[i]] = i;
            for (int i = 0; i < vocab.Merges.Count; i++)
            {
                var pair = vocab.Merges[i];
                if (!rank.TryAdd(pair, i)) throw new ArgumentException($"Merge {i} repeats an earlier pair.");
            }
            foreach (string t in vocab.Tokens)
            {
                if (SpecialShape.IsMatch(t) && SpecialShape.Match(t) is { Success: true } m && m.Length == t.Length)
                    specials[t] = idOf[t];
            }
            // Every single byte must be in the vocabulary, or unknown text cannot be encoded.
            foreach (string b in ByteChars)
                if (!idOf.ContainsKey(b)) throw new ArgumentException("The vocabulary lacks a byte-level base token.");
        }

        /// <summary>The byte-level token string for one byte (GPT-2 byte-to-unicode).</summary>
        public static string ByteToken(byte b) => ByteChars[b];

        /// <summary>Number of tokens.</summary>
        public int VocabSize => vocab.Tokens.Count;

        /// <summary>Special token strings found in the vocabulary, mapped to their ids.</summary>
        public IReadOnlyDictionary<string, int> Specials => specials;

        /// <summary>Splits text into pre-tokenizer pieces. Concatenating the pieces gives back the input.</summary>
        public static IReadOnlyList<string> Pretokenize(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            var pieces = new List<string>();
            int pos = 0;
            foreach (Match m in PreTokenizer.Matches(text))
            {
                if (m.Index > pos) pieces.Add(text.Substring(pos, m.Index - pos));
                pieces.Add(m.Value);
                pos = m.Index + m.Length;
            }
            if (pos < text.Length) pieces.Add(text.Substring(pos));
            return pieces;
        }

        /// <inheritdoc />
        public int[] Encode(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            var ids = new List<int>();
            int pos = 0;
            foreach (Match sp in SpecialShape.Matches(text))
            {
                if (!specials.TryGetValue(sp.Value, out int specialId)) continue;
                EncodeText(text.Substring(pos, sp.Index - pos), ids);
                ids.Add(specialId);
                pos = sp.Index + sp.Length;
            }
            EncodeText(text.Substring(pos), ids);
            return ids.ToArray();
        }

        private void EncodeText(string text, List<int> ids)
        {
            foreach (string piece in Pretokenize(text)) EncodePiece(piece, ids);
        }

        private void EncodePiece(string piece, List<int> ids)
        {
            if (piece.Length == 0) return;
            byte[] bytes = Encoding.UTF8.GetBytes(piece);
            var parts = new List<string>(bytes.Length);
            foreach (byte b in bytes) parts.Add(ByteChars[b]);

            while (parts.Count >= 2)
            {
                int best = int.MaxValue, at = -1;
                for (int i = 0; i + 1 < parts.Count; i++)
                {
                    if (rank.TryGetValue((parts[i], parts[i + 1]), out int r) && r < best)
                    {
                        best = r;
                        at = i;
                    }
                }
                if (at < 0) break;
                // Merge every occurrence of the chosen pair, left to right.
                string left = parts[at], right = parts[at + 1];
                var merged = new List<string>(parts.Count);
                for (int i = 0; i < parts.Count; i++)
                {
                    if (i + 1 < parts.Count && parts[i] == left && parts[i + 1] == right)
                    {
                        merged.Add(left + right);
                        i++;
                    }
                    else merged.Add(parts[i]);
                }
                parts = merged;
            }

            foreach (string p in parts)
            {
                if (idOf.TryGetValue(p, out int id)) ids.Add(id);
                else
                {
                    // Unknown merged piece: fall back to its byte-level tokens, which always exist.
                    foreach (char c in p) ids.Add(idOf[c.ToString()]);
                }
            }
        }

        /// <summary>
        /// Returns the exact GPT-2 byte-unicode key stored for a token, without decoding it. This keeps the raw BPE
        /// form (for example <c>"Ġcat"</c>) available so callers can distinguish a leading-space token from the
        /// unsuffixed <c>"cat"</c> token.
        /// </summary>
        /// <param name="tokenId">Token id in the vocabulary.</param>
        /// <returns>The raw token string exactly as stored in the vocabulary.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The id is outside the vocabulary.</exception>
        public string RawToken(int tokenId)
        {
            if ((uint)tokenId >= (uint)vocab.Tokens.Count) throw new ArgumentOutOfRangeException(nameof(tokenId), $"Token id {tokenId} is outside the vocabulary.");
            return vocab.Tokens[tokenId];
        }

        /// <summary>
        /// Decodes one token to readable text. When the token's bytes are not a complete UTF-8 sequence (a byte-level
        /// or partial-multibyte token), returns a deterministic byte-hex form such as <c>&lt;0xE2 0x80&gt;</c> instead
        /// of throwing or emitting replacement characters.
        /// </summary>
        /// <param name="tokenId">Token id in the vocabulary.</param>
        /// <returns>The decoded text, the empty string for an empty token, or the byte-hex fallback.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The id is outside the vocabulary.</exception>
        public string DecodeSingleToken(int tokenId)
        {
            string raw = RawToken(tokenId);
            if (raw.Length == 0) return string.Empty;
            var bytes = new List<byte>(raw.Length);
            foreach (char c in raw)
            {
                if (CharToByte.TryGetValue(c, out byte b)) bytes.Add(b);
                else foreach (byte u in Encoding.UTF8.GetBytes(c.ToString())) bytes.Add(u);
            }
            byte[] buffer = bytes.ToArray();
            try
            {
                return StrictUtf8.GetString(buffer);
            }
            catch (DecoderFallbackException)
            {
                return ByteHex(buffer);
            }
        }

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private static string ByteHex(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length == 0) return string.Empty;
            var sb = new StringBuilder(2 + bytes.Length * 5);
            sb.Append('<');
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append("0x");
                sb.Append(bytes[i].ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
            sb.Append('>');
            return sb.ToString();
        }

        /// <inheritdoc />
        public string Decode(IReadOnlyList<int> tokens)
        {
            ArgumentNullException.ThrowIfNull(tokens);
            var sb = new StringBuilder();
            foreach (int id in tokens)
            {
                if ((uint)id >= (uint)vocab.Tokens.Count) throw new ArgumentOutOfRangeException(nameof(tokens), $"Token id {id} is outside the vocabulary.");
                sb.Append(vocab.Tokens[id]);
            }
            var bytes = new List<byte>(sb.Length);
            foreach (char c in sb.ToString())
            {
                if (CharToByte.TryGetValue(c, out byte b)) bytes.Add(b);
                else foreach (byte u in Encoding.UTF8.GetBytes(c.ToString())) bytes.Add(u);
            }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        // GPT-2 byte-to-unicode: printable bytes map to themselves; the rest map to U+0100 and up.
        private static string[] BuildByteChars()
        {
            var table = new string[256];
            var printable = new List<int>();
            for (int b = 33; b <= 126; b++) printable.Add(b);
            for (int b = 161; b <= 172; b++) printable.Add(b);
            for (int b = 174; b <= 255; b++) printable.Add(b);
            var mapped = new HashSet<int>(printable);
            int extra = 0;
            for (int b = 0; b < 256; b++)
            {
                if (mapped.Contains(b)) table[b] = ((char)b).ToString();
                else table[b] = ((char)(256 + extra++)).ToString();
            }
            return table;
        }

        private static Dictionary<char, byte> BuildCharToByte()
        {
            var map = new Dictionary<char, byte>();
            for (int b = 0; b < 256; b++) map[ByteChars[b][0]] = (byte)b;
            return map;
        }
    }
}
