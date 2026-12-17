using System;
using System.Collections.Generic;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>Residual-stream injection point for single-step steering.</summary>
    public enum ResidualSite
    {
        /// <summary>Add the vector after the attention residual update.</summary>
        PostAttention,
        /// <summary>Add the vector after the MLP residual update.</summary>
        PostMlp,
    }

    /// <summary>
    /// Single-step decoder steering controls: per-layer attention and MLP residual scales, per-query-head attention
    /// output gates, and residual vectors added after attention or MLP. All controls default to identity. A
    /// <see cref="StepIntervention"/> is applied only to the forward pass it is passed to; the decoder never mutates
    /// model weights.
    /// </summary>
    public sealed class StepIntervention
    {
        private readonly ModelConfig config;
        private readonly float[] attentionScales;
        private readonly float[] mlpScales;
        private readonly float[] headGates;
        private readonly bool[] headGateLayers;
        private readonly float[]?[] attentionResiduals;
        private readonly float[]?[] mlpResiduals;

        /// <summary>Creates identity steering controls for a model shape.</summary>
        /// <param name="config">Model shape the intervention will be applied to.</param>
        public StepIntervention(ModelConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            this.config = config;
            attentionScales = FillOnes(config.Layers);
            mlpScales = FillOnes(config.Layers);
            headGates = FillOnes(config.Layers * config.Heads);
            headGateLayers = new bool[config.Layers];
            attentionResiduals = new float[]?[config.Layers];
            mlpResiduals = new float[]?[config.Layers];
        }

        /// <summary>Model shape this intervention was built for.</summary>
        public ModelConfig Config => config;

        /// <summary>Number of transformer layers.</summary>
        public int Layers => config.Layers;

        /// <summary>Number of query heads per layer.</summary>
        public int Heads => config.Heads;

        /// <summary>Hidden width (residual vector length).</summary>
        public int Hidden => config.Hidden;

        /// <summary>Sets the attention residual scale for a layer (1 is identity, 0 suppresses).</summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        /// <param name="scale">Non-negative finite scale.</param>
        public void SetAttentionScale(int layer, float scale)
        {
            ValidateLayer(layer);
            ValidateScale(scale, nameof(scale));
            attentionScales[layer] = scale;
        }

        /// <summary>Gets the attention residual scale for a layer.</summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        public float GetAttentionScale(int layer)
        {
            ValidateLayer(layer);
            return attentionScales[layer];
        }

        /// <summary>Sets the MLP residual scale for a layer (1 is identity, 0 suppresses).</summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        /// <param name="scale">Non-negative finite scale.</param>
        public void SetMlpScale(int layer, float scale)
        {
            ValidateLayer(layer);
            ValidateScale(scale, nameof(scale));
            mlpScales[layer] = scale;
        }

        /// <summary>Gets the MLP residual scale for a layer.</summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        public float GetMlpScale(int layer)
        {
            ValidateLayer(layer);
            return mlpScales[layer];
        }

        /// <summary>Sets a query-head output gate for a layer applied to the attention context before Wo.</summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        /// <param name="head">Query head in [0, Heads).</param>
        /// <param name="gate">Non-negative finite gate (1 is identity, 0 suppresses the head).</param>
        public void SetHeadGate(int layer, int head, float gate)
        {
            ValidateLayer(layer);
            ValidateHead(head);
            ValidateScale(gate, nameof(gate));
            headGates[layer * config.Heads + head] = gate;
            if (gate != 1f) headGateLayers[layer] = true;
        }

        /// <summary>Gets a query-head output gate for a layer.</summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        /// <param name="head">Query head in [0, Heads).</param>
        public float GetHeadGate(int layer, int head)
        {
            ValidateLayer(layer);
            ValidateHead(head);
            return headGates[layer * config.Heads + head];
        }

        /// <summary>Restores every head gate of a layer to 1.</summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        public void ResetHeadGates(int layer)
        {
            ValidateLayer(layer);
            Array.Fill(headGates, 1f, layer * config.Heads, config.Heads);
            headGateLayers[layer] = false;
        }

        /// <summary>True when a residual steering vector is stored at the layer and site.</summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        /// <param name="site">Residual injection site.</param>
        public bool HasResidual(int layer, ResidualSite site)
        {
            ValidateLayer(layer);
            ValidateSite(site);
            return ResidualAt(layer, site) is not null;
        }

        /// <summary>Returns the stored residual vector for a layer and site, or an empty span when none is set.</summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        /// <param name="site">Residual injection site.</param>
        public ReadOnlySpan<float> GetResidual(int layer, ResidualSite site)
        {
            ValidateLayer(layer);
            ValidateSite(site);
            float[]? vector = ResidualAt(layer, site);
            return vector is null ? ReadOnlySpan<float>.Empty : vector.AsSpan();
        }

        /// <summary>Stores a residual vector added after the selected residual update.</summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        /// <param name="site">Residual injection site.</param>
        /// <param name="vector">Hidden-width finite vector.</param>
        public void SetResidual(int layer, ResidualSite site, ReadOnlySpan<float> vector)
        {
            ValidateLayer(layer);
            ValidateSite(site);
            if (vector.Length != config.Hidden)
                throw new ArgumentException($"Residual vector must have {config.Hidden} values.", nameof(vector));
            for (int i = 0; i < vector.Length; i++)
            {
                if (!float.IsFinite(vector[i]))
                    throw new ArgumentException("Residual vector values must be finite.", nameof(vector));
            }
            SetResidualStorage(layer, site, vector.ToArray());
        }

        /// <summary>Removes the residual vector at a layer and site.</summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        /// <param name="site">Residual injection site.</param>
        public void ClearResidual(int layer, ResidualSite site)
        {
            ValidateLayer(layer);
            ValidateSite(site);
            SetResidualStorage(layer, site, null);
        }

        /// <summary>
        /// Stores <paramref name="strength"/> times the L2-normalized <paramref name="direction"/> as the residual
        /// steering vector. A zero strength clears the residual.
        /// </summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        /// <param name="site">Residual injection site.</param>
        /// <param name="direction">Hidden-width non-zero finite direction vector.</param>
        /// <param name="strength">Finite scalar multiplier.</param>
        public void SetResidualDirection(int layer, ResidualSite site, ReadOnlySpan<float> direction, float strength)
        {
            ValidateLayer(layer);
            ValidateSite(site);
            if (!float.IsFinite(strength)) throw new ArgumentOutOfRangeException(nameof(strength));
            if (direction.Length != config.Hidden)
                throw new ArgumentException($"Direction must have {config.Hidden} values.", nameof(direction));
            double sum = 0.0;
            for (int i = 0; i < direction.Length; i++)
            {
                float value = direction[i];
                if (!float.IsFinite(value)) throw new ArgumentException("Direction values must be finite.", nameof(direction));
                sum += (double)value * value;
            }
            if (!(sum > 0.0) || !double.IsFinite(sum))
                throw new ArgumentException("Direction must be a non-zero finite vector.", nameof(direction));
            if (strength == 0f)
            {
                SetResidualStorage(layer, site, null);
                return;
            }
            double scale = strength / Math.Sqrt(sum);
            var result = new float[config.Hidden];
            for (int i = 0; i < direction.Length; i++)
            {
                double value = direction[i] * scale;
                if (!double.IsFinite(value) || Math.Abs(value) > float.MaxValue)
                    throw new ArgumentOutOfRangeException(nameof(strength), "Scaled residual vector is not finite.");
                result[i] = (float)value;
            }
            SetResidualStorage(layer, site, result);
        }

        /// <summary>
        /// Dequantizes one embedding row of <paramref name="embedding"/> and stores it as a normalized residual
        /// direction scaled by <paramref name="strength"/>.
        /// </summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        /// <param name="site">Residual injection site.</param>
        /// <param name="embedding">Embedding/LM-head matrix with width equal to <see cref="Hidden"/>.</param>
        /// <param name="tokenId">Row index in [0, embedding.Rows).</param>
        /// <param name="strength">Finite scalar multiplier; zero clears the residual.</param>
        public void SetEmbeddingResidualDirection(int layer, ResidualSite site, QMat embedding, int tokenId, float strength)
        {
            ValidateLayer(layer);
            ValidateSite(site);
            ArgumentNullException.ThrowIfNull(embedding);
            if (embedding.Cols != config.Hidden)
                throw new ArgumentException("Embedding matrix width must match the model hidden size.", nameof(embedding));
            if ((uint)tokenId >= (uint)embedding.Rows)
                throw new ArgumentOutOfRangeException(nameof(tokenId));
            ReadOnlySpan<sbyte> row = embedding.Row(tokenId);
            ReadOnlySpan<float> scales = embedding.RowScales(tokenId);
            var direction = new float[config.Hidden];
            for (int column = 0; column < direction.Length; column++)
            {
                direction[column] = row[column] * scales[column / QMat.GroupSize];
            }
            SetResidualDirection(layer, site, direction, strength);
        }

        /// <summary>Restores every control for one layer to identity and removes its residual vectors.</summary>
        /// <param name="layer">Layer in [0, Layers).</param>
        public void ResetLayer(int layer)
        {
            ValidateLayer(layer);
            attentionScales[layer] = 1f;
            mlpScales[layer] = 1f;
            Array.Fill(headGates, 1f, layer * config.Heads, config.Heads);
            headGateLayers[layer] = false;
            attentionResiduals[layer] = null;
            mlpResiduals[layer] = null;
        }

        /// <summary>Restores every layer to identity and removes every residual vector.</summary>
        public void Clear()
        {
            for (int layer = 0; layer < config.Layers; layer++) ResetLayer(layer);
        }

        /// <summary>Creates an independent copy of these controls.</summary>
        public StepIntervention Clone()
        {
            var copy = new StepIntervention(config);
            Array.Copy(attentionScales, copy.attentionScales, attentionScales.Length);
            Array.Copy(mlpScales, copy.mlpScales, mlpScales.Length);
            Array.Copy(headGates, copy.headGates, headGates.Length);
            Array.Copy(headGateLayers, copy.headGateLayers, headGateLayers.Length);
            for (int layer = 0; layer < config.Layers; layer++)
            {
                copy.attentionResiduals[layer] = attentionResiduals[layer] is { } attention
                    ? (float[])attention.Clone()
                    : null;
                copy.mlpResiduals[layer] = mlpResiduals[layer] is { } mlp
                    ? (float[])mlp.Clone()
                    : null;
            }
            return copy;
        }

        internal bool HasHeadGates(int layer) => headGateLayers[layer];

        internal float AttentionScaleAt(int layer) => attentionScales[layer];

        internal float MlpScaleAt(int layer) => mlpScales[layer];

        internal float HeadGateAt(int layer, int head) => headGates[layer * config.Heads + head];

        internal float[]? AttentionResidualAt(int layer) => attentionResiduals[layer];

        internal float[]? MlpResidualAt(int layer) => mlpResiduals[layer];

        private float[]? ResidualAt(int layer, ResidualSite site) =>
            site == ResidualSite.PostAttention ? attentionResiduals[layer] : mlpResiduals[layer];

        private void SetResidualStorage(int layer, ResidualSite site, float[]? vector)
        {
            if (site == ResidualSite.PostAttention) attentionResiduals[layer] = vector;
            else mlpResiduals[layer] = vector;
        }

        private void ValidateLayer(int layer)
        {
            if ((uint)layer >= (uint)config.Layers) throw new ArgumentOutOfRangeException(nameof(layer));
        }

        private void ValidateHead(int head)
        {
            if ((uint)head >= (uint)config.Heads) throw new ArgumentOutOfRangeException(nameof(head));
        }

        private static void ValidateScale(float scale, string parameterName)
        {
            if (!float.IsFinite(scale) || scale < 0f) throw new ArgumentOutOfRangeException(parameterName);
        }

        private static void ValidateSite(ResidualSite site)
        {
            if (site != ResidualSite.PostAttention && site != ResidualSite.PostMlp)
                throw new ArgumentOutOfRangeException(nameof(site));
        }

        private static float[] FillOnes(int count)
        {
            var values = new float[count];
            Array.Fill(values, 1f);
            return values;
        }
    }

    /// <summary>
    /// Summary of one token's forward pass: per-layer residual norms after attention and after MLP,
    /// per-layer per-query-head attention-output norms before and after gates, and optional detailed attention
    /// weight summaries for one captured layer. Instances are created per step capture; arrays are filled by the
    /// decoder during <see cref="Decoder.Forward(int, int, StepIntervention?, StepTrace?)"/>.
    /// </summary>
    public sealed class StepTrace
    {
        private readonly ModelConfig config;
        private readonly float[] residualAfterAttention;
        private readonly float[] residualAfterMlp;
        private readonly float[] headNormsBeforeGates;
        private readonly float[] headNormsAfterGates;

        /// <summary>Creates an empty trace destination for a model shape.</summary>
        /// <param name="config">Model shape.</param>
        /// <param name="attentionCaptureLayer">Layer whose per-head attention weights should be captured, or null.</param>
        /// <param name="attentionTopK">Top attended positions per head to record, at least 1.</param>
        public StepTrace(ModelConfig config, int? attentionCaptureLayer = null, int attentionTopK = 4)
        {
            ArgumentNullException.ThrowIfNull(config);
            config.Validate();
            if (attentionTopK < 1) throw new ArgumentOutOfRangeException(nameof(attentionTopK));
            if (attentionCaptureLayer is int captureLayer && (uint)captureLayer >= (uint)config.Layers)
                throw new ArgumentOutOfRangeException(nameof(attentionCaptureLayer));
            this.config = config;
            residualAfterAttention = new float[config.Layers];
            residualAfterMlp = new float[config.Layers];
            headNormsBeforeGates = new float[config.Layers * config.Heads];
            headNormsAfterGates = new float[config.Layers * config.Heads];
            AttentionCapture = attentionCaptureLayer is int layer
                ? new StepAttentionCapture(layer, config.Heads, attentionTopK)
                : null;
            ResidualAfterAttention = Array.AsReadOnly(residualAfterAttention);
            ResidualAfterMlp = Array.AsReadOnly(residualAfterMlp);
            HeadNormsBeforeGates = Array.AsReadOnly(headNormsBeforeGates);
            HeadNormsAfterGates = Array.AsReadOnly(headNormsAfterGates);
        }

        /// <summary>Model shape this trace was created for.</summary>
        public ModelConfig Config => config;

        /// <summary>Number of transformer layers.</summary>
        public int LayerCount => config.Layers;

        /// <summary>Number of query heads per layer.</summary>
        public int HeadCount => config.Heads;

        /// <summary>Residual-stream L2 norm after the attention update, per layer.</summary>
        public IReadOnlyList<float> ResidualAfterAttention { get; }

        /// <summary>Residual-stream L2 norm after the MLP update, per layer.</summary>
        public IReadOnlyList<float> ResidualAfterMlp { get; }

        /// <summary>Attention-output L2 norms per query head before gates, flattened as layer * HeadCount + head.</summary>
        public IReadOnlyList<float> HeadNormsBeforeGates { get; }

        /// <summary>Attention-output L2 norms per query head after gates, flattened as layer * HeadCount + head.</summary>
        public IReadOnlyList<float> HeadNormsAfterGates { get; }

        /// <summary>Captured attention weight summaries for the selected layer, or null when no layer was requested.</summary>
        public StepAttentionCapture? AttentionCapture { get; }

        /// <summary>Layer whose attention weights are captured, or null when none was requested.</summary>
        public int? AttentionCaptureLayer => AttentionCapture?.Layer;

        internal void SetResidualAfterAttention(int layer, float norm) => residualAfterAttention[layer] = norm;

        internal void SetResidualAfterMlp(int layer, float norm) => residualAfterMlp[layer] = norm;

        internal void SetHeadNormBefore(int layer, int head, float norm) =>
            headNormsBeforeGates[layer * config.Heads + head] = norm;

        internal void SetHeadNormAfter(int layer, int head, float norm) =>
            headNormsAfterGates[layer * config.Heads + head] = norm;
    }

    /// <summary>Per-head attention-weight summary for one captured layer at a single position.</summary>
    public sealed class StepAttentionCapture
    {
        private readonly HeadAttentionSnapshot[] heads;

        internal StepAttentionCapture(int layer, int headCount, int topK)
        {
            Layer = layer;
            TopK = topK;
            heads = new HeadAttentionSnapshot[headCount];
            for (int head = 0; head < headCount; head++) heads[head] = new HeadAttentionSnapshot(head);
            Heads = Array.AsReadOnly(heads);
        }

        /// <summary>Captured layer index.</summary>
        public int Layer { get; }

        /// <summary>Number of query heads.</summary>
        public int HeadCount => heads.Length;

        /// <summary>One summary per query head in head order.</summary>
        public IReadOnlyList<HeadAttentionSnapshot> Heads { get; }

        internal int TopK { get; }

        internal void SetHead(int head, double entropy, ReadOnlySpan<AttentionPositionWeight> topPositions)
        {
            heads[head].Set(entropy, topPositions);
        }
    }

    /// <summary>Attention distribution summary for one query head over positions 0..current position.</summary>
    public sealed class HeadAttentionSnapshot
    {
        private double entropy;
        private IReadOnlyList<AttentionPositionWeight> topPositions = Array.Empty<AttentionPositionWeight>();

        internal HeadAttentionSnapshot(int head)
        {
            Head = head;
        }

        /// <summary>Query head index.</summary>
        public int Head { get; }

        /// <summary>Shannon entropy in nats of this head's attention weights over the cached positions.</summary>
        public double Entropy => entropy;

        /// <summary>Highest-weight attended positions, ordered by weight descending and position ascending on ties.</summary>
        public IReadOnlyList<AttentionPositionWeight> TopPositions => topPositions;

        internal void Set(double value, ReadOnlySpan<AttentionPositionWeight> positions)
        {
            entropy = value;
            var copy = new AttentionPositionWeight[positions.Length];
            positions.CopyTo(copy);
            topPositions = Array.AsReadOnly(copy);
        }
    }

    /// <summary>One attended position and its normalized attention weight.</summary>
    /// <param name="Position">Cached token position in [0, current position].</param>
    /// <param name="Weight">Normalized attention weight.</param>
    public readonly record struct AttentionPositionWeight(int Position, double Weight);
}
