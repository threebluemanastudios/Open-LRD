using System;
using System.IO;

namespace OPEN_LRD.ModelFormats.Gguf
{
    /// <summary>
    /// Streams tensor payloads from a GGUF file and decodes them to floats through <see cref="GgmlBlockDecoder"/>.
    /// GGUF stores the innermost dimension first, so one row is contiguous.
    /// </summary>
    public sealed class GgufTensorReader : IDisposable
    {
        private readonly FileStream stream;
        private readonly long dataStart;

        private GgufTensorReader(FileStream stream, long dataStart)
        {
            this.stream = stream;
            this.dataStart = dataStart;
        }

        /// <summary>Opens a reader over a file and its already-parsed header.</summary>
        /// <param name="path">Path to the GGUF file.</param>
        /// <param name="header">Header returned by <see cref="GgufReader.Read"/>.</param>
        public static GgufTensorReader Open(string path, GgufHeader header)
        {
            ArgumentNullException.ThrowIfNull(header);
            FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            return new GgufTensorReader(fs, header.DataStart);
        }

        /// <summary>Number of floats in one row.</summary>
        /// <param name="tensor">Tensor descriptor.</param>
        public static long RowElements(GgufTensor tensor)
        {
            ArgumentNullException.ThrowIfNull(tensor);
            if (tensor.Dims.Length == 0) throw new ModelFormatException($"Tensor '{tensor.Name}' has no dimensions.");
            return checked((long)tensor.Dims[0]);
        }

        /// <summary>Number of rows (product of all dimensions after the innermost).</summary>
        /// <param name="tensor">Tensor descriptor.</param>
        public static long RowCount(GgufTensor tensor)
        {
            ArgumentNullException.ThrowIfNull(tensor);
            long rows = 1;
            for (int i = 1; i < tensor.Dims.Length; i++) rows = checked(rows * (long)tensor.Dims[i]);
            return rows;
        }

        /// <summary>Reads one row and decodes it to floats.</summary>
        /// <param name="tensor">Tensor descriptor.</param>
        /// <param name="row">Row index.</param>
        /// <param name="destination">Destination; must hold at least <see cref="RowElements"/> floats.</param>
        /// <exception cref="ModelFormatException">The tensor or row is invalid.</exception>
        public void ReadRow(GgufTensor tensor, int row, Span<float> destination)
        {
            ReadRows(tensor, row, 1, destination);
        }

        /// <summary>Reads a contiguous run of rows and decodes them to floats.</summary>
        /// <param name="tensor">Tensor descriptor.</param>
        /// <param name="startRow">First row index.</param>
        /// <param name="count">Number of rows.</param>
        /// <param name="destination">Destination; must hold at least count times <see cref="RowElements"/> floats.</param>
        /// <exception cref="ModelFormatException">The tensor or row range is invalid.</exception>
        public void ReadRows(GgufTensor tensor, int startRow, int count, Span<float> destination)
        {
            ArgumentNullException.ThrowIfNull(tensor);
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            Geometry(tensor, out int blockElements, out int blockBytes);
            long rowElements = RowElements(tensor);
            long rowCount = RowCount(tensor);
            if (startRow < 0 || count < 0 || (long)startRow + count > rowCount)
                throw new ModelFormatException($"Tensor '{tensor.Name}' row range [{startRow}, {startRow + count}) is outside {rowCount} rows.");
            if (rowElements % blockElements != 0)
                throw new ModelFormatException($"Tensor '{tensor.Name}' row length is not a multiple of its block size.");
            if (destination.Length < checked((long)count * rowElements))
                throw new ModelFormatException($"Destination is too small for {count} rows of tensor '{tensor.Name}'.");

            long blocksPerRow = rowElements / blockElements;
            long bytesPerRow = blocksPerRow * blockBytes;
            long baseOffset = dataStart + checked((long)tensor.Offset) + (long)startRow * bytesPerRow;
            int totalBytes = checked((int)((long)count * bytesPerRow));
            byte[] raw = new byte[totalBytes];
            ReadExactly(baseOffset, raw);

            int outIndex = 0;
            int rawIndex = 0;
            for (int r = 0; r < count; r++)
            {
                for (long block = 0; block < blocksPerRow; block++)
                {
                    Span<byte> blockSpan = raw.AsSpan(rawIndex, blockBytes);
                    Span<float> outSpan = destination.Slice(outIndex, blockElements);
                    GgmlBlockDecoder.Decode(tensor.GgmlType, blockSpan, outSpan);
                    rawIndex += blockBytes;
                    outIndex += blockElements;
                }
            }
        }

        /// <summary>Reads a range of elements starting at an arbitrary element offset.</summary>
        /// <param name="tensor">Tensor descriptor.</param>
        /// <param name="elementOffset">Zero-based element offset.</param>
        /// <param name="destination">Destination floats.</param>
        /// <exception cref="ModelFormatException">The tensor or range is invalid.</exception>
        public void ReadElements(GgufTensor tensor, long elementOffset, Span<float> destination)
        {
            ArgumentNullException.ThrowIfNull(tensor);
            Geometry(tensor, out int blockElements, out int blockBytes);
            ulong total = tensor.Elements;
            if (elementOffset < 0 || (ulong)elementOffset > total || (ulong)destination.Length > total - (ulong)elementOffset)
                throw new ModelFormatException($"Tensor '{tensor.Name}' element range is outside {total} elements.");

            long firstBlock = elementOffset / blockElements;
            long lastBlock = (elementOffset + destination.Length - 1) / blockElements;
            byte[] raw = new byte[blockBytes];
            float[] decoded = new float[blockElements];
            for (long block = firstBlock; block <= lastBlock; block++)
            {
                long blockStart = block * blockElements;
                ReadExactly(dataStart + checked((long)tensor.Offset) + block * blockBytes, raw);
                GgmlBlockDecoder.Decode(tensor.GgmlType, raw, decoded);
                long from = Math.Max(elementOffset, blockStart);
                long to = Math.Min(elementOffset + destination.Length, blockStart + blockElements);
                for (long e = from; e < to; e++)
                    destination[(int)(e - elementOffset)] = decoded[e - blockStart];
            }
        }

        /// <summary>Closes the underlying file.</summary>
        public void Dispose() => stream.Dispose();

        private static void Geometry(GgufTensor tensor, out int blockElements, out int blockBytes)
        {
            if (tensor.Bytes is null || !GgmlType.TryGetBlock(tensor.GgmlType, out blockElements, out blockBytes))
                throw new ModelFormatException($"Tensor '{tensor.Name}' has an unsupported GGML type {tensor.GgmlType}.");
        }

        private void ReadExactly(long offset, byte[] buffer)
        {
            stream.Position = offset;
            int read = 0;
            while (read < buffer.Length)
            {
                int n = stream.Read(buffer, read, buffer.Length - read);
                if (n <= 0) throw new ModelFormatException("Tensor payload is truncated.");
                read += n;
            }
        }
    }
}
