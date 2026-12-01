using System;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>
    /// Shape of a decoder-only transformer (GQA, SwiGLU, RoPE). Values are validated on construction
    /// through <see cref="Validate"/>.
    /// </summary>
    /// <param name="Hidden">Model width. Must equal Heads * HeadDim and be a multiple of the quantization group size (QMat.GroupSize, 128).</param>
    /// <param name="Layers">Number of transformer layers.</param>
    /// <param name="Heads">Query heads.</param>
    /// <param name="KvHeads">Key/value heads. Must divide Heads.</param>
    /// <param name="HeadDim">Per-head width. Must be a multiple of 16 and even.</param>
    /// <param name="Ffn">SwiGLU hidden width. Must be a multiple of the quantization group size (QMat.GroupSize, 128).</param>
    /// <param name="Vocab">Vocabulary size.</param>
    /// <param name="MaxSeq">Maximum number of cached positions.</param>
    /// <param name="RotaryDims">Leading dimensions of each head that RoPE rotates. 0 means the full head (partial RoPE otherwise, e.g. 96 of 128 for Phi-4-mini).</param>
    public sealed record ModelConfig(int Hidden, int Layers, int Heads, int KvHeads, int HeadDim, int Ffn, int Vocab, int MaxSeq, int RotaryDims = 0)
    {
        /// <summary>Maximum transformer layers.</summary>
        public const int MaximumLayers = 1000;
        /// <summary>Maximum model width.</summary>
        public const int MaximumHidden = 262144;
        /// <summary>Maximum per-head width.</summary>
        public const int MaximumHeadDim = 1024;
        /// <summary>Maximum SwiGLU hidden width.</summary>
        public const int MaximumFfn = 1048576;
        /// <summary>Maximum vocabulary size.</summary>
        public const int MaximumVocab = 4000000;
        /// <summary>Maximum cached positions.</summary>
        public const int MaximumMaxSeq = 65536;

        /// <summary>Rotated dimensions per head after resolving 0 to the full head dimension.</summary>
        public int EffectiveRotaryDims => RotaryDims == 0 ? HeadDim : RotaryDims;

        /// <summary>Query heads per key/value head.</summary>
        public int Group => Heads / KvHeads;

        /// <summary>Width of the key (and value) projection: KvHeads * HeadDim.</summary>
        public int KvDim => KvHeads * HeadDim;

        /// <summary>Benchmark shape used for the Phase 0 and Phase 1 measurements (2B-class, random weights).</summary>
        public static ModelConfig Benchmark { get; } = new ModelConfig(2560, 28, 20, 4, 128, 6912, 32000, 16384);

        /// <summary>Phi-4-mini-reasoning shape (D1, D13): the target of the real-model path.</summary>
        public static ModelConfig Phi4Mini { get; } = new ModelConfig(3072, 32, 24, 8, 128, 8192, 200064, 16384, 96);

        /// <summary>Checks that the shape is internally consistent.</summary>
        /// <exception cref="ArgumentException">Thrown when a constraint is violated.</exception>
        public void Validate()
        {
            if (Layers < 1 || Layers > MaximumLayers || Heads < 1 || KvHeads < 1 || Vocab < 1 || Vocab > MaximumVocab || MaxSeq < 1 || MaxSeq > MaximumMaxSeq)
                throw new ArgumentException("Layers, heads, vocab, and max sequence are out of the supported range.");
            if (Heads % KvHeads != 0)
                throw new ArgumentException("KvHeads must divide Heads.");
            if (HeadDim < 16 || HeadDim > MaximumHeadDim || HeadDim % 16 != 0)
                throw new ArgumentException($"HeadDim must be a multiple of 16 and at most {MaximumHeadDim}.");
            if (Hidden < 1 || Hidden > MaximumHidden || (long)Heads * HeadDim != Hidden)
                throw new ArgumentException("Hidden must equal Heads * HeadDim within the supported width.");
            if (RotaryDims < 0 || RotaryDims > HeadDim || RotaryDims % 2 != 0 || (RotaryDims != 0 && RotaryDims < 2))
                throw new ArgumentException("RotaryDims must be 0 (full head) or an even number from 2 to HeadDim.");
            if (Ffn < 16 || Ffn > MaximumFfn || Ffn % 16 != 0)
                throw new ArgumentException($"Ffn must be a multiple of 16 and at most {MaximumFfn}.");
            // Hidden and Ffn are the column counts of the weight matrices, so both must fill whole quantization groups (D22).
            if (Hidden % QMat.GroupSize != 0)
                throw new ArgumentException($"Hidden must be a multiple of {QMat.GroupSize} (quantization group size).");
            if (Ffn % QMat.GroupSize != 0)
                throw new ArgumentException($"Ffn must be a multiple of {QMat.GroupSize} (quantization group size).");
        }
    }
}
