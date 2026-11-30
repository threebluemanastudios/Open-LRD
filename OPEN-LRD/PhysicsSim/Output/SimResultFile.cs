using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace OPEN_LRD.PhysicsSim.Output
{
    /// <summary>A table of simulation results: named columns and rows of float64 values.</summary>
    public sealed class SimResultTable
    {
        /// <summary>Creates a table.</summary>
        /// <param name="columns">Column names.</param>
        /// <param name="rows">Rows. Each row has one value per column.</param>
        public SimResultTable(IReadOnlyList<string> columns, IReadOnlyList<double[]> rows)
        {
            Columns = columns;
            Rows = rows;
        }

        /// <summary>Column names.</summary>
        public IReadOnlyList<string> Columns { get; }

        /// <summary>Rows of values.</summary>
        public IReadOnlyList<double[]> Rows { get; }
    }

    /// <summary>
    /// Writes and reads simulation result files. Writes go to a temporary file in the target directory,
    /// then replace the target, so a reader never sees a partial file.
    /// </summary>
    public static class SimResultFile
    {
        /// <summary>Magic bytes that start every binary result file.</summary>
        public static readonly byte[] BinaryMagic = Encoding.ASCII.GetBytes("LRDSIM01");

        /// <summary>Binary format version.</summary>
        public const uint BinaryVersion = 1;

        /// <summary>Maximum number of columns accepted when reading.</summary>
        public const int MaxColumns = 1024;

        /// <summary>Writes a CSV file atomically. Values use the round-trip format.</summary>
        /// <param name="path">Target path.</param>
        /// <param name="table">Table to write.</param>
        public static void WriteCsv(string path, SimResultTable table)
        {
            Validate(table);
            WriteAtomic(path, stream =>
            {
                using StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\n" };
                writer.WriteLine(string.Join(",", table.Columns));
                foreach (double[] row in table.Rows)
                {
                    for (int c = 0; c < row.Length; c++)
                    {
                        if (c > 0) writer.Write(',');
                        writer.Write(row[c].ToString("R", CultureInfo.InvariantCulture));
                    }
                    writer.WriteLine();
                }
            });
        }

        /// <summary>
        /// Writes a binary file atomically. Layout: 8-byte magic, uint32 version, uint32 column count,
        /// uint64 row count, one length-prefixed UTF-8 name per column, then row-major little-endian float64 values.
        /// </summary>
        /// <param name="path">Target path.</param>
        /// <param name="table">Table to write.</param>
        public static void WriteBinary(string path, SimResultTable table)
        {
            Validate(table);
            WriteAtomic(path, stream =>
            {
                using BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
                writer.Write(BinaryMagic);
                writer.Write(BinaryVersion);
                writer.Write((uint)table.Columns.Count);
                writer.Write((ulong)table.Rows.Count);
                foreach (string name in table.Columns) writer.Write(name);
                foreach (double[] row in table.Rows)
                    foreach (double value in row) writer.Write(value);
            });
        }

        /// <summary>Reads a CSV file written by <see cref="WriteCsv"/>.</summary>
        /// <param name="path">Source path.</param>
        /// <returns>The table.</returns>
        public static SimResultTable ReadCsv(string path)
        {
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            if (lines.Length == 0) throw new InvalidDataException("CSV result file is empty.");
            string[] columns = lines[0].Split(',');
            List<double[]> rows = new List<double[]>(lines.Length - 1);
            for (int i = 1; i < lines.Length; i++)
            {
                string[] parts = lines[i].Split(',');
                if (parts.Length != columns.Length) throw new InvalidDataException($"CSV row {i} has {parts.Length} values, expected {columns.Length}.");
                double[] row = new double[parts.Length];
                for (int c = 0; c < parts.Length; c++)
                    row[c] = double.Parse(parts[c], NumberStyles.Float, CultureInfo.InvariantCulture);
                rows.Add(row);
            }
            return new SimResultTable(columns, rows);
        }

        /// <summary>Reads a binary file written by <see cref="WriteBinary"/>. Rejects bad magic, versions, and truncated data.</summary>
        /// <param name="path">Source path.</param>
        /// <returns>The table.</returns>
        public static SimResultTable ReadBinary(string path)
        {
            using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            byte[] magic = reader.ReadBytes(BinaryMagic.Length);
            if (!magic.AsSpan().SequenceEqual(BinaryMagic)) throw new InvalidDataException("Bad magic in binary result file.");
            uint version = reader.ReadUInt32();
            if (version != BinaryVersion) throw new InvalidDataException($"Unsupported binary result version {version}.");
            uint columnCount = reader.ReadUInt32();
            if (columnCount == 0 || columnCount > MaxColumns) throw new InvalidDataException("Column count out of range.");
            ulong rowCount = reader.ReadUInt64();

            string[] columns = new string[columnCount];
            for (int c = 0; c < columns.Length; c++) columns[c] = reader.ReadString();

            ulong bytesPerRow = (ulong)columnCount * sizeof(double);
            ulong maxRows = (ulong)long.MaxValue / bytesPerRow;
            ulong remaining = (ulong)(stream.Length - stream.Position);
            if (rowCount > maxRows || remaining != rowCount * bytesPerRow)
                throw new InvalidDataException("Binary result file is truncated or has trailing data.");

            List<double[]> rows = new List<double[]>((int)rowCount);
            for (ulong r = 0; r < rowCount; r++)
            {
                double[] row = new double[columnCount];
                for (int c = 0; c < row.Length; c++) row[c] = reader.ReadDouble();
                rows.Add(row);
            }
            return new SimResultTable(columns, rows);
        }

        private static void Validate(SimResultTable table)
        {
            if (table is null) throw new ArgumentNullException(nameof(table));
            if (table.Columns.Count == 0 || table.Columns.Count > MaxColumns)
                throw new ArgumentException("Table must have between 1 and 1024 columns.", nameof(table));
            foreach (double[] row in table.Rows)
                if (row.Length != table.Columns.Count)
                    throw new ArgumentException("Every row must have one value per column.", nameof(table));
        }

        /// <summary>Writes through a temporary file in the target directory, then replaces the target.</summary>
        /// <param name="path">Target path. Its directory must exist.</param>
        /// <param name="write">Writes the content to the stream.</param>
        public static void WriteAtomic(string path, Action<Stream> write)
        {
            string fullPath = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(fullPath)
                ?? throw new ArgumentException("Path has no directory.", nameof(path));
            string temp = Path.Combine(directory, "." + Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    write(stream);
                    stream.Flush(true);
                }
                File.Move(temp, fullPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
