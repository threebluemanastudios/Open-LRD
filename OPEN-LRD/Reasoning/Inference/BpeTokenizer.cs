using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>Text to token conversion used by the RC decoder.</summary>
    public interface IRcTokenizer
    {
        /// <summary>Encodes text into token ids.</summary>
        int[] Encode(string text);

        /// <summary>Decodes token ids into text. Invalid UTF-8 is replaced.</summary>
        string Decode(IReadOnlyList<int> tokens);

        /// <summary>
        /// Decodes one token id to text. Defaults to decoding a single-element sequence; tokenizers that can
        /// describe a partial character more precisely (for example byte-level ones) override it.
        /// </summary>
        /// <param name="tokenId">Token id in the vocabulary.</param>
        string DecodeSingleToken(int tokenId) => Decode(new[] { tokenId });
    }

    /// <summary>
    /// Byte-level BPE (A1.1). Ids 0-255 are single bytes. Merge i creates id 256 + i from an ordered pair of earlier ids.
    /// Encoding applies the lowest-ranked merge present until none applies. The merge table is supplied by the caller;
    /// the 2B model vocabulary is not yet defined, so no vocabulary file is loaded here.
    /// </summary>
    public sealed class BpeTokenizer : IRcTokenizer
    {
        private readonly Dictionary<(int Left, int Right), int> ranks = new Dictionary<(int, int), int>();
        private readonly (int Left, int Right)[] pairs;
        private readonly byte[][] expansions;

        /// <summary>Creates a tokenizer. Each merge must reference ids that already exist and must not repeat a pair.</summary>
        public BpeTokenizer(IReadOnlyList<(int Left, int Right)> merges)
        {
            ArgumentNullException.ThrowIfNull(merges);
            expansions = new byte[256 + merges.Count][];
            pairs = new (int, int)[merges.Count];
            for (int id = 0; id < 256; id++) expansions[id] = new[] { (byte)id };
            for (int index = 0; index < merges.Count; index++)
            {
                (int left, int right) = merges[index];
                int next = 256 + index;
                if (left < 0 || right < 0 || left >= next || right >= next)
                    throw new ArgumentException($"Merge {index} references an id that does not exist yet.", nameof(merges));
                if (!ranks.TryAdd((left, right), index))
                    throw new ArgumentException($"Merge {index} repeats an earlier pair.", nameof(merges));
                pairs[index] = (left, right);
                expansions[next] = expansions[left].Concat(expansions[right]).ToArray();
            }
        }

        /// <summary>Total number of token ids.</summary>
        public int VocabSize => expansions.Length;

        /// <summary>Encodes UTF-8 bytes, applying merges in rank order.</summary>
        public int[] Encode(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            List<int> ids = Encoding.UTF8.GetBytes(text).Select(b => (int)b).ToList();
            while (ids.Count >= 2)
            {
                int bestRank = int.MaxValue;
                for (int index = 0; index + 1 < ids.Count; index++)
                {
                    if (ranks.TryGetValue((ids[index], ids[index + 1]), out int rank) && rank < bestRank) bestRank = rank;
                }
                if (bestRank == int.MaxValue) break;

                int mergedId = 256 + bestRank;
                (int left, int right) = pairs[bestRank];
                List<int> merged = new List<int>(ids.Count);
                for (int index = 0; index < ids.Count; index++)
                {
                    if (index + 1 < ids.Count && ids[index] == left && ids[index + 1] == right)
                    {
                        merged.Add(mergedId);
                        index++;
                    }
                    else
                    {
                        merged.Add(ids[index]);
                    }
                }
                ids = merged;
            }
            return ids.ToArray();
        }

        /// <summary>Decodes token ids by expanding each id to its bytes, then UTF-8 decoding.</summary>
        public string Decode(IReadOnlyList<int> tokens)
        {
            ArgumentNullException.ThrowIfNull(tokens);
            List<byte> bytes = new List<byte>();
            foreach (int id in tokens)
            {
                if (id < 0 || id >= expansions.Length) throw new ArgumentOutOfRangeException(nameof(tokens), $"Token id {id} is out of range.");
                bytes.AddRange(expansions[id]);
            }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }
    }
}
