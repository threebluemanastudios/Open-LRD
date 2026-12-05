using System;
using System.IO;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Reasoning.Training
{
    /// <summary>Trainable projections for the C10 adapter (D15).</summary>
    internal enum LoraProjection
    {
        Q = 0,
        V = 1,
        O = 2,
        Down = 3,
    }

    /// <summary>
    /// Flat fp64 LoRA factors for every layer and the four trainable projections. A is rank x input,
    /// B is output x rank; the forward result is alpha / rank * B (A x). Gradients use the same layout.
    /// </summary>
    internal sealed class LoraParameters
    {
        private readonly int[] aOffset;
        private readonly int[] bOffset;
        private readonly int[] aLength;
        private readonly int[] bLength;
        private readonly int[] inSize;
        private readonly int[] outSize;

        /// <summary>Creates factor storage for a shape and rank.</summary>
        public LoraParameters(ModelConfig config, int rank, double alpha)
        {
            ArgumentNullException.ThrowIfNull(config);
            if (rank < 1 || rank > 64) throw new ArgumentOutOfRangeException(nameof(rank), "Rank must be 1 to 64.");
            if (!(alpha > 0) || !double.IsFinite(alpha)) throw new ArgumentOutOfRangeException(nameof(alpha));
            Config = config;
            Rank = rank;
            Alpha = alpha;
            int targets = config.Layers * 4;
            aOffset = new int[targets];
            bOffset = new int[targets];
            aLength = new int[targets];
            bLength = new int[targets];
            inSize = new int[targets];
            outSize = new int[targets];

            int aTotal = 0, bTotal = 0;
            for (int layer = 0; layer < config.Layers; layer++)
            {
                for (int k = 0; k < 4; k++)
                {
                    int idx = layer * 4 + k;
                    (int input, int output) = Shape(config, (LoraProjection)k);
                    inSize[idx] = input;
                    outSize[idx] = output;
                    aLength[idx] = rank * input;
                    bLength[idx] = output * rank;
                    aOffset[idx] = aTotal;
                    bOffset[idx] = bTotal;
                    aTotal += aLength[idx];
                    bTotal += bLength[idx];
                }
            }

            A = new double[aTotal];
            B = new double[bTotal];
            GradA = new double[aTotal];
            GradB = new double[bTotal];
        }

        /// <summary>Model shape the factors belong to.</summary>
        public ModelConfig Config { get; }

        /// <summary>LoRA rank.</summary>
        public int Rank { get; }

        /// <summary>LoRA alpha.</summary>
        public double Alpha { get; }

        /// <summary>A factors, concatenated in layer/kind order.</summary>
        public double[] A { get; }

        /// <summary>B factors, concatenated in layer/kind order.</summary>
        public double[] B { get; }

        /// <summary>Gradient of <see cref="A"/>.</summary>
        public double[] GradA { get; }

        /// <summary>Gradient of <see cref="B"/>.</summary>
        public double[] GradB { get; }

        /// <summary>Number of scalar factors, A followed by B.</summary>
        public int FlatCount => A.Length + B.Length;

        /// <summary>Input width of a projection kind.</summary>
        public static (int In, int Out) Shape(ModelConfig config, LoraProjection projection) => projection switch
        {
            LoraProjection.Q => (config.Hidden, config.Hidden),
            LoraProjection.V => (config.Hidden, config.KvDim),
            LoraProjection.O => (config.Hidden, config.Hidden),
            LoraProjection.Down => (config.Ffn, config.Hidden),
            _ => throw new ArgumentOutOfRangeException(nameof(projection)),
        };

        /// <summary>Loads factors from a base-bound adapter for training resume.</summary>
        /// <param name="adapter">Adapter whose rank and alpha must match this parameter block.</param>
        internal void LoadFromAdapter(LoraAdapter adapter)
        {
            ArgumentNullException.ThrowIfNull(adapter);
            if (adapter.Rank != Rank) throw new InvalidDataException($"Adapter rank {adapter.Rank} does not match training rank {Rank}.");
            if (Math.Abs(adapter.Alpha - (float)Alpha) > 1e-6) throw new InvalidDataException("Adapter alpha does not match the training configuration.");
            for (int layer = 0; layer < Config.Layers; layer++)
            {
                for (int kind = 0; kind < 4; kind++)
                {
                    var projection = (LoraProjection)kind;
                    if (!adapter.TryGetTarget(layer, (LoraAdapter.Kind)kind, out float[] a, out float[] b))
                        throw new InvalidDataException($"Adapter is missing layer {layer} projection {projection}.");
                    Span<double> targetA = AOf(layer, projection);
                    Span<double> targetB = BOf(layer, projection);
                    if (a.Length != targetA.Length || b.Length != targetB.Length)
                        throw new InvalidDataException($"Adapter layer {layer} projection {projection} does not match the model shape.");
                    for (int i = 0; i < a.Length; i++) targetA[i] = a[i];
                    for (int i = 0; i < b.Length; i++) targetB[i] = b[i];
                }
            }
        }

        /// <summary>Exports the current factors as a base-bound fp32 LoRA adapter.</summary>
        /// <param name="baseSha256">Lowercase SHA-256 of the base weight file.</param>
        /// <returns>An adapter ready for <see cref="LoraAdapter.Write"/> or decoder attachment.</returns>
        internal LoraAdapter ToAdapter(string baseSha256)
        {
            var adapter = new LoraAdapter(baseSha256, Rank, (float)Alpha);
            for (int layer = 0; layer < Config.Layers; layer++)
            {
                for (int kind = 0; kind < 4; kind++)
                {
                    var projection = (LoraProjection)kind;
                    ReadOnlySpan<double> a = AOf(layer, projection);
                    ReadOnlySpan<double> b = BOf(layer, projection);
                    var aFloat = new float[a.Length];
                    var bFloat = new float[b.Length];
                    for (int i = 0; i < a.Length; i++) aFloat[i] = (float)a[i];
                    for (int i = 0; i < b.Length; i++) bFloat[i] = (float)b[i];
                    adapter.SetTarget(layer, (LoraAdapter.Kind)kind, aFloat, bFloat);
                }
            }
            return adapter;
        }

        /// <summary>Gets one factor by flat index (A first, then B).</summary>
        public double GetFlat(int index)
        {
            if ((uint)index >= (uint)FlatCount) throw new ArgumentOutOfRangeException(nameof(index));
            return index < A.Length ? A[index] : B[index - A.Length];
        }

        /// <summary>Sets one factor by flat index (A first, then B).</summary>
        public void SetFlat(int index, double value)
        {
            if ((uint)index >= (uint)FlatCount) throw new ArgumentOutOfRangeException(nameof(index));
            if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (index < A.Length) A[index] = value;
            else B[index - A.Length] = value;
        }

        /// <summary>Gets one analytic gradient by flat index (A first, then B).</summary>
        public double GetGradFlat(int index)
        {
            if ((uint)index >= (uint)FlatCount) throw new ArgumentOutOfRangeException(nameof(index));
            return index < GradA.Length ? GradA[index] : GradB[index - GradA.Length];
        }

        /// <summary>Clears both gradients.</summary>
        public void ClearGrad()
        {
            Array.Clear(GradA);
            Array.Clear(GradB);
        }

        /// <summary>A factor span for one layer and projection.</summary>
        public Span<double> AOf(int layer, LoraProjection projection) => SpanOf(A, layer, projection, aOffset, aLength);

        /// <summary>B factor span for one layer and projection.</summary>
        public Span<double> BOf(int layer, LoraProjection projection) => SpanOf(B, layer, projection, bOffset, bLength);

        /// <summary>Gradient span for the A factor.</summary>
        public Span<double> GradAOf(int layer, LoraProjection projection) => SpanOf(GradA, layer, projection, aOffset, aLength);

        /// <summary>Gradient span for the B factor.</summary>
        public Span<double> GradBOf(int layer, LoraProjection projection) => SpanOf(GradB, layer, projection, bOffset, bLength);

        /// <summary>Initializes A from a random source and B to zero (or random for gradient checks).</summary>
        public void Initialize(Random random, bool zeroB, double scale)
        {
            ArgumentNullException.ThrowIfNull(random);
            if (!(scale > 0) || !double.IsFinite(scale)) throw new ArgumentOutOfRangeException(nameof(scale));
            for (int i = 0; i < A.Length; i++) A[i] = (random.NextDouble() * 2.0 - 1.0) * scale;
            if (zeroB) Array.Clear(B);
            else for (int i = 0; i < B.Length; i++) B[i] = (random.NextDouble() * 2.0 - 1.0) * scale;
            ClearGrad();
        }

        private Span<double> SpanOf(double[] source, int layer, LoraProjection projection, int[] offsets, int[] lengths)
        {
            int idx = TargetIndex(layer, projection);
            return source.AsSpan(offsets[idx], lengths[idx]);
        }

        /// <summary>Input and output widths for one target.</summary>
        public (int In, int Out) TargetShape(int layer, LoraProjection projection)
        {
            int idx = TargetIndex(layer, projection);
            return (inSize[idx], outSize[idx]);
        }

        private int TargetIndex(int layer, LoraProjection projection)
        {
            if ((uint)layer >= (uint)Config.Layers) throw new ArgumentOutOfRangeException(nameof(layer));
            if ((uint)(int)projection > 3) throw new ArgumentOutOfRangeException(nameof(projection));
            return layer * 4 + (int)projection;
        }
    }
}
