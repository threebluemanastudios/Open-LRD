using System.Linq;

namespace OPEN_LRD.ModelFormats
{
    /// <summary>A tensor descriptor common to both formats. Data is never read.</summary>
    public sealed class TensorInfo
    {
        /// <summary>Tensor name.</summary>
        public string Name { get; init; } = "";

        /// <summary>Type label (ggml name for GGUF, dtype string for safetensors).</summary>
        public string Type { get; init; } = "";

        /// <summary>Dimensions as stored. GGUF order is innermost first; safetensors order is outermost first.</summary>
        public ulong[] Shape { get; init; } = System.Array.Empty<ulong>();

        /// <summary>Byte size, or null when the type size is unknown.</summary>
        public ulong? Bytes { get; init; }

        /// <summary>Byte offset relative to the format data section; 0 when not provided.</summary>
        public ulong DataOffset { get; init; }

        /// <summary>Element count (product of Shape).</summary>
        public ulong Elements => Shape.Aggregate(1UL, (a, d) => a * d);
    }
}
