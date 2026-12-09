using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OPEN_LRD.ModelFormats;
using OPEN_LRD.ModelFormats.Gguf;
using OPEN_LRD.Reasoning.Inference;

namespace LogitCheck
{
    /// <summary>
    /// Independent fp32 forward pass for the Phi-4-mini-reasoning (phi3) architecture, computed from the BF16 GGUF.
    /// Definitions follow the HF Phi3 model: RMSNorm, fused QKV (Q | K | V rows), partial RoPE on the first
    /// rotary dims with LongRoPE factors and an attention factor on cos and sin, grouped-query causal attention,
    /// fused gate/up (gate = first Ffn rows, up = second), SwiGLU, tied LM head. No quantization.
    /// </summary>
    public sealed class Reference
    {
        private readonly FileStream fs;
        private readonly GgufHeader h;
        private readonly int hidden, heads, kvHeads, headDim, ffn, vocab, rot, layers;
        private readonly float eps;
        private readonly double attnFactor;
        private readonly float[] longFactors;
        private readonly DecoderWeights? dequant;
        private readonly bool swapGateUp;

        /// <summary>
        /// Opens the reference over a GGUF file. With <paramref name="dequantized"/>, every projection is taken from the
        /// runtime's int8 weights (dequantized exactly), so the only remaining difference is the arithmetic.
        /// </summary>
        public Reference(string path, GgufHeader header, FileStream stream, DecoderWeights? dequantized = null)
        {
            h = header;
            fs = stream;
            dequant = dequantized;
            swapGateUp = Environment.GetEnvironmentVariable("LOGITCHECK_SWAP_GATEUP") == "1";
            hidden = Int("phi3.embedding_length");
            layers = Int("phi3.block_count");
            heads = Int("phi3.attention.head_count");
            kvHeads = Int("phi3.attention.head_count_kv");
            ffn = Int("phi3.feed_forward_length");
            rot = Int("phi3.rope.dimension_count");
            vocab = Int("tokenizer.ggml.tokens", arrayCount: true);
            headDim = hidden / heads;
            eps = (float)Scalar("phi3.attention.layer_norm_rms_epsilon");
            attnFactor = Environment.GetEnvironmentVariable("LOGITCHECK_NO_ATTNFACTOR") == "1" ? 1.0 : Scalar("phi3.rope.scaling.attn_factor");
            longFactors = F32("rope_factors_long.weight", rot / 2);
        }

        public int Vocab => vocab;

        // Returns logits for every position: result[t][v].
        public float[][] Forward(int[] tokens)
        {
            int T = tokens.Length;
            int qkvRows = hidden + 2 * kvHeads * headDim;
            var x = new float[T * hidden];
            var tensorEmb = Tensor("token_embd.weight");
            for (int t = 0; t < T; t++) ReadEmbeddingRow(tokens[t], x.AsSpan(t * hidden, hidden));

            var (cos, sin) = RopeTables(T);
            for (int l = 0; l < layers; l++)
            {
                float[] g1 = F32($"blk.{l}.attn_norm.weight", hidden);
                var xn = Norm(x, T, g1);

                float[] qkv = Matrix($"blk.{l}.attn_qkv.weight", qkvRows, hidden);
                float[] q = MatVecAll(qkv, 0, hidden, xn, T, hidden);
                float[] k = MatVecAll(qkv, hidden, kvHeads * headDim, xn, T, hidden);
                float[] v = MatVecAll(qkv, hidden + kvHeads * headDim, kvHeads * headDim, xn, T, hidden);
                ApplyRope(q, T, heads, cos, sin);
                ApplyRope(k, T, kvHeads, cos, sin);

                float[] ctx = Attention(q, k, v, T);
                float[] wo = Matrix($"blk.{l}.attn_output.weight", hidden, hidden);
                float[] o = MatVecAll(wo, 0, hidden, ctx, T, hidden);
                for (int i = 0; i < x.Length; i++) x[i] += o[i];

                float[] g2 = F32($"blk.{l}.ffn_norm.weight", hidden);
                var xn2 = Norm(x, T, g2);
                float[] up = Matrix($"blk.{l}.ffn_up.weight", 2 * ffn, hidden);
                // HF Phi3 chunks gate_up_proj into (gate, up): gate is the first Ffn rows. The swap probe reverses it.
                int gateRow = swapGateUp ? ffn : 0, upRow = swapGateUp ? 0 : ffn;
                float[] gate = MatVecAll(up, gateRow, ffn, xn2, T, hidden);
                float[] upv = MatVecAll(up, upRow, ffn, xn2, T, hidden);
                for (int i = 0; i < gate.Length; i++)
                {
                    float gv = gate[i];
                    gate[i] = gv / (1f + MathF.Exp(-gv)) * upv[i];
                }
                float[] down = Matrix($"blk.{l}.ffn_down.weight", hidden, ffn);
                float[] d = MatVecAll(down, 0, hidden, gate, T, ffn);
                for (int i = 0; i < x.Length; i++) x[i] += d[i];
            }

            float[] gf = F32("output_norm.weight", hidden);
            var xf = Norm(x, T, gf);
            var logits = new float[T][];
            for (int t = 0; t < T; t++) logits[t] = new float[vocab];

            // Tied LM head: stream the embedding in row chunks so the full fp32 matrix is never held.
            const int chunk = 4096;
            var row = new float[chunk * hidden];
            for (int v0 = 0; v0 < vocab; v0 += chunk)
            {
                int n = Math.Min(chunk, vocab - v0);
                for (int r = 0; r < n; r++) ReadEmbeddingRow(v0 + r, row.AsSpan(r * hidden, hidden));
                Parallel.For(0, T, t =>
                {
                    for (int r = 0; r < n; r++)
                    {
                        double acc = 0;
                        int rb = r * hidden;
                        int xb = t * hidden;
                        for (int c = 0; c < hidden; c++) acc += (double)row[rb + c] * xf[xb + c];
                        logits[t][v0 + r] = (float)acc;
                    }
                });
            }
            return logits;
        }

        private (double[] Cos, double[] Sin) RopeTables(int T)
        {
            int pairs = rot / 2;
            var cos = new double[T * pairs];
            var sin = new double[T * pairs];
            for (int p = 0; p < T; p++)
                for (int i = 0; i < pairs; i++)
                {
                    double inv = Math.Pow(10000.0, -2.0 * i / rot) / longFactors[i];
                    cos[p * pairs + i] = Math.Cos(p * inv) * attnFactor;
                    sin[p * pairs + i] = Math.Sin(p * inv) * attnFactor;
                }
            return (cos, sin);
        }

        // Rotates the first `rot` dims of each head by HF rotate_half: (x1, x2) -> (x1 c - x2 s, x2 c + x1 s), x1 = dims [0, rot/2).
        private void ApplyRope(float[] vec, int T, int nHeads, double[] cos, double[] sin)
        {
            int pairs = rot / 2, width = nHeads * headDim;
            for (int t = 0; t < T; t++)
                for (int hd = 0; hd < nHeads; hd++)
                {
                    int b = t * width + hd * headDim;
                    for (int i = 0; i < pairs; i++)
                    {
                        double c = cos[t * pairs + i], s = sin[t * pairs + i];
                        double x1 = vec[b + i], x2 = vec[b + i + pairs];
                        vec[b + i] = (float)(x1 * c - x2 * s);
                        vec[b + i + pairs] = (float)(x2 * c + x1 * s);
                    }
                }
        }

        private float[] Attention(float[] q, float[] k, float[] v, int T)
        {
            int group = heads / kvHeads;
            var ctx = new float[T * hidden];
            double scale = 1.0 / Math.Sqrt(headDim);
            Parallel.For(0, T * heads, idx =>
            {
                int t = idx / heads, hd = idx % heads, kvh = hd / group;
                var score = new double[t + 1];
                double max = double.NegativeInfinity;
                for (int j = 0; j <= t; j++)
                {
                    double acc = 0;
                    for (int d = 0; d < headDim; d++)
                        acc += (double)q[t * hidden + hd * headDim + d] * k[j * kvHeads * headDim + kvh * headDim + d];
                    score[j] = acc * scale;
                    max = Math.Max(max, score[j]);
                }
                double sum = 0;
                for (int j = 0; j <= t; j++) { score[j] = Math.Exp(score[j] - max); sum += score[j]; }
                for (int d = 0; d < headDim; d++)
                {
                    double acc = 0;
                    for (int j = 0; j <= t; j++)
                        acc += score[j] / sum * v[j * kvHeads * headDim + kvh * headDim + d];
                    ctx[t * hidden + hd * headDim + d] = (float)acc;
                }
            });
            return ctx;
        }

        // Output rows [rowStart, rowStart+rows) of W (rows x cols, row-major) applied to each of T inputs.
        private static float[] MatVecAll(float[] w, int rowStart, int rows, float[] input, int T, int cols)
        {
            var output = new float[T * rows];
            Parallel.For(0, rows, r =>
            {
                int wrow = (rowStart + r) * cols;
                for (int t = 0; t < T; t++)
                {
                    double acc = 0;
                    int ib = t * cols;
                    for (int c = 0; c < cols; c++) acc += (double)w[wrow + c] * input[ib + c];
                    output[t * rows + r] = (float)acc;
                }
            });
            return output;
        }

        private float[] Norm(float[] x, int T, float[] gain)
        {
            var y = new float[x.Length];
            for (int t = 0; t < T; t++)
            {
                double ss = 0;
                for (int c = 0; c < hidden; c++) ss += (double)x[t * hidden + c] * x[t * hidden + c];
                double inv = 1.0 / Math.Sqrt(ss / hidden + eps);
                for (int c = 0; c < hidden; c++) y[t * hidden + c] = (float)(x[t * hidden + c] * inv * gain[c]);
            }
            return y;
        }

        private void ReadEmbeddingRow(int row, Span<float> dst)
        {
            if (dequant is null) { Tensor("token_embd.weight").ReadBf16Row(row, hidden, dst); return; }
            DequantRow(dequant.Embedding, row, dst);
        }

        // Dequantizes one row of an int8 group-quantized matrix exactly: W * scale for each group.
        private static void DequantRow(QMat m, int row, Span<float> dst)
        {
            ReadOnlySpan<sbyte> w = m.Row(row);
            ReadOnlySpan<float> sc = m.RowScales(row);
            for (int c = 0; c < m.Cols; c++) dst[c] = w[c] * sc[c / QMat.GroupSize];
        }

        // Projection by tensor name. In dequantized mode the runtime's fused matrices are used, and row offsets
        // select the same slices as the GGUF tensor (Q|K|V, gate|up).
        private float[] Matrix(string name, int rows, int cols)
        {
            if (dequant is not null)
            {
                QMat src = DequantSource(name);
                if (src.Rows != rows || src.Cols != cols) throw new InvalidDataException($"'{name}' shape mismatch in dequantized source.");
                var d = new float[(long)rows * cols];
                for (int r = 0; r < rows; r++) DequantRow(src, r, d.AsSpan(r * cols, cols));
                return d;
            }
            var t = Tensor(name);
            if (t.Tensor.Dims.Length != 2 || (int)t.Tensor.Dims[0] != cols || (int)t.Tensor.Dims[1] != rows)
                throw new InvalidDataException($"'{name}' has unexpected dims.");
            var m = new float[(long)rows * cols];
            // Sequential: the file stream is shared and is not safe for concurrent reads.
            for (int r = 0; r < rows; r++) t.ReadBf16Row(r, cols, m.AsSpan(r * cols, cols));
            return m;
        }

        private QMat DequantSource(string name)
        {
            // name is blk.{l}.{kind}.weight
            string[] parts = name.Split('.');
            int l = int.Parse(parts[1], CultureInfo.InvariantCulture);
            return parts[2] switch
            {
                "attn_qkv" => dequant!.Qkv[l],
                "attn_output" => dequant!.Wo[l],
                "ffn_up" => dequant!.GateUp[l],
                "ffn_down" => dequant!.W2[l],
                _ => throw new InvalidDataException($"No dequantized source for '{name}'."),
            };
        }

        private float[] F32(string name, int count)
        {
            var t = Tensor(name);
            return t.ReadF32(count);
        }

        private TensorInfoRef Tensor(string name)
        {
            GgufTensor t = h.Tensors.FirstOrDefault(x => x.Name == name) ?? throw new InvalidDataException($"Missing tensor '{name}'.");
            return new TensorInfoRef(fs, h.DataStart, t);
        }

        private int Int(string key, bool arrayCount = false)
        {
            GgufValue v = h.Metadata[key];
            if (arrayCount) return (int)(v.ArrayCount ?? 0);
            GgufReader.TryUnsigned(v.Scalar, out ulong u);
            return (int)u;
        }

        private double Scalar(string key) => h.Metadata[key].Scalar switch
        {
            float f => f,
            double d => d,
            _ => throw new InvalidDataException($"'{key}' is not a float."),
        };
    }
}
