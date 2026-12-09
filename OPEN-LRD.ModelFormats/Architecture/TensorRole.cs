using System.Globalization;

namespace OPEN_LRD.ModelFormats.Architecture
{
    /// <summary>Canonical tensor roles shared by HardInspector and the deep visualizer (HardInspector H5, H18).</summary>
    public static class TensorRole
    {
        /// <summary>Token embedding matrix.</summary>
        public const string Embedding = "embedding";
        /// <summary>Output projection (LM head) matrix.</summary>
        public const string Output = "output";
        /// <summary>Final RMSNorm.</summary>
        public const string OutputNorm = "output_norm";
        /// <summary>Fused query/key/value projection.</summary>
        public const string AttnQkv = "attn_qkv";
        /// <summary>Query projection.</summary>
        public const string AttnQ = "attn_q";
        /// <summary>Key projection.</summary>
        public const string AttnK = "attn_k";
        /// <summary>Value projection.</summary>
        public const string AttnV = "attn_v";
        /// <summary>Attention output projection.</summary>
        public const string AttnOutput = "attn_output";
        /// <summary>Attention RMSNorm.</summary>
        public const string AttnNorm = "attn_norm";
        /// <summary>Feed-forward gate projection.</summary>
        public const string FfnGate = "ffn_gate";
        /// <summary>Feed-forward up projection.</summary>
        public const string FfnUp = "ffn_up";
        /// <summary>Feed-forward down projection.</summary>
        public const string FfnDown = "ffn_down";
        /// <summary>Feed-forward RMSNorm.</summary>
        public const string FfnNorm = "ffn_norm";
        /// <summary>RoPE frequency factors.</summary>
        public const string RopeFactors = "rope_factors";
        /// <summary>Unrecognized tensor name.</summary>
        public const string Unknown = "unknown";

        /// <summary>Returns the canonical role for a GGUF or Hugging Face-style tensor name.</summary>
        /// <param name="name">Tensor name such as token_embd.weight, blk.3.attn_q.weight, or model.layers.3.self_attn.q_proj.weight.</param>
        public static string Classify(string name)
        {
            if (string.IsNullOrEmpty(name)) return Unknown;
            if (name == "token_embd.weight" || name == "model.embed_tokens.weight") return Embedding;
            if (name == "output.weight" || name == "lm_head.weight") return Output;
            if (name == "output_norm.weight" || name == "model.norm.weight") return OutputNorm;
            if (name.StartsWith("rope_factors", System.StringComparison.Ordinal)) return RopeFactors;

            if (name.StartsWith("model.layers.", System.StringComparison.Ordinal))
            {
                int layerDot = name.IndexOf('.', "model.layers.".Length);
                if (layerDot < 0) return Unknown;
                string hfRest = name.Substring(layerDot + 1);
                if (hfRest.EndsWith(".weight", System.StringComparison.Ordinal))
                    hfRest = hfRest.Substring(0, hfRest.Length - ".weight".Length);
                return hfRest switch
                {
                    "self_attn.qkv_proj" => AttnQkv,
                    "self_attn.q_proj" => AttnQ,
                    "self_attn.k_proj" => AttnK,
                    "self_attn.v_proj" => AttnV,
                    "self_attn.o_proj" => AttnOutput,
                    "input_layernorm" => AttnNorm,
                    "post_attention_layernorm" => FfnNorm,
                    "mlp.gate_proj" => FfnGate,
                    "mlp.up_proj" => FfnUp,
                    "mlp.down_proj" => FfnDown,
                    _ => Unknown,
                };
            }

            if (!name.StartsWith("blk.", System.StringComparison.Ordinal)) return Unknown;

            int dot = name.IndexOf('.', 4);
            if (dot < 0) return Unknown;
            string rest = name.Substring(dot + 1);
            if (rest.EndsWith(".weight", System.StringComparison.Ordinal))
                rest = rest.Substring(0, rest.Length - ".weight".Length);
            return rest switch
            {
                "attn_qkv" => AttnQkv,
                "attn_q" => AttnQ,
                "attn_k" => AttnK,
                "attn_v" => AttnV,
                "attn_output" => AttnOutput,
                "attn_norm" => AttnNorm,
                "ffn_gate" => FfnGate,
                "ffn_up" => FfnUp,
                "ffn_down" => FfnDown,
                "ffn_norm" => FfnNorm,
                _ => Unknown,
            };
        }

        /// <summary>Parses the layer index from a GGUF blk.N.* or Hugging Face model.layers.N.* tensor name.</summary>
        /// <param name="name">Tensor name.</param>
        public static int? LayerOf(string name)
        {
            if (name is null) return null;
            const string GgufPrefix = "blk.";
            const string HfPrefix = "model.layers.";
            if (name.StartsWith(GgufPrefix, System.StringComparison.Ordinal))
            {
                int dot = name.IndexOf('.', GgufPrefix.Length);
                if (dot < 0) return null;
                return TryParseLayer(name.AsSpan(GgufPrefix.Length, dot - GgufPrefix.Length));
            }
            if (name.StartsWith(HfPrefix, System.StringComparison.Ordinal))
            {
                int dot = name.IndexOf('.', HfPrefix.Length);
                if (dot < 0) return null;
                return TryParseLayer(name.AsSpan(HfPrefix.Length, dot - HfPrefix.Length));
            }
            return null;
        }

        private static int? TryParseLayer(System.ReadOnlySpan<char> text)
        {
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int layer) ? layer : null;
        }
    }
}
