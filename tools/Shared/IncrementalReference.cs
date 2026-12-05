using System;
using System.Collections.Generic;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Tools
{
    /// <summary>
    /// KV-cache snapshot for a shared prompt prefix. Captured once and replayed for many items, so the
    /// prefix is not recomputed for every C9 item (F3).
    /// </summary>
    public sealed class ReferencePrefix
    {
        internal ReferencePrefix(int length, float[][] keys, float[][] vals, int[] tokens)
        {
            Length = length;
            Keys = keys;
            Vals = vals;
            Tokens = tokens;
        }

        internal float[][] Keys { get; }

        internal float[][] Vals { get; }

        /// <summary>Number of cached positions in the prefix.</summary>
        public int Length { get; }

        /// <summary>Token ids of the cached prefix.</summary>
        public IReadOnlyList<int> Tokens { get; }

        /// <summary>Approximate bytes held by this snapshot.</summary>
        public long Bytes
        {
            get
            {
                long n = 0;
                foreach (float[] k in Keys) n += k.Length;
                foreach (float[] v in Vals) n += v.Length;
                return n * sizeof(float);
            }
        }
    }

    /// <summary>
    /// Incremental dequantized-fp32 reference forward pass for the phi3 decoder used by C9 and C10.
    /// Weights stay in their runtime int8 group-quantized form and are dequantized one row at a time through
    /// <see cref="Kernels.DotRowAvx2"/>; no full fp32 weight matrix is materialized. Attention, normalization,
    /// and residual arithmetic are written independently of <see cref="Decoder"/> and accumulate in double.
    /// Positions must be processed in order. Not thread-safe.
    /// </summary>
    public sealed class IncrementalReference
    {
        private readonly DecoderWeights weights;
        private readonly ModelConfig cfg;
        private readonly int capacity;
        private readonly float[] cos;
        private readonly float[] sin;
        private readonly float[][] keys;
        private readonly float[][] vals;
        private readonly double[] scores;
        private readonly float[] x;
        private readonly float[] xn;
        private readonly float[] q;
        private readonly float[] k;
        private readonly float[] v;
        private readonly float[] qkv;
        private readonly float[] gateUp;
        private readonly float[] hid;
        private readonly float[] ctx;
        private readonly float[] logits;
        private int length;

        /// <summary>
        /// Creates a reference over the given runtime weights.
        /// </summary>
        /// <param name="weights">Int8 weights loaded from the A1.2 file.</param>
        /// <param name="maxPositions">Cache capacity. Zero selects the model's configured context length.</param>
        public IncrementalReference(DecoderWeights weights, int maxPositions = 0)
        {
            this.weights = weights ?? throw new ArgumentNullException(nameof(weights));
            ModelConfig source = weights.Config;
            if (maxPositions == 0) maxPositions = source.MaxSeq;
            if (maxPositions < 1 || maxPositions > source.MaxSeq)
                throw new ArgumentOutOfRangeException(nameof(maxPositions));
            capacity = maxPositions;
            cfg = source with { MaxSeq = maxPositions };
            weights.Rope.BuildTables(cfg, out cos, out sin);

            int layers = cfg.Layers;
            int perLayer = cfg.KvDim * capacity;
            keys = new float[layers][];
            vals = new float[layers][];
            for (int l = 0; l < layers; l++)
            {
                keys[l] = new float[perLayer];
                vals[l] = new float[perLayer];
            }

            scores = new double[capacity];
            x = new float[cfg.Hidden];
            xn = new float[cfg.Hidden];
            q = new float[cfg.Hidden];
            k = new float[cfg.KvDim];
            v = new float[cfg.KvDim];
            qkv = new float[cfg.Hidden + 2 * cfg.KvDim];
            gateUp = new float[2 * cfg.Ffn];
            hid = new float[cfg.Ffn];
            ctx = new float[cfg.Hidden];
            logits = new float[cfg.Vocab];
        }

        /// <summary>Number of positions processed since the last reset or restore.</summary>
        public int Length => length;

        /// <summary>Cache capacity in positions.</summary>
        public int MaxPositions => capacity;

        /// <summary>Model shape used by this reference.</summary>
        public ModelConfig Config => cfg;

        /// <summary>Clears the cache. The next position must be zero.</summary>
        public void Reset() => length = 0;

        /// <summary>
        /// Runs one token at the next position and returns the logits for that position. The returned array is
        /// reused by the next call; copy it if it must survive.
        /// </summary>
        /// <param name="token">Token id, within the vocabulary.</param>
        /// <param name="position">Position, which must equal <see cref="Length"/>.</param>
        public float[] Forward(int token, int position)
        {
            if (position != length)
                throw new InvalidOperationException($"Positions must be sequential: expected {length}, got {position}.");
            if ((uint)position >= (uint)capacity) throw new InvalidOperationException("Reference context is full.");
            if ((uint)token >= (uint)cfg.Vocab) throw new ArgumentOutOfRangeException(nameof(token));

            int h = cfg.Hidden, f = cfg.Ffn, kvd = cfg.KvDim, hd = cfg.HeadDim;
            ReadEmbeddingRow(token, x);

            for (int l = 0; l < cfg.Layers; l++)
            {
                RmsNorm(x, weights.Norm1[l], xn, weights.RmsEpsilon);
                MatVec(weights.Qkv[l], xn, qkv);
                qkv.AsSpan(0, h).CopyTo(q);
                qkv.AsSpan(h, kvd).CopyTo(k);
                qkv.AsSpan(h + kvd, kvd).CopyTo(v);
                Rope(q, cfg.Heads, position);
                Rope(k, cfg.KvHeads, position);
                WriteCache(l, position, k, v);

                Attention(l, position, q, ctx);
                MatVec(weights.Wo[l], ctx, xn);
                for (int i = 0; i < h; i++) x[i] += xn[i];

                RmsNorm(x, weights.Norm2[l], xn, weights.RmsEpsilon);
                MatVec(weights.GateUp[l], xn, gateUp);
                for (int i = 0; i < f; i++)
                {
                    float g = gateUp[i];
                    hid[i] = g / (1f + MathF.Exp(-g)) * gateUp[f + i];
                }
                MatVec(weights.W2[l], hid, xn);
                for (int i = 0; i < h; i++) x[i] += xn[i];
            }

            RmsNorm(x, weights.NormF, xn, weights.RmsEpsilon);
            MatVec(weights.Embedding, xn, logits);
            length++;
            return logits;
        }

        /// <summary>Runs a prompt from an empty cache and returns a copy of the last position's logits.</summary>
        /// <param name="tokens">Token ids, at least one, at most <see cref="MaxPositions"/>.</param>
        public float[] Prefill(ReadOnlySpan<int> tokens)
        {
            Reset();
            return RunFrom(tokens);
        }

        /// <summary>
        /// Computes a prefix from an empty cache and captures its KV state for later replay.
        /// </summary>
        /// <param name="tokens">Prefix token ids.</param>
        public ReferencePrefix CapturePrefix(ReadOnlySpan<int> tokens)
        {
            Reset();
            RunFrom(tokens);
            return Capture(tokens);
        }

        /// <summary>
        /// Restores a captured prefix and runs only the item suffix, so the prefix is computed once for all items.
        /// </summary>
        /// <param name="prefix">Snapshot returned by <see cref="CapturePrefix"/>.</param>
        /// <param name="suffix">Item-specific token ids.</param>
        public float[] PrefillWithPrefix(ReferencePrefix prefix, ReadOnlySpan<int> suffix)
        {
            ArgumentNullException.ThrowIfNull(prefix);
            if (prefix.Keys.Length != cfg.Layers)
                throw new ArgumentException("Prefix was captured for a different model shape.", nameof(prefix));
            if (prefix.Length > capacity)
                throw new ArgumentException("Prefix is longer than this reference's capacity.", nameof(prefix));
            Restore(prefix);
            return RunFrom(suffix);
        }

        private float[] RunFrom(ReadOnlySpan<int> tokens)
        {
            if (tokens.IsEmpty) throw new ArgumentException("Prompt must contain at least one token.", nameof(tokens));
            if (length + tokens.Length > capacity) throw new ArgumentException("Prompt is longer than the reference context.", nameof(tokens));
            float[] last = logits;
            for (int i = 0; i < tokens.Length; i++) last = Forward(tokens[i], length);
            return last.AsSpan(0, cfg.Vocab).ToArray();
        }

        private ReferencePrefix Capture(ReadOnlySpan<int> tokens)
        {
            int hd = cfg.HeadDim, perLayer = cfg.KvDim * length;
            var ck = new float[cfg.Layers][];
            var cv = new float[cfg.Layers][];
            for (int l = 0; l < cfg.Layers; l++)
            {
                ck[l] = new float[perLayer];
                cv[l] = new float[perLayer];
                for (int g = 0; g < cfg.KvHeads; g++)
                {
                    Array.Copy(keys[l], g * capacity * hd, ck[l], g * length * hd, length * hd);
                    Array.Copy(vals[l], g * capacity * hd, cv[l], g * length * hd, length * hd);
                }
            }
            return new ReferencePrefix(length, ck, cv, tokens.ToArray());
        }

        private void Restore(ReferencePrefix prefix)
        {
            int hd = cfg.HeadDim;
            length = prefix.Length;
            for (int l = 0; l < cfg.Layers; l++)
            {
                for (int g = 0; g < cfg.KvHeads; g++)
                {
                    Array.Copy(prefix.Keys[l], g * length * hd, keys[l], g * capacity * hd, length * hd);
                    Array.Copy(prefix.Vals[l], g * length * hd, vals[l], g * capacity * hd, length * hd);
                }
            }
        }

        private void WriteCache(int layer, int position, ReadOnlySpan<float> key, ReadOnlySpan<float> value)
        {
            int hd = cfg.HeadDim;
            for (int g = 0; g < cfg.KvHeads; g++)
            {
                int row = (g * capacity + position) * hd;
                key.Slice(g * hd, hd).CopyTo(keys[layer].AsSpan(row, hd));
                value.Slice(g * hd, hd).CopyTo(vals[layer].AsSpan(row, hd));
            }
        }

        private void Attention(int layer, int position, ReadOnlySpan<float> query, Span<float> output)
        {
            int hd = cfg.HeadDim, heads = cfg.Heads, group = cfg.Group;
            double scale = 1.0 / Math.Sqrt(hd);
            output.Clear();
            for (int head = 0; head < heads; head++)
            {
                int kvHead = head / group;
                int qBase = head * hd;
                int kvBase = kvHead * capacity * hd;
                double max = double.NegativeInfinity;
                for (int t = 0; t <= position; t++)
                {
                    int row = kvBase + t * hd;
                    double acc = 0;
                    for (int d = 0; d < hd; d++) acc += (double)query[qBase + d] * keys[layer][row + d];
                    double s = acc * scale;
                    scores[t] = s;
                    if (s > max) max = s;
                }
                double sum = 0;
                for (int t = 0; t <= position; t++)
                {
                    double e = Math.Exp(scores[t] - max);
                    scores[t] = e;
                    sum += e;
                }
                double inv = 1.0 / sum;
                int outBase = head * hd;
                for (int d = 0; d < hd; d++)
                {
                    double acc = 0;
                    for (int t = 0; t <= position; t++) acc += scores[t] * vals[layer][kvBase + t * hd + d];
                    output[outBase + d] = (float)(acc * inv);
                }
            }
        }

        private void ReadEmbeddingRow(int row, Span<float> dst)
        {
            ReadOnlySpan<sbyte> w = weights.Embedding.Row(row);
            ReadOnlySpan<float> s = weights.Embedding.RowScales(row);
            for (int c = 0; c < dst.Length; c++) dst[c] = w[c] * s[c / QMat.GroupSize];
        }

        private static void MatVec(QMat m, ReadOnlySpan<float> input, Span<float> output)
        {
            if (Kernels.SimdSupported)
            {
                for (int r = 0; r < m.Rows; r++) output[r] = Kernels.DotRowAvx2(m.Row(r), m.RowScales(r), input);
            }
            else
            {
                Kernels.MatVecScalar(m, input, output);
            }
        }

        private static void RmsNorm(ReadOnlySpan<float> src, ReadOnlySpan<float> gain, Span<float> dst, float epsilon)
        {
            double ss = 0;
            for (int i = 0; i < src.Length; i++) ss += (double)src[i] * src[i];
            double inv = 1.0 / Math.Sqrt(ss / src.Length + epsilon);
            for (int i = 0; i < src.Length; i++) dst[i] = (float)(src[i] * inv * gain[i]);
        }

        private void Rope(Span<float> vec, int heads, int position)
        {
            int rot = cfg.EffectiveRotaryDims, half = rot / 2;
            for (int head = 0; head < heads; head++)
            {
                int off = head * cfg.HeadDim;
                for (int i = 0; i < half; i++)
                {
                    float c = cos[position * half + i], s = sin[position * half + i];
                    float a = vec[off + i], b = vec[off + i + half];
                    vec[off + i] = a * c - b * s;
                    vec[off + i + half] = a * s + b * c;
                }
            }
        }

        /// <summary>
        /// Straightforward full-sequence forward for validation. Every layer's projections are dequantized to fp32
        /// one layer at a time, and all positions are computed without a cache. Intended for short synthetic prompts;
        /// cost grows quadratically with the prompt and it is much slower than <see cref="Prefill"/>.
        /// </summary>
        /// <param name="weights">Int8 weights to dequantize.</param>
        /// <param name="tokens">Token ids, at least one.</param>
        /// <returns>Logits for every position: result[t][v].</returns>
        public static float[][] FullForward(DecoderWeights weights, ReadOnlySpan<int> tokens)
        {
            ArgumentNullException.ThrowIfNull(weights);
            ModelConfig cfg = weights.Config;
            int t = tokens.Length;
            if (t < 1) throw new ArgumentException("Prompt must contain at least one token.", nameof(tokens));
            if (t > cfg.MaxSeq) throw new ArgumentException("Prompt is longer than the context.", nameof(tokens));
            int h = cfg.Hidden, f = cfg.Ffn, kvd = cfg.KvDim, hd = cfg.HeadDim, rot = cfg.EffectiveRotaryDims, pairs = rot / 2;
            double attnFactor = weights.Rope.AttentionFactor;
            float[]? longFactors = weights.Rope.LongFactors;

            var cos = new double[t * pairs];
            var sin = new double[t * pairs];
            for (int p = 0; p < t; p++)
            {
                for (int i = 0; i < pairs; i++)
                {
                    double inv = Math.Pow(RopeSpec.Base, -2.0 * i / rot);
                    if (longFactors is not null) inv /= longFactors[i];
                    cos[p * pairs + i] = Math.Cos(p * inv) * attnFactor;
                    sin[p * pairs + i] = Math.Sin(p * inv) * attnFactor;
                }
            }

            var x = new double[t * h];
            for (int p = 0; p < t; p++) DequantRowToDouble(weights.Embedding, tokens[p], x.AsSpan(p * h, h));

            for (int l = 0; l < cfg.Layers; l++)
            {
                double[] xn = Norm(x, t, weights.Norm1[l], h, weights.RmsEpsilon);
                float[] qkvWeights = Dequantize(weights.Qkv[l]);
                double[] q = MatVecAll(qkvWeights, 0, h, xn, t, h);
                double[] k = MatVecAll(qkvWeights, h, kvd, xn, t, h);
                double[] v = MatVecAll(qkvWeights, h + kvd, kvd, xn, t, h);
                RopeFull(q, t, cfg.Heads, hd, rot, cos, sin);
                RopeFull(k, t, cfg.KvHeads, hd, rot, cos, sin);

                double[] ctx = AttentionFull(q, k, v, t, cfg.Heads, cfg.KvHeads, hd, h);
                float[] woWeights = Dequantize(weights.Wo[l]);
                double[] o = MatVecAll(woWeights, 0, h, ctx, t, h);
                for (int i = 0; i < x.Length; i++) x[i] += o[i];

                xn = Norm(x, t, weights.Norm2[l], h, weights.RmsEpsilon);
                float[] gateUpWeights = Dequantize(weights.GateUp[l]);
                double[] gate = MatVecAll(gateUpWeights, 0, f, xn, t, h);
                double[] up = MatVecAll(gateUpWeights, f, f, xn, t, h);
                for (int i = 0; i < gate.Length; i++)
                {
                    double g = gate[i];
                    gate[i] = g / (1.0 + Math.Exp(-g)) * up[i];
                }
                float[] downWeights = Dequantize(weights.W2[l]);
                double[] d = MatVecAll(downWeights, 0, h, gate, t, f);
                for (int i = 0; i < x.Length; i++) x[i] += d[i];
            }

            double[] final = Norm(x, t, weights.NormF, h, weights.RmsEpsilon);
            var logits = new float[t][];
            for (int p = 0; p < t; p++) logits[p] = new float[cfg.Vocab];

            const int chunk = 4096;
            var rows = new float[chunk * h];
            for (int v0 = 0; v0 < cfg.Vocab; v0 += chunk)
            {
                int n = Math.Min(chunk, cfg.Vocab - v0);
                for (int r = 0; r < n; r++) DequantRow(weights.Embedding, v0 + r, rows.AsSpan(r * h, h));
                for (int p = 0; p < t; p++)
                {
                    for (int r = 0; r < n; r++)
                    {
                        double acc = 0;
                        int rb = r * h, xb = p * h;
                        for (int c = 0; c < h; c++) acc += (double)rows[rb + c] * final[xb + c];
                        logits[p][v0 + r] = (float)acc;
                    }
                }
            }
            return logits;
        }

        private static float[] Dequantize(QMat m)
        {
            var d = new float[(long)m.Rows * m.Cols];
            for (int r = 0; r < m.Rows; r++) DequantRow(m, r, d.AsSpan(r * m.Cols, m.Cols));
            return d;
        }

        private static void DequantRow(QMat m, int row, Span<float> dst)
        {
            ReadOnlySpan<sbyte> w = m.Row(row);
            ReadOnlySpan<float> s = m.RowScales(row);
            for (int c = 0; c < m.Cols; c++) dst[c] = w[c] * s[c / QMat.GroupSize];
        }

        private static void DequantRowToDouble(QMat m, int row, Span<double> dst)
        {
            ReadOnlySpan<sbyte> w = m.Row(row);
            ReadOnlySpan<float> s = m.RowScales(row);
            for (int c = 0; c < m.Cols; c++) dst[c] = w[c] * (double)s[c / QMat.GroupSize];
        }

        private static double[] Norm(double[] x, int t, float[] gain, int hidden, float epsilon)
        {
            var y = new double[x.Length];
            for (int p = 0; p < t; p++)
            {
                double ss = 0;
                for (int c = 0; c < hidden; c++) ss += x[p * hidden + c] * x[p * hidden + c];
                double inv = 1.0 / Math.Sqrt(ss / hidden + epsilon);
                for (int c = 0; c < hidden; c++) y[p * hidden + c] = x[p * hidden + c] * inv * gain[c];
            }
            return y;
        }

        private static double[] MatVecAll(float[] w, int rowStart, int rows, double[] input, int t, int cols)
        {
            var output = new double[t * rows];
            for (int r = 0; r < rows; r++)
            {
                int wrow = (rowStart + r) * cols;
                for (int p = 0; p < t; p++)
                {
                    double acc = 0;
                    int ib = p * cols;
                    for (int c = 0; c < cols; c++) acc += (double)w[wrow + c] * input[ib + c];
                    output[p * rows + r] = acc;
                }
            }
            return output;
        }

        private static void RopeFull(double[] vec, int t, int heads, int headDim, int rot, double[] cos, double[] sin)
        {
            int pairs = rot / 2;
            for (int p = 0; p < t; p++)
            {
                for (int head = 0; head < heads; head++)
                {
                    int b = p * heads * headDim + head * headDim;
                    for (int i = 0; i < pairs; i++)
                    {
                        double c = cos[p * pairs + i], s = sin[p * pairs + i];
                        double a = vec[b + i], bb = vec[b + i + pairs];
                        vec[b + i] = a * c - bb * s;
                        vec[b + i + pairs] = bb * c + a * s;
                    }
                }
            }
        }

        private static double[] AttentionFull(double[] q, double[] k, double[] v, int t, int heads, int kvHeads, int headDim, int hidden)
        {
            int group = heads / kvHeads;
            var ctx = new double[t * hidden];
            double scale = 1.0 / Math.Sqrt(headDim);
            for (int p = 0; p < t; p++)
            {
                for (int head = 0; head < heads; head++)
                {
                    int kvHead = head / group;
                    var score = new double[p + 1];
                    double max = double.NegativeInfinity;
                    for (int j = 0; j <= p; j++)
                    {
                        double acc = 0;
                        for (int d = 0; d < headDim; d++)
                            acc += q[p * hidden + head * headDim + d] * k[j * kvHeads * headDim + kvHead * headDim + d];
                        score[j] = acc * scale;
                        if (score[j] > max) max = score[j];
                    }
                    double sum = 0;
                    for (int j = 0; j <= p; j++)
                    {
                        score[j] = Math.Exp(score[j] - max);
                        sum += score[j];
                    }
                    for (int d = 0; d < headDim; d++)
                    {
                        double acc = 0;
                        for (int j = 0; j <= p; j++)
                            acc += score[j] / sum * v[j * kvHeads * headDim + kvHead * headDim + d];
                        ctx[p * hidden + head * headDim + d] = acc;
                    }
                }
            }
            return ctx;
        }
    }
}
