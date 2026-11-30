using System;
using System.Collections.Generic;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>
    /// Byte-level BPE vocabulary as stored in the A1.2 weight file (plan C4). Tokens are the model's token strings
    /// (GPT-2 byte-to-unicode encoded). Merges are ordered: the index is the rank, lower merges first.
    /// </summary>
    public sealed class VocabData
    {
        /// <summary>Creates vocabulary data and checks its internal consistency.</summary>
        /// <param name="tokens">Token strings, index = token id.</param>
        /// <param name="merges">Merges as (left, right) token strings, in rank order.</param>
        /// <param name="bos">Beginning-of-sequence id.</param>
        /// <param name="eos">End-of-sequence id.</param>
        /// <param name="pad">Padding id.</param>
        /// <param name="unk">Unknown id.</param>
        public VocabData(IReadOnlyList<string> tokens, IReadOnlyList<(string Left, string Right)> merges, int bos, int eos, int pad, int unk)
        {
            ArgumentNullException.ThrowIfNull(tokens);
            ArgumentNullException.ThrowIfNull(merges);
            if (tokens.Count < 256) throw new ArgumentException("A byte-level vocabulary needs at least 256 tokens.", nameof(tokens));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string t in tokens)
            {
                if (t is null) throw new ArgumentException("Token strings cannot be null.", nameof(tokens));
                if (!seen.Add(t)) throw new ArgumentException($"Duplicate token '{t}'.", nameof(tokens));
            }
            foreach (int id in new[] { bos, eos, pad, unk })
                if (id < -1 || id >= tokens.Count) throw new ArgumentOutOfRangeException(nameof(bos), "Special id is outside the vocabulary.");
            Tokens = tokens;
            Merges = merges;
            Bos = bos;
            Eos = eos;
            Pad = pad;
            Unk = unk;
        }

        /// <summary>Token strings, index = id.</summary>
        public IReadOnlyList<string> Tokens { get; }

        /// <summary>Merges in rank order.</summary>
        public IReadOnlyList<(string Left, string Right)> Merges { get; }

        /// <summary>Beginning-of-sequence id, or -1.</summary>
        public int Bos { get; }

        /// <summary>End-of-sequence id, or -1.</summary>
        public int Eos { get; }

        /// <summary>Padding id, or -1.</summary>
        public int Pad { get; }

        /// <summary>Unknown id, or -1.</summary>
        public int Unk { get; }
    }
}
