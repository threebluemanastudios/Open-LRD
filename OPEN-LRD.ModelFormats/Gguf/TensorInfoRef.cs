using System;
using System.IO;

namespace OPEN_LRD.ModelFormats.Gguf
{
    /// <summary>Reads BF16 and F32 rows from a GGUF tensor. GGUF stores the innermost dimension first, so a row is contiguous.</summary>
    public sealed class TensorInfoRef
    {
        private readonly FileStream fs;
        private readonly long dataStart;

        /// <summary>Creates a row reader over an open file and one tensor.</summary>
        /// <param name="fs">Open file stream.</param>
        /// <param name="dataStart">Data-section start offset.</param>
        /// <param name="tensor">Tensor descriptor.</param>
        public TensorInfoRef(FileStream fs, long dataStart, GgufTensor tensor)
        {
            this.fs = fs;
            this.dataStart = dataStart;
            Tensor = tensor;
        }

        /// <summary>The tensor being read.</summary>
        public GgufTensor Tensor { get; }

        /// <summary>Reads one row of a BF16 tensor as float.</summary>
        /// <param name="row">Row index.</param>
        /// <param name="cols">Elements per row.</param>
        /// <param name="dst">Destination.</param>
        public void ReadBf16Row(int row, int cols, Span<float> dst)
        {
            if (Tensor.GgmlType != 30) throw new InvalidDataException($"'{Tensor.Name}' is not BF16.");
            byte[] raw = new byte[cols * 2];
            fs.Position = dataStart + (long)Tensor.Offset + (long)row * cols * 2;
            fs.ReadExactly(raw);
            for (int c = 0; c < cols; c++)
            {
                uint bits = (uint)(raw[2 * c] | (raw[2 * c + 1] << 8)) << 16;
                dst[c] = BitConverter.Int32BitsToSingle((int)bits);
            }
        }

        /// <summary>Reads a one-dimensional F32 tensor.</summary>
        /// <param name="count">Expected element count.</param>
        public float[] ReadF32(int count)
        {
            if (Tensor.GgmlType != 0) throw new InvalidDataException($"'{Tensor.Name}' is not F32.");
            if (Tensor.Dims.Length != 1 || (int)Tensor.Dims[0] != count) throw new InvalidDataException($"'{Tensor.Name}' has the wrong length.");
            byte[] raw = new byte[count * 4];
            fs.Position = dataStart + (long)Tensor.Offset;
            fs.ReadExactly(raw);
            var f = new float[count];
            Buffer.BlockCopy(raw, 0, f, 0, raw.Length);
            return f;
        }
    }
}
