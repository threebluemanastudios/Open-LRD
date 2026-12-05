using System;
using System.Collections.Generic;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.SmokeTests
{
    // Step 7.1 item 3 and Step 7.4: the zero-copy ModelWeightInspector.
    internal static class ModelWeightInspectorTests
    {
        public static void RunAll()
        {
            Program.Run("ModelWeightInspector: cosine ranking matches a float64 reference and is deterministic", TestSimilarity);
            Program.Run("ModelWeightInspector: two-stage fallback stays exact over the shortlist", TestTwoStage);
            Program.Run("ModelWeightInspector: tensor and LoRA summaries match known shapes", TestTensorStatistics);
            Program.Run("ModelWeightInspector: per-token projection norms match a scalar reference", TestProjectionNorms);
        }

        private static readonly string SyntheticSha = new string('a', 64);

        private static ModelConfig Shape() =>
            new ModelConfig(Hidden: 64, Layers: 2, Heads: 4, KvHeads: 2, HeadDim: 16, Ffn: 64, Vocab: 512, MaxSeq: 16, RotaryDims: 8);

        private static WeightModel MakeModel(ModelConfig cfg, int seed)
        {
            DecoderWeights weights = DecoderWeights.Random(cfg, new Random(seed));
            return new WeightModel(weights, MakeVocab(cfg.Vocab),
                new WeightSource("synthetic.gguf", SyntheticSha, "test", "synthetic"), SyntheticSha);
        }

        private static VocabData MakeVocab(int count)
        {
            var tokens = new List<string>(count);
            for (int b = 0; b < 256; b++) tokens.Add(ByteLevelTokenizer.ByteToken((byte)b));
            while (tokens.Count < count) tokens.Add("<extra" + tokens.Count + ">");
            return new VocabData(tokens, Array.Empty<(string, string)>(), bos: -1, eos: -1, pad: -1, unk: -1);
        }

        private static void TestSimilarity()
        {
            ModelConfig cfg = Shape();
            WeightModel model = MakeModel(cfg, 11);
            var inspector = new ModelWeightInspector(model);
            int token = 37;
            IReadOnlyList<TokenSimilarity> result = inspector.FindSimilarTokens(token, topK: 10, minimumCosine: -2f);
            Program.Assert(result.Count == 10, "top-10 neighbors are returned");
            Program.Assert(result[0].TokenId == token, "the query token ranks first");
            Program.AssertEqual(result[0].Cosine, 1.0, "self cosine is one", 1e-5);
            Program.Assert(!inspector.LastScanUsedFallback, "the small exact scan uses the exact path");

            List<(int Id, double Cosine)> reference = ReferenceTopK(model.Weights.Embedding, token, 10);
            for (int i = 0; i < reference.Count; i++)
            {
                Program.Assert(result[i].TokenId == reference[i].Id, $"rank {i} matches the float64 reference");
                Program.AssertEqual(result[i].Cosine, reference[i].Cosine, $"rank {i} cosine matches the float64 reference", 1e-5);
                Program.Assert(result[i].Token == model.Vocab.Tokens[result[i].TokenId], "the raw token string is exposed");
                if (i > 0) Program.Assert(result[i - 1].Cosine >= result[i].Cosine, "results are sorted by descending cosine");
            }

            IReadOnlyList<TokenSimilarity> again = inspector.FindSimilarTokens(token, topK: 10, minimumCosine: -2f);
            for (int i = 0; i < result.Count; i++)
            {
                Program.Assert(again[i].TokenId == result[i].TokenId, "repeated calls return the same ids");
                Program.Assert(BitConverter.SingleToInt32Bits(again[i].Cosine) == BitConverter.SingleToInt32Bits(result[i].Cosine),
                    "repeated calls return bit-identical cosines");
            }

            IReadOnlyList<TokenSimilarity> filtered = inspector.FindSimilarTokens(token, topK: 5, minimumCosine: 0.99f);
            Program.Assert(filtered.Count > 0 && filtered.Count <= 5, "the threshold caps the result count");
            foreach (TokenSimilarity item in filtered) Program.Assert(item.Cosine >= 0.99f, "every result meets the threshold");

            AssertThrows<ArgumentOutOfRangeException>(() => inspector.FindSimilarTokens(-1), "negative token id is refused");
            AssertThrows<ArgumentOutOfRangeException>(() => inspector.FindSimilarTokens(cfg.Vocab), "token id at the vocabulary end is refused");
            AssertThrows<ArgumentOutOfRangeException>(() => inspector.FindSimilarTokens(token, topK: 0), "zero topK is refused");
            AssertThrows<ArgumentException>(() => inspector.FindSimilarTokens(token, topK: 5, float.NaN), "NaN threshold is refused");
            Program.AssertEqual(inspector.EmbeddingNorm(token), ReferenceNorm(model.Weights.Embedding, token),
                "cached embedding norm matches the dequantized row", 1e-5);
        }

        private static void TestTwoStage()
        {
            ModelConfig cfg = Shape();
            WeightModel model = MakeModel(cfg, 19);
            int token = 61;
            List<(int Id, double Cosine)> reference = ReferenceTopK(model.Weights.Embedding, token, 10);

            var full = new ModelWeightInspector(model, exactScanBudget: TimeSpan.Zero, shortlistSize: 10_000);
            IReadOnlyList<TokenSimilarity> all = full.FindSimilarTokens(token, topK: 10, minimumCosine: -2f);
            Program.Assert(full.LastScanUsedFallback, "a zero budget forces the two-stage path");
            Program.Assert(all.Count == reference.Count, "the shortlist covers the whole vocabulary");
            for (int i = 0; i < reference.Count; i++)
            {
                Program.Assert(all[i].TokenId == reference[i].Id, $"two-stage rank {i} is exact");
                Program.AssertEqual(all[i].Cosine, reference[i].Cosine, $"two-stage rank {i} cosine is exact", 1e-5);
            }

            var limited = new ModelWeightInspector(model, exactScanBudget: TimeSpan.Zero, shortlistSize: 64);
            IReadOnlyList<TokenSimilarity> picked = limited.FindSimilarTokens(token, topK: 5, minimumCosine: -2f);
            Program.Assert(picked.Count == 5, "the limited shortlist still fills topK");
            foreach (TokenSimilarity item in picked)
            {
                double expected = ReferenceCosine(model.Weights.Embedding, token, item.TokenId);
                Program.AssertEqual(item.Cosine, expected, "a shortlisted cosine is exact", 1e-5);
            }
            IReadOnlyList<TokenSimilarity> repeated = limited.FindSimilarTokens(token, topK: 5, minimumCosine: -2f);
            for (int i = 0; i < picked.Count; i++) Program.Assert(repeated[i].TokenId == picked[i].TokenId,
                "the limited shortlist ranking is deterministic");
        }

        private static void TestTensorStatistics()
        {
            ModelConfig cfg = Shape();
            WeightModel model = MakeModel(cfg, 23);
            var inspector = new ModelWeightInspector(model);
            IReadOnlyList<TensorStatistics> tensors = inspector.Tensors;
            Program.Assert(tensors.Count == 9 * cfg.Layers + 2, "one summary per tensor in the A1.2 plan");

            TensorStatistics query = tensors[0];
            Program.Assert(query.Name == "blk.0.attn_q" && query.Kind == "int8", "the first tensor is the query projection");
            Program.Assert(query.Rows == cfg.Hidden && query.Cols == cfg.Hidden, "the query shape matches the config");
            Program.Assert(query.ParameterCount == (long)cfg.Hidden * cfg.Hidden, "the parameter count matches the shape");
            Program.Assert(query.PayloadBytes == query.ParameterCount + (long)cfg.Hidden * (cfg.Hidden / QMat.GroupSize) * 4,
                "the payload size includes the group scales");
            (double rms, float min, float max, float mean) = ReferenceStats(model.Weights.Wq[0]);
            Program.AssertEqual(query.Rms, rms, "query RMS matches the reference", 1e-9);
            Program.AssertEqual(query.MinimumScale, min, "minimum group scale matches the reference", 1e-9);
            Program.AssertEqual(query.MaximumScale, max, "maximum group scale matches the reference", 1e-9);
            Program.AssertEqual(query.MeanScale, mean, "mean group scale matches the reference", 1e-9);
            Program.Assert(!query.HasLora && query.LoraANorm == 0 && query.LoraBNorm == 0, "an unattached adapter reports no LoRA");

            TensorStatistics attentionNorm = tensors[7];
            Program.Assert(attentionNorm.Name == "blk.0.attn_norm" && attentionNorm.Kind == "f32", "norms are reported as f32 vectors");
            Program.Assert(attentionNorm.Rows == 1 && attentionNorm.Cols == cfg.Hidden, "a norm vector has a one-row shape");
            Program.AssertEqual(attentionNorm.Rms, 1.0, "the default norm gains are ones", 1e-12);
            Program.Assert(attentionNorm.PayloadBytes == (long)cfg.Hidden * 4, "the norm payload is one float per width");

            TensorStatistics embedding = tensors[^2];
            Program.Assert(embedding.Name == "token_embd" && embedding.Rows == cfg.Vocab && embedding.Cols == cfg.Hidden,
                "the tied embedding is the second-to-last tensor");
            Program.Assert(tensors[^1].Name == "output_norm" && tensors[^1].Kind == "f32", "the final norm is last");

            int rank = 2;
            float[] a = new float[rank * cfg.Hidden];
            float[] b = new float[cfg.Hidden * rank];
            for (int i = 0; i < a.Length; i++) a[i] = 0.01f * (i + 1);
            for (int i = 0; i < b.Length; i++) b[i] = 0.02f * (i + 1);
            var adapter = new LoraAdapter(model.FileSha256, rank, alpha: 1f);
            adapter.SetTarget(0, LoraAdapter.Kind.Q, a, b);
            var withLora = new ModelWeightInspector(model, adapter);
            IReadOnlyList<TensorStatistics> adapted = withLora.Tensors;
            Program.Assert(adapted[0].HasLora, "the query tensor reports its adapter");
            Program.AssertEqual(adapted[0].LoraANorm, Frobenius(a), "the A Frobenius norm matches", 1e-9);
            Program.AssertEqual(adapted[0].LoraBNorm, Frobenius(b), "the B Frobenius norm matches", 1e-9);
            Program.Assert(!adapted[1].HasLora, "the key tensor has no adapter");

            var wrongBase = new LoraAdapter(new string('b', 64), 2, 1f);
            wrongBase.SetTarget(0, LoraAdapter.Kind.Q, a, b);
            AssertThrows<ArgumentException>(() => new ModelWeightInspector(model, wrongBase), "an adapter bound to another base is refused");
        }

        private static void TestProjectionNorms()
        {
            ModelConfig cfg = Shape();
            WeightModel model = MakeModel(cfg, 29);
            var inspector = new ModelWeightInspector(model);
            int token = 5;
            IReadOnlyList<ProjectionNorm> norms = inspector.ProjectionNorms(token);
            Program.Assert(norms.Count == cfg.Layers * 6, "six embedding projections per layer");
            Program.Assert(norms[0].Name == "blk.0.attn_q", "the first projection is the layer query");
            Program.Assert(norms[5].Name == "blk.0.ffn_up", "the sixth projection is the layer up projection");
            Program.Assert(norms[6].Name == "blk.1.attn_q", "the next layer follows");

            double[] focus = DequantizeRow(model.Weights.Embedding, token);
            Program.AssertEqual(norms[0].L2Norm, ReferenceProjectionNorm(model.Weights.Wq[0], focus),
                "the query projection norm matches the scalar reference", 1e-5);
            Program.AssertEqual(norms[2].L2Norm, ReferenceProjectionNorm(model.Weights.Wv[0], focus),
                "the value projection norm matches the scalar reference", 1e-5);
            Program.AssertEqual(inspector.EmbeddingNorm(token), Math.Sqrt(Dot(focus, focus)),
                "the embedding norm matches the dequantized row", 1e-5);
        }

        private static List<(int Id, double Cosine)> ReferenceTopK(QMat embedding, int tokenId, int topK)
        {
            var scored = new List<(int Id, double Cosine)>(embedding.Rows);
            for (int r = 0; r < embedding.Rows; r++) scored.Add((r, ReferenceCosine(embedding, tokenId, r)));
            scored.Sort((a, b) =>
            {
                int byScore = b.Cosine.CompareTo(a.Cosine);
                return byScore != 0 ? byScore : a.Id.CompareTo(b.Id);
            });
            if (scored.Count > topK) scored.RemoveRange(topK, scored.Count - topK);
            return scored;
        }

        private static double ReferenceCosine(QMat embedding, int left, int right)
        {
            double[] a = DequantizeRow(embedding, left);
            double[] b = DequantizeRow(embedding, right);
            double denominator = Math.Sqrt(Dot(a, a)) * Math.Sqrt(Dot(b, b));
            return denominator > 0 ? Dot(a, b) / denominator : 0;
        }

        private static double ReferenceNorm(QMat embedding, int row)
        {
            double[] values = DequantizeRow(embedding, row);
            return Math.Sqrt(Dot(values, values));
        }

        private static double[] DequantizeRow(QMat matrix, int row)
        {
            var result = new double[matrix.Cols];
            ReadOnlySpan<sbyte> weights = matrix.Row(row);
            ReadOnlySpan<float> scales = matrix.RowScales(row);
            for (int c = 0; c < result.Length; c++) result[c] = weights[c] * (double)scales[c / QMat.GroupSize];
            return result;
        }

        private static double Dot(double[] a, double[] b)
        {
            double total = 0;
            for (int i = 0; i < a.Length; i++) total += a[i] * b[i];
            return total;
        }

        private static (double Rms, float Min, float Max, float Mean) ReferenceStats(QMat matrix)
        {
            double sumSquares = 0;
            double scaleSum = 0;
            long scaleCount = 0;
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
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
                    int start = g * QMat.GroupSize;
                    for (int c = start; c < start + QMat.GroupSize; c++)
                    {
                        double value = row[c] * (double)scale;
                        sumSquares += value * value;
                    }
                }
            }
            double rms = Math.Sqrt(sumSquares / ((long)matrix.Rows * matrix.Cols));
            return (rms, min, max, (float)(scaleSum / scaleCount));
        }

        private static double ReferenceProjectionNorm(QMat matrix, double[] input)
        {
            double total = 0;
            for (int r = 0; r < matrix.Rows; r++)
            {
                ReadOnlySpan<sbyte> row = matrix.Row(r);
                ReadOnlySpan<float> scales = matrix.RowScales(r);
                double dot = 0;
                for (int g = 0; g < scales.Length; g++)
                {
                    double group = 0;
                    int start = g * QMat.GroupSize;
                    for (int c = start; c < start + QMat.GroupSize; c++) group += row[c] * input[c];
                    dot += group * scales[g];
                }
                total += dot * dot;
            }
            return Math.Sqrt(total);
        }

        private static double Frobenius(float[] values)
        {
            double total = 0;
            foreach (float value in values) total += (double)value * value;
            return Math.Sqrt(total);
        }

        private static void AssertThrows<T>(Action action, string message) where T : Exception
        {
            try
            {
                action();
            }
            catch (T)
            {
                return;
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException($"{message}: expected {typeof(T).Name}, got {exception.GetType().Name}");
            }
            throw new InvalidOperationException($"{message}: no exception was thrown");
        }
    }
}
