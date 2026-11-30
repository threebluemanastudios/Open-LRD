using System;

namespace OPEN_LRD.Reasoning.Inference
{
    /// <summary>
    /// Row-major int8 matrix with one float scale per group of <see cref="GroupSize"/> columns (D22).
    /// Dequantized value = W[r,c] * Scale[r, c / GroupSize]. Column count must be a multiple of <see cref="GroupSize"/>.
    /// </summary>
    public sealed class QMat
    {
        /// <summary>Columns per quantization group (D22).</summary>
        public const int GroupSize = 128;

        /// <summary>Creates a matrix from existing storage. Arrays are not copied.</summary>
        /// <param name="rows">Row count, positive.</param>
        /// <param name="cols">Column count, positive and a multiple of <see cref="GroupSize"/>.</param>
        /// <param name="w">Row-major weights, length rows * cols.</param>
        /// <param name="scale">Group scales, row-major, length rows * (cols / GroupSize).</param>
        public QMat(int rows, int cols, sbyte[] w, float[] scale) : this(rows, cols, w, scale, 0)
        {
            if (w.Length != (long)rows * cols) throw new ArgumentException("Weight length must be rows * cols.", nameof(w));
            if (scale.Length != (long)rows * (cols / GroupSize)) throw new ArgumentException("Scale length must be rows * (cols / GroupSize).", nameof(scale));
        }

        private QMat(int rows, int cols, sbyte[] w, float[] scale, int rowBase)
        {
            if (rows < 1 || cols < 1) throw new ArgumentOutOfRangeException(nameof(rows), "Dimensions must be positive.");
            if (cols % GroupSize != 0) throw new ArgumentException($"Column count must be a multiple of {GroupSize}.", nameof(cols));
            Groups = cols / GroupSize;
            if (w is null || rowBase < 0 || (long)(rowBase + rows) * cols > w.Length) throw new ArgumentException("Weight length must hold rows * cols.", nameof(w));
            if (scale is null || (long)(rowBase + rows) * Groups > scale.Length) throw new ArgumentException("Scale length must be rows * (cols / GroupSize).", nameof(scale));
            Rows = rows;
            Cols = cols;
            W = w;
            Scale = scale;
            RowBase = rowBase;
        }

        /// <summary>First row of this matrix within <see cref="W"/> and <see cref="Scale"/> (non-zero for views).</summary>
        public int RowBase { get; }

        /// <summary>
        /// Returns a view of rows [start, start + count) of this matrix. The view shares storage, so no weights are copied.
        /// Used to expose fused matrices under their original names.
        /// </summary>
        public QMat RowSlice(int start, int count)
        {
            if (start < 0 || count < 1 || start + count > Rows) throw new ArgumentOutOfRangeException(nameof(start));
            return new QMat(count, Cols, W, Scale, RowBase + start);
        }

        /// <summary>
        /// Stacks matrices with the same column count into one matrix (copies the weights and scales once).
        /// Row r of each part gives the same products as before, so fused and separate results are bit-identical.
        /// </summary>
        public static QMat Stack(params QMat[] parts)
        {
            if (parts is null || parts.Length == 0) throw new ArgumentException("No matrices to stack.", nameof(parts));
            int cols = parts[0].Cols, rows = 0;
            foreach (QMat p in parts)
            {
                if (p.Cols != cols) throw new ArgumentException("All parts must have the same column count.", nameof(parts));
                rows += p.Rows;
            }
            int groups = cols / GroupSize;
            sbyte[] w = new sbyte[(long)rows * cols];
            float[] sc = new float[(long)rows * groups];
            int r0 = 0;
            foreach (QMat p in parts)
            {
                Array.Copy(p.W, p.RowBase * (long)cols, w, (long)r0 * cols, (long)p.Rows * cols);
                Array.Copy(p.Scale, p.RowBase * (long)groups, sc, (long)r0 * groups, (long)p.Rows * groups);
                r0 += p.Rows;
            }
            return new QMat(rows, cols, w, sc);
        }

        /// <summary>Row count.</summary>
        public int Rows { get; }

        /// <summary>Column count.</summary>
        public int Cols { get; }

        /// <summary>Quantization groups per row (Cols / GroupSize).</summary>
        public int Groups { get; }

        /// <summary>Row-major int8 weights of the whole storage. For a view, use <see cref="Row"/>, not indexing W directly.</summary>
        public sbyte[] W { get; }

        /// <summary>Group scales, row-major: Scale[r * Groups + g].</summary>
        public float[] Scale { get; }

        /// <summary>Returns row <paramref name="r"/> as a span over the weights.</summary>
        /// <param name="r">Row index.</param>
        public ReadOnlySpan<sbyte> Row(int r) => W.AsSpan((RowBase + r) * Cols, Cols);

        /// <summary>Returns the scales of row <paramref name="r"/>, one per group.</summary>
        /// <param name="r">Row index.</param>
        public ReadOnlySpan<float> RowScales(int r) => Scale.AsSpan((RowBase + r) * Groups, Groups);

        /// <summary>Creates a matrix with random int8 weights in [-127, 127] and group scales in [0.0005, 0.0025).</summary>
        /// <param name="rows">Row count.</param>
        /// <param name="cols">Column count, a multiple of <see cref="GroupSize"/>.</param>
        /// <param name="rng">Random source (seeded by the caller for reproducibility).</param>
        public static QMat Random(int rows, int cols, Random rng)
        {
            if (cols % GroupSize != 0) throw new ArgumentException($"Column count must be a multiple of {GroupSize}.", nameof(cols));
            sbyte[] w = new sbyte[(long)rows * cols];
            for (int i = 0; i < w.Length; i++) w[i] = (sbyte)rng.Next(-127, 128);
            float[] s = new float[(long)rows * (cols / GroupSize)];
            for (int i = 0; i < s.Length; i++) s[i] = (float)(rng.NextDouble() * 0.002 + 0.0005);
            return new QMat(rows, cols, w, s);
        }
    }
}
