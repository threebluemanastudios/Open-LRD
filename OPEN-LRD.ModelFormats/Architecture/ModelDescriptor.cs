using System;
using System.Collections.Generic;

namespace OPEN_LRD.ModelFormats.Architecture
{
    /// <summary>Architecture metadata and tensor-role mapping for one GGUF model.</summary>
    public sealed class ModelDescriptor
    {
        /// <summary>architecture metadata name (for example "phi3").</summary>
        public string Architecture { get; init; } = "";
        /// <summary>True when the architecture is one of the supported families.</summary>
        public bool IsSupported { get; init; }
        /// <summary>Layer count, or 0 when missing.</summary>
        public int LayerCount { get; init; }
        /// <summary>Hidden width, or 0 when missing.</summary>
        public int HiddenSize { get; init; }
        /// <summary>Attention heads, or 0 when missing.</summary>
        public int AttentionHeads { get; init; }
        /// <summary>Key/value heads, or 0 when missing.</summary>
        public int KvHeads { get; init; }
        /// <summary>Feed-forward width, or 0 when missing.</summary>
        public int FfnSize { get; init; }
        /// <summary>Vocabulary size, or 0 when missing.</summary>
        public int VocabSize { get; init; }
        /// <summary>Context length, or 0 when missing.</summary>
        public int ContextLength { get; init; }
        /// <summary>Canonical role per tensor name.</summary>
        public IReadOnlyDictionary<string, string> TensorRoles { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
    }
}
