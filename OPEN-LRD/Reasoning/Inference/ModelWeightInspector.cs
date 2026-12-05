using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Threading.Tasks;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>
    /// One token in a cosine-similarity ranking produced by <see cref="ModelWeightInspector.FindSimilarTokens"/>.
    /// </summary>
    public sealed class TokenSimilarity
    {
        /// <summary>Creates a similarity result.</summary>
        /// <param name="tokenId">Token id in the embedding vocabulary.</param>
        /// <param name="token">Raw GPT-2 byte-unicode token string.</param>
        /// <param name="cosine">Cosine similarity to the query embedding, in [-1, 1].</param>
        public TokenSimilarity(int tokenId, string token, float cosine)
        {
            TokenId = tokenId;
            Token = token ?? throw new ArgumentNullException(nameof(token));
            Cosine = cosine;
        }

        /// <summary>Token id in the embedding vocabulary.</summary>
        public int TokenId { get; }

        /// <summary>Raw GPT-2 byte-unicode token string (for example <c>"Ġcat"</c>).</summary>
        public string Token { get; }

        /// <summary>Cosine similarity to the query embedding.</summary>
        public float Cosine { get; }
    }

    /// <summary>
    /// Deterministic magnitude statistics for one tensor in a <see cref="WeightModel"/>.
    /// </summary>
    public sealed class TensorStatistics
    {
        /// <summary>Creates a tensor summary.</summary>
        /// <param name="name">Tensor name, matching the A1.2 weight-file table.</param>
        /// <param name="kind">Storage kind: <c>int8</c> (group-quantized) or <c>f32</c>.</param>
        /// <param name="rows">Row count (1 for an <c>f32</c> norm vector).</param>
        /// <param name="cols">Column count (the scalar count for an <c>f32</c> norm vector).</param>
        /// <param name="parameterCount">Number of stored scalar parameters.</param>
        /// <param name="payloadBytes">Encoded payload size in a weight file.</param>
        /// <param name="rms">Root-mean-square of the dequantized values.</param>
        /// <param name="minimumScale">Smallest group scale, or 0 for <c>f32</c> tensors.</param>
        /// <param name="maximumScale">Largest group scale, or 0 for <c>f32</c> tensors.</param>
        /// <param name="meanScale">Mean group scale, or 0 for <c>f32</c> tensors.</param>
        /// <param name="hasLora">True when an attached adapter targets this tensor.</param>
        /// <param name="loraANorm">Frobenius norm of the adapter A factor, or 0 when absent.</param>
        /// <param name="loraBNorm">Frobenius norm of the adapter B factor, or 0 when absent.</param>
        public TensorStatistics(string name, string kind, int rows, int cols, long parameterCount, long payloadBytes,
            double rms, float minimumScale, float maximumScale, float meanScale,
            bool hasLora, double loraANorm, double loraBNorm)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Kind = kind ?? throw new ArgumentNullException(nameof(kind));
            Rows = rows;
            Cols = cols;
            ParameterCount = parameterCount;
            PayloadBytes = payloadBytes;
            Rms = rms;
            MinimumScale = minimumScale;
            MaximumScale = maximumScale;
            MeanScale = meanScale;
            HasLora = hasLora;
            LoraANorm = loraANorm;
            LoraBNorm = loraBNorm;
        }

        /// <summary>Tensor name, matching the A1.2 weight-file table.</summary>
        public string Name { get; }

        /// <summary>Storage kind: <c>int8</c> or <c>f32</c>.</summary>
        public string Kind { get; }

        /// <summary>Row count (1 for an <c>f32</c> norm vector).</summary>
        public int Rows { get; }

        /// <summary>Column count (the scalar count for an <c>f32</c> norm vector).</summary>
        public int Cols { get; }

        /// <summary>Number of stored scalar parameters.</summary>
        public long ParameterCount { get; }

        /// <summary>Encoded payload size in a weight file.</summary>
        public long PayloadBytes { get; }

        /// <summary>Root-mean-square of the dequantized values.</summary>
        public double Rms { get; }

        /// <summary>Smallest group scale, or 0 for <c>f32</c> tensors.</summary>
        public float MinimumScale { get; }

        /// <summary>Largest group scale, or 0 for <c>f32</c> tensors.</summary>
        public float MaximumScale { get; }

        /// <summary>Mean group scale, or 0 for <c>f32</c> tensors.</summary>
        public float MeanScale { get; }

        /// <summary>True when an attached adapter targets this tensor.</summary>
        public bool HasLora { get; }

        /// <summary>Frobenius norm of the adapter A factor, or 0 when absent.</summary>
        public double LoraANorm { get; }

        /// <summary>Frobenius norm of the adapter B factor, or 0 when absent.</summary>
        public double LoraBNorm { get; }
    }

    /// <summary>
    /// The L2 norm of one token embedding projected through a layer tensor.
    /// </summary>
    public sealed class ProjectionNorm
    {
        /// <summary>Creates a projection norm.</summary>
        /// <param name="name">Tensor name the embedding was projected through.</param>
        /// <param name="l2Norm">L2 norm of the projection output.</param>
        public ProjectionNorm(string name, float l2Norm)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            L2Norm = l2Norm;
        }

        /// <summary>Tensor name the embedding was projected through.</summary>
        public string Name { get; }

        /// <summary>L2 norm of the projection output.</summary>
        public float L2Norm { get; }
    }

    /// <summary>
    /// Read-only, zero-copy inspector over a loaded <see cref="WeightModel"/> (plan Step 7.1). It keeps every
    /// quantized tensor in its existing <see cref="QMat"/> storage and adds only two small caches: one float per
    /// vocabulary entry for embedding row norms (~800 KB for Phi-4-mini) and reusable scoring buffers.
    ///
    /// <para>Token similarity is an exact cosine ranking. The scan runs in parallel with the AVX2 row-dot kernel. If
    /// the exact scan takes longer than <see cref="ExactScanBudget"/>, later calls use the F6 two-stage path: a fast
    /// int8 approximation shortlists <see cref="ShortlistSize"/> candidates and the final ranking is computed exactly
    /// with fp32 group scales over that shortlist.</para>
    ///
    /// <para>Tensor statistics are computed once, lazily, and cached. Calls into one inspector are serialized, so the
    /// reusable buffers are safe to share across threads; concurrent callers do not overlap.</para>
    /// </summary>
    public sealed class ModelWeightInspector
    {
        /// <summary>Default budget for the exact all-vocabulary scan before the two-stage fallback is used.</summary>
        public static readonly TimeSpan DefaultExactScanBudget = TimeSpan.FromMilliseconds(15);

        /// <summary>Default number of candidates kept by the two-stage approximation.</summary>
        public const int DefaultShortlistSize = 10_000;

        private readonly object gate = new object();
        private readonly TimeSpan exactScanBudget;
        private readonly int shortlistSize;
        private readonly LoraAdapter? lora;
        private float[]? embeddingNorms;
        private float[] exactScores = Array.Empty<float>();
        private float[] approximateScores = Array.Empty<float>();
        private IReadOnlyList<TensorStatistics>? tensors;
        private bool useTwoStage;
        private bool lastScanUsedFallback;
        private double lastScanMilliseconds;

        /// <summary>Creates an inspector over a loaded model.</summary>
        /// <param name="model">Loaded weights and vocabulary. The tensors are not copied.</param>
        /// <param name="lora">Optional adapter bound to the same base file; it is validated against the model shape.</param>
        /// <param name="exactScanBudget">
        /// Time allowed for one exact all-vocabulary cosine scan. Use <see cref="TimeSpan.Zero"/> to force the
        /// two-stage path. Defaults to <see cref="DefaultExactScanBudget"/>.
        /// </param>
        /// <param name="shortlistSize">Candidates kept by the two-stage approximation. Defaults to <see cref="DefaultShortlistSize"/>.</param>
        /// <exception cref="ArgumentException">The adapter is bound to a different base file or does not match the shape.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The budget is negative or the shortlist is empty.</exception>
        public ModelWeightInspector(WeightModel model, LoraAdapter? lora = null, TimeSpan? exactScanBudget = null, int shortlistSize = DefaultShortlistSize)
        {
            ArgumentNullException.ThrowIfNull(model);
            if (shortlistSize < 1) throw new ArgumentOutOfRangeException(nameof(shortlistSize), "The shortlist must have at least one candidate.");
            this.exactScanBudget = exactScanBudget ?? DefaultExactScanBudget;
            if (this.exactScanBudget < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(exactScanBudget), "The budget cannot be negative.");
            this.shortlistSize = shortlistSize;
            Model = model;
            if (lora is not null)
            {
                if (!string.Equals(lora.BaseSha256, model.FileSha256, StringComparison.Ordinal))
                    throw new ArgumentException("The adapter is bound to a different base weight file.", nameof(lora));
                lora.Validate(model.Weights.Config);
            }
            this.lora = lora;
            useTwoStage = this.exactScanBudget == TimeSpan.Zero;
        }

        /// <summary>The inspected model.</summary>
        public WeightModel Model { get; }

        /// <summary>The attached adapter, or <see langword="null"/>.</summary>
        public LoraAdapter? Lora => lora;

        /// <summary>Time allowed for one exact all-vocabulary scan before the two-stage path is used.</summary>
        public TimeSpan ExactScanBudget => exactScanBudget;

        /// <summary>Candidates kept by the two-stage approximation.</summary>
        public int ShortlistSize => shortlistSize;

        /// <summary>True when the most recent <see cref="FindSimilarTokens"/> call used the two-stage path.</summary>
        public bool LastScanUsedFallback => lastScanUsedFallback;

        /// <summary>Elapsed milliseconds of the most recent <see cref="FindSimilarTokens"/> scan.</summary>
        public double LastScanMilliseconds => lastScanMilliseconds;

        /// <summary>
        /// Deterministic tensor and layer summaries in the A1.2 plan order: for each layer <c>attn_q</c>,
        /// <c>attn_k</c>, <c>attn_v</c>, <c>attn_output</c>, <c>ffn_gate</c>, <c>ffn_up</c>, <c>ffn_down</c>,
        /// <c>attn_norm</c>, <c>ffn_norm</c>; then <c>token_embd</c> and <c>output_norm</c>. The first access scans
        /// the loaded weights once; results are cached.
        /// </summary>
        public IReadOnlyList<TensorStatistics> Tensors
        {
            get
            {
                IReadOnlyList<TensorStatistics>? cached = tensors;
                if (cached is not null) return cached;
                lock (gate)
                {
                    tensors ??= BuildTensorStatistics();
                    return tensors;
                }
            }
        }

        /// <summary>
        /// Returns the tokens most cosine-similar to <paramref name="tokenId"/>, highest first. Ties are broken by
        /// lower token id, so the ranking is deterministic. The query token itself is included and normally ranks
        /// first with cosine 1.
        /// </summary>
        /// <param name="tokenId">Query token id in the embedding vocabulary.</param>
        /// <param name="topK">Maximum number of results, positive.</param>
        /// <param name="minimumCosine">Inclusive lower bound on the cosine similarity.</param>
        /// <returns>The ranked neighbors; fewer than <paramref name="topK"/> when the threshold excludes them.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The token id or <paramref name="topK"/> is out of range.</exception>
        /// <exception cref="ArgumentException">The threshold is not finite.</exception>
        public IReadOnlyList<TokenSimilarity> FindSimilarTokens(int tokenId, int topK = 10, float minimumCosine = 0f)
        {
            int vocab = Model.Weights.Config.Vocab;
            if ((uint)tokenId >= (uint)vocab) throw new ArgumentOutOfRangeException(nameof(tokenId), "Token id is outside the vocabulary.");
            if (topK < 1) throw new ArgumentOutOfRangeException(nameof(topK), "topK must be positive.");
            if (!float.IsFinite(minimumCosine)) throw new ArgumentException("The threshold must be finite.", nameof(minimumCosine));

            float[] norms = EnsureEmbeddingNorms();
            float focusNorm = norms[tokenId];
            if (!(focusNorm > 0) || !float.IsFinite(focusNorm)) return Array.Empty<TokenSimilarity>();

            lock (gate)
            {
                float[] focus = DequantizedRow(Model.Weights.Embedding, tokenId);
                IReadOnlyList<TokenSimilarity>? result = null;
                if (!useTwoStage)
                {
                    long start = Stopwatch.GetTimestamp();
                    float[] dots = ExactScores(focus);
                    lastScanMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    lastScanUsedFallback = false;
                    if (lastScanMilliseconds <= exactScanBudget.TotalMilliseconds)
                        result = RankAll(dots, norms, focusNorm, topK, minimumCosine);
                    else
                        useTwoStage = true;
                }
                if (result is null)
                {
                    long start = Stopwatch.GetTimestamp();
                    result = TwoStage(tokenId, focus, norms, focusNorm, topK, minimumCosine);
                    lastScanMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    lastScanUsedFallback = true;
                }
                return result;
            }
        }

        /// <summary>Returns the dequantized L2 norm of one token embedding row.</summary>
        /// <param name="tokenId">Token id in the embedding vocabulary.</param>
        /// <exception cref="ArgumentOutOfRangeException">The token id is outside the vocabulary.</exception>
        public float EmbeddingNorm(int tokenId)
        {
            int vocab = Model.Weights.Config.Vocab;
            if ((uint)tokenId >= (uint)vocab) throw new ArgumentOutOfRangeException(nameof(tokenId));
            return EnsureEmbeddingNorms()[tokenId];
        }

        /// <summary>
        /// Computes, on demand, the L2 norm of the token embedding projected through each layer's
        /// <c>attn_q</c>, <c>attn_k</c>, <c>attn_v</c>, <c>attn_output</c>, <c>ffn_gate</c>, and <c>ffn_up</c>
        /// matrices, in that order per layer. <c>ffn_down</c> is omitted because it takes the wider FFN vector, not
        /// the embedding. This runs one matvec per listed tensor, so it is intended for a selected token, not a frame.
        /// </summary>
        /// <param name="tokenId">Token id in the embedding vocabulary.</param>
        /// <exception cref="ArgumentOutOfRangeException">The token id is outside the vocabulary.</exception>
        public IReadOnlyList<ProjectionNorm> ProjectionNorms(int tokenId)
        {
            int vocab = Model.Weights.Config.Vocab;
            if ((uint)tokenId >= (uint)vocab) throw new ArgumentOutOfRangeException(nameof(tokenId));
            ModelConfig cfg = Model.Weights.Config;
            DecoderWeights weights = Model.Weights;
            float[] focus = DequantizedRow(weights.Embedding, tokenId);
            var result = new List<ProjectionNorm>(cfg.Layers * 6);
            float[] buffer = new float[Math.Max(Math.Max(cfg.Hidden, cfg.KvDim), cfg.Ffn)];
            for (int l = 0; l < cfg.Layers; l++)
            {
                Add(result, buffer, focus, l, "attn_q", weights.Wq[l]);
                Add(result, buffer, focus, l, "attn_k", weights.Wk[l]);
                Add(result, buffer, focus, l, "attn_v", weights.Wv[l]);
                Add(result, buffer, focus, l, "attn_output", weights.Wo[l]);
                Add(result, buffer, focus, l, "ffn_gate", weights.W1[l]);
                Add(result, buffer, focus, l, "ffn_up", weights.W3[l]);
            }
            return result.AsReadOnly();

            static void Add(List<ProjectionNorm> list, float[] scores, float[] input, int layer, string suffix, QMat matrix)
            {
                Span<float> output = scores.AsSpan(0, matrix.Rows);
                if (Kernels.SimdSupported) Kernels.MatVecAvx2(matrix, input, output);
                else Kernels.MatVecScalar(matrix, input, output);
                double total = 0;
                foreach (float value in output) total += (double)value * value;
                list.Add(new ProjectionNorm($"blk.{layer}.{suffix}", (float)Math.Sqrt(total)));
            }
        }

        private static void AddTensor(List<TensorStatistics> list, LoraAdapter? lora, int layer, string suffix, QMat matrix)
        {
            string name = layer >= 0 ? $"blk.{layer}.{suffix}" : suffix;
            long parameters = (long)matrix.Rows * matrix.Cols;
            long bytes = parameters + (long)matrix.Groups * matrix.Rows * sizeof(float);
            double sumSquares = 0;
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            double scaleSum = 0;
            long scaleCount = 0;
            for (int r = 0; r < matrix.Rows; r++)
            {
                ReadOnlySpan<sbyte> row = matrix.Row(r);
                ReadOnlySpan<float> scales = matrix.RowScales(r);
                for (int g = 0; g < scales.Length; g++)
                {
                    float scale = scales[g];
                    if (scale < min) min = scale;
                    if (scale > max) max = scale;
                    scaleSum += scale;
                    scaleCount++;
                    double group = 0;
                    int start = g * QMat.GroupSize;
                    for (int c = start; c < start + QMat.GroupSize; c++)
                    {
                        double value = row[c];
                        group += value * value;
                    }
                    sumSquares += group * scale * scale;
                }
            }
            bool hasLora = false;
            double aNorm = 0, bNorm = 0;
            if (lora is not null && layer >= 0 && TryLoraKind(suffix, out LoraAdapter.Kind kind) && lora.TryGetTarget(layer, kind, out float[] a, out float[] b))
            {
                hasLora = true;
                aNorm = FrobeniusNorm(a);
                bNorm = FrobeniusNorm(b);
            }
            double rms = parameters > 0 ? Math.Sqrt(sumSquares / parameters) : 0;
            float mean = scaleCount > 0 ? (float)(scaleSum / scaleCount) : 0f;
            list.Add(new TensorStatistics(name, "int8", matrix.Rows, matrix.Cols, parameters, bytes, rms,
                scaleCount > 0 ? min : 0f, scaleCount > 0 ? max : 0f, mean, hasLora, aNorm, bNorm));
        }

        private static void AddVector(List<TensorStatistics> list, int layer, string suffix, float[] values)
        {
            string name = layer >= 0 ? $"blk.{layer}.{suffix}" : suffix;
            double sumSquares = 0;
            foreach (float value in values) sumSquares += (double)value * value;
            double rms = values.Length > 0 ? Math.Sqrt(sumSquares / values.Length) : 0;
            list.Add(new TensorStatistics(name, "f32", 1, values.Length, values.Length, (long)values.Length * sizeof(float),
                rms, 0f, 0f, 0f, false, 0, 0));
        }

        private IReadOnlyList<TensorStatistics> BuildTensorStatistics()
        {
            DecoderWeights weights = Model.Weights;
            ModelConfig cfg = weights.Config;
            var list = new List<TensorStatistics>(9 * cfg.Layers + 2);
            for (int l = 0; l < cfg.Layers; l++)
            {
                AddTensor(list, lora, l, "attn_q", weights.Wq[l]);
                AddTensor(list, lora, l, "attn_k", weights.Wk[l]);
                AddTensor(list, lora, l, "attn_v", weights.Wv[l]);
                AddTensor(list, lora, l, "attn_output", weights.Wo[l]);
                AddTensor(list, lora, l, "ffn_gate", weights.W1[l]);
                AddTensor(list, lora, l, "ffn_up", weights.W3[l]);
                AddTensor(list, lora, l, "ffn_down", weights.W2[l]);
                AddVector(list, l, "attn_norm", weights.Norm1[l]);
                AddVector(list, l, "ffn_norm", weights.Norm2[l]);
            }
            AddTensor(list, lora, -1, "token_embd", weights.Embedding);
            AddVector(list, -1, "output_norm", weights.NormF);
            return list.AsReadOnly();
        }

        private static bool TryLoraKind(string suffix, out LoraAdapter.Kind kind)
        {
            switch (suffix)
            {
                case "attn_q": kind = LoraAdapter.Kind.Q; return true;
                case "attn_v": kind = LoraAdapter.Kind.V; return true;
                case "attn_output": kind = LoraAdapter.Kind.O; return true;
                case "ffn_down": kind = LoraAdapter.Kind.Down; return true;
                default: kind = default; return false;
            }
        }

        private static double FrobeniusNorm(float[] values)
        {
            double total = 0;
            foreach (float value in values) total += (double)value * value;
            return Math.Sqrt(total);
        }

        private float[] EnsureEmbeddingNorms()
        {
            float[]? cached = embeddingNorms;
            if (cached is not null) return cached;
            lock (gate)
            {
                if (embeddingNorms is not null) return embeddingNorms;
                QMat embedding = Model.Weights.Embedding;
                int rows = embedding.Rows;
                var norms = new float[rows];
                RunParallel(rows, (r0, r1) =>
                {
                    for (int r = r0; r < r1; r++) norms[r] = (float)RowNorm(embedding, r);
                });
                embeddingNorms = norms;
                return norms;
            }
        }

        private static double RowNorm(QMat matrix, int row)
        {
            ReadOnlySpan<sbyte> weights = matrix.Row(row);
            ReadOnlySpan<float> scales = matrix.RowScales(row);
            double total = 0;
            for (int g = 0; g < scales.Length; g++)
            {
                double group = 0;
                int start = g * QMat.GroupSize;
                for (int c = start; c < start + QMat.GroupSize; c++)
                {
                    double value = weights[c];
                    group += value * value;
                }
                double scale = scales[g];
                total += group * scale * scale;
            }
            return Math.Sqrt(total);
        }

        private float[] ExactScores(float[] focus)
        {
            QMat embedding = Model.Weights.Embedding;
            int rows = embedding.Rows;
            if (exactScores.Length < rows) exactScores = new float[rows];
            float[] scores = exactScores;
            RunParallel(rows, (r0, r1) =>
            {
                for (int r = r0; r < r1; r++)
                {
                    ReadOnlySpan<sbyte> row = embedding.Row(r);
                    ReadOnlySpan<float> scales = embedding.RowScales(r);
                    scores[r] = Kernels.SimdSupported ? Kernels.DotRowAvx2(row, scales, focus) : ScalarDot(row, scales, focus);
                }
            });
            return scores;
        }

        private IReadOnlyList<TokenSimilarity> TwoStage(int tokenId, float[] focus, float[] norms, float focusNorm, int topK, float minimumCosine)
        {
            QMat embedding = Model.Weights.Embedding;
            int rows = embedding.Rows;
            if (approximateScores.Length < rows) approximateScores = new float[rows];
            sbyte[] focusRaw = embedding.Row(tokenId).ToArray();
            var sign = new sbyte[embedding.Cols];
            int signSum = 0;
            for (int c = 0; c < sign.Length; c++)
            {
                sbyte value = focusRaw[c] >= 0 ? (sbyte)1 : (sbyte)-1;
                sign[c] = value;
                signSum += value;
            }
            float[] approximate = approximateScores;
            RunParallel(rows, (r0, r1) =>
            {
                for (int r = r0; r < r1; r++)
                {
                    ReadOnlySpan<sbyte> row = embedding.Row(r);
                    approximate[r] = Int8SignDot(row, sign, signSum);
                }
            });
            int limit = Math.Min(rows, Math.Max(topK, shortlistSize));
            List<int> shortlist = SelectShortlist(approximate, norms, limit);
            var heap = new PriorityQueue<int, (float Score, int NegId)>();
            foreach (int id in shortlist)
            {
                ReadOnlySpan<sbyte> row = embedding.Row(id);
                ReadOnlySpan<float> scales = embedding.RowScales(id);
                float dot = Kernels.SimdSupported ? Kernels.DotRowAvx2(row, scales, focus) : ScalarDot(row, scales, focus);
                float denominator = norms[id] * focusNorm;
                if (!(denominator > 0) || !float.IsFinite(denominator)) continue;
                float cosine = dot / denominator;
                if (!float.IsFinite(cosine) || cosine < minimumCosine) continue;
                Push(heap, id, cosine, topK);
            }
            return Materialize(heap);
        }

        private IReadOnlyList<TokenSimilarity> RankAll(float[] dots, float[] norms, float focusNorm, int topK, float minimumCosine)
        {
            var heap = new PriorityQueue<int, (float Score, int NegId)>();
            int vocab = Model.Weights.Config.Vocab;
            for (int id = 0; id < vocab; id++)
            {
                float denominator = norms[id] * focusNorm;
                if (!(denominator > 0) || !float.IsFinite(denominator)) continue;
                float cosine = dots[id] / denominator;
                if (!float.IsFinite(cosine) || cosine < minimumCosine) continue;
                Push(heap, id, cosine, topK);
            }
            return Materialize(heap);
        }

        private List<int> SelectShortlist(float[] approximate, float[] norms, int limit)
        {
            var heap = new PriorityQueue<int, (float Score, int NegId)>();
            for (int id = 0; id < approximate.Length; id++)
            {
                float denominator = norms[id];
                if (!(denominator > 0) || !float.IsFinite(denominator)) continue;
                Push(heap, id, approximate[id] / denominator, limit);
            }
            var result = new List<int>(heap.Count);
            while (heap.TryDequeue(out int id, out _)) result.Add(id);
            return result;
        }

        private static void Push(PriorityQueue<int, (float Score, int NegId)> heap, int id, float score, int limit)
        {
            (float Score, int NegId) priority = (score, -id);
            if (heap.Count < limit)
            {
                heap.Enqueue(id, priority);
                return;
            }
            if (heap.TryPeek(out _, out (float Score, int NegId) worst) && priority.CompareTo(worst) > 0)
            {
                heap.Enqueue(id, priority);
                heap.Dequeue();
            }
        }

        private IReadOnlyList<TokenSimilarity> Materialize(PriorityQueue<int, (float Score, int NegId)> heap)
        {
            var picked = new List<(int Id, float Cosine)>(heap.Count);
            while (heap.TryDequeue(out int id, out (float Score, int NegId) priority)) picked.Add((id, priority.Score));
            picked.Sort((a, b) =>
            {
                int byScore = b.Cosine.CompareTo(a.Cosine);
                return byScore != 0 ? byScore : a.Id.CompareTo(b.Id);
            });
            IReadOnlyList<string> tokens = Model.Vocab.Tokens;
            var result = new List<TokenSimilarity>(picked.Count);
            foreach ((int id, float cosine) in picked) result.Add(new TokenSimilarity(id, tokens[id], cosine));
            return result;
        }

        private static float[] DequantizedRow(QMat matrix, int row)
        {
            var result = new float[matrix.Cols];
            ReadOnlySpan<sbyte> weights = matrix.Row(row);
            ReadOnlySpan<float> scales = matrix.RowScales(row);
            for (int c = 0; c < result.Length; c++) result[c] = weights[c] * scales[c / QMat.GroupSize];
            return result;
        }

        private static float ScalarDot(ReadOnlySpan<sbyte> row, ReadOnlySpan<float> scales, ReadOnlySpan<float> x)
        {
            float total = 0f;
            for (int g = 0; g < scales.Length; g++)
            {
                float group = 0f;
                int start = g * QMat.GroupSize;
                for (int c = start; c < start + QMat.GroupSize; c++) group += row[c] * x[c];
                total += group * scales[g];
            }
            return total;
        }

        // Fast approximation of dot(row, focus) that keeps only the sign of each focus element. The row is shifted
        // into unsigned bytes (x ^ 0x80 == x + 128 modulo 256), so the hardware's unsigned-byte times signed-byte
        // multiply-add applies and pair sums stay inside int16. Subtracting 128 * sum(sign) restores the signed dot.
        private static int Int8SignDot(ReadOnlySpan<sbyte> row, ReadOnlySpan<sbyte> sign, int signSum)
        {
            int n = row.Length;
            if (!Avx2.IsSupported)
            {
                int scalar = 0;
                for (int c = 0; c < n; c++) scalar += row[c] * sign[c];
                return scalar;
            }
            ref byte left = ref Unsafe.As<sbyte, byte>(ref MemoryMarshal.GetReference(row));
            ref byte right = ref Unsafe.As<sbyte, byte>(ref MemoryMarshal.GetReference(sign));
            Vector256<byte> highBit = Vector256.Create((byte)0x80);
            Vector256<int> total = Vector256<int>.Zero;
            Vector256<short> ones = Vector256.Create((short)1);
            int i = 0;
            for (; i + 32 <= n; i += 32)
            {
                Vector256<byte> rowUnsigned = Vector256.LoadUnsafe(ref Unsafe.Add(ref left, i)) ^ highBit;
                Vector256<sbyte> signBytes = Vector256.LoadUnsafe(ref Unsafe.Add(ref right, i)).AsSByte();
                Vector256<short> pairs = Avx2.MultiplyAddAdjacent(rowUnsigned, signBytes);
                total = Avx2.Add(total, Avx2.MultiplyAddAdjacent(pairs, ones));
            }
            int sum = HorizontalSum(total);
            for (; i < n; i++) sum += (row[i] + 128) * sign[i];
            return sum - 128 * signSum;
        }

        private static int HorizontalSum(Vector256<int> value)
        {
            Vector128<int> sum = Sse2.Add(value.GetLower(), value.GetUpper());
            sum = Sse2.Add(sum, Sse2.ShiftRightLogical128BitLane(sum, 8));
            sum = Sse2.Add(sum, Sse2.ShiftRightLogical128BitLane(sum, 4));
            return sum.ToScalar();
        }

        private static void RunParallel(int count, Action<int, int> body)
        {
            int threads = Math.Min(Environment.ProcessorCount, 32);
            if (threads <= 1 || count < 1024)
            {
                body(0, count);
                return;
            }
            int block = (count + threads - 1) / threads;
            Parallel.For(0, threads, t =>
            {
                int start = t * block;
                int end = Math.Min(count, start + block);
                if (start < end) body(start, end);
            });
        }
    }
}
