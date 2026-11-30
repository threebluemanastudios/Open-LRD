using System;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>
    /// Rotary position embedding parameters beyond the shape: optional LongRoPE per-frequency factors and the
    /// attention scale applied to cos and sin. The standard (no scaling) spec reproduces plain RoPE exactly.
    /// For Phi-4-mini the GGUF supplies <c>rope_factors_long</c> (48 values) and <c>attn_factor</c> (about 1.19).
    /// </summary>
    public sealed class RopeSpec
    {
        /// <summary>Base frequency (GGUF <c>phi3.rope.freq_base</c>).</summary>
        public const double Base = 10000.0;

        /// <summary>Plain RoPE: no per-frequency factors and no attention scale.</summary>
        public static RopeSpec Standard { get; } = new RopeSpec(null, 1.0);

        /// <summary>Creates a spec.</summary>
        /// <param name="longFactors">Per-frequency divisors, one per rotated pair, or null for none.</param>
        /// <param name="attentionFactor">Scale applied to cos and sin, positive and finite.</param>
        public RopeSpec(float[]? longFactors, double attentionFactor)
        {
            if (!(attentionFactor > 0) || !double.IsFinite(attentionFactor))
                throw new ArgumentOutOfRangeException(nameof(attentionFactor), "Attention factor must be positive and finite.");
            if (longFactors is not null)
            {
                foreach (float f in longFactors)
                    if (!(f > 0) || !float.IsFinite(f)) throw new ArgumentException("RoPE factors must be positive and finite.", nameof(longFactors));
                longFactors = (float[])longFactors.Clone();
            }
            LongFactors = longFactors;
            AttentionFactor = attentionFactor;
        }

        /// <summary>Per-pair divisors, or null for plain RoPE.</summary>
        public float[]? LongFactors { get; }

        /// <summary>Scale multiplied into cos and sin.</summary>
        public double AttentionFactor { get; }

        /// <summary>Checks the factor count against the rotated pairs of a shape.</summary>
        public void Validate(ModelConfig cfg)
        {
            if (LongFactors is not null && LongFactors.Length != cfg.EffectiveRotaryDims / 2)
                throw new ArgumentException($"RoPE needs {cfg.EffectiveRotaryDims / 2} factors, got {LongFactors.Length}.");
        }

        /// <summary>Builds the cos and sin tables, indexed [position * pairs + pair].</summary>
        public void BuildTables(ModelConfig cfg, out float[] cos, out float[] sin)
        {
            Validate(cfg);
            int rot = cfg.EffectiveRotaryDims, pairs = rot / 2;
            cos = new float[cfg.MaxSeq * pairs];
            sin = new float[cos.Length];
            for (int p = 0; p < cfg.MaxSeq; p++)
            {
                for (int i = 0; i < pairs; i++)
                {
                    double inv = Math.Pow(Base, -2.0 * i / rot);
                    if (LongFactors is not null) inv /= LongFactors[i];
                    double theta = p * inv;
                    cos[p * pairs + i] = (float)(Math.Cos(theta) * AttentionFactor);
                    sin[p * pairs + i] = (float)(Math.Sin(theta) * AttentionFactor);
                }
            }
        }
    }
}
