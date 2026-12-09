using System;
using System.Collections.Generic;
using OPEN_LRD.ModelFormats.Gguf;

namespace OPEN_LRD.ModelFormats.Architecture
{
    /// <summary>
    /// Maps GGUF metadata and tensor names to canonical roles for phi3, llama, mistral, and qwen2. Unsupported
    /// architectures still return a descriptor with <see cref="ModelDescriptor.IsSupported"/> false.
    /// </summary>
    public static class ArchitectureMap
    {
        private static readonly HashSet<string> Supported = new(StringComparer.Ordinal) { "phi3", "llama", "mistral", "qwen2" };

        /// <summary>Builds a descriptor from an already-parsed GGUF header.</summary>
        /// <param name="header">GGUF header.</param>
        public static ModelDescriptor Describe(GgufHeader header)
        {
            ArgumentNullException.ThrowIfNull(header);
            string arch = header.Metadata.TryGetValue("general.architecture", out GgufValue? a) && a.Scalar is string s ? s : "";
            string prefix = arch + ".";
            int Get(string key)
            {
                return header.Metadata.TryGetValue(prefix + key, out GgufValue? v) && GgufReader.TryUnsigned(v.Scalar, out ulong u)
                    ? checked((int)Math.Min(u, int.MaxValue))
                    : 0;
            }

            int vocab = header.Metadata.TryGetValue("tokenizer.ggml.tokens", out GgufValue? tokens) && tokens.ArrayCount is ulong tc
                ? checked((int)Math.Min(tc, int.MaxValue))
                : 0;

            var roles = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (GgufTensor t in header.Tensors) roles[t.Name] = TensorRole.Classify(t.Name);

            return new ModelDescriptor
            {
                Architecture = arch,
                IsSupported = Supported.Contains(arch),
                LayerCount = Get("block_count"),
                HiddenSize = Get("embedding_length"),
                AttentionHeads = Get("attention.head_count"),
                KvHeads = Get("attention.head_count_kv"),
                FfnSize = Get("feed_forward_length"),
                VocabSize = vocab,
                ContextLength = Get("context_length"),
                TensorRoles = roles,
            };
        }
    }
}
