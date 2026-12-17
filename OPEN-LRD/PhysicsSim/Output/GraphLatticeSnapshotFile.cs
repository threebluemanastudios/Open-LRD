using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using OPEN_LRD.PhysicsSim.Headless;

namespace OPEN_LRD.PhysicsSim.Output
{
    /// <summary>
    /// Streaming binary snapshot/replay writer and reader for graph-lattice runs. Files are written through a
    /// temporary file and atomically replace the target on <see cref="GraphLatticeSnapshotWriter.Complete"/>.
    /// Format v2 header: 8-byte magic, uint32 version, uint32 node count, uint32 edge count, uint32 dimension,
    /// uint32 layout dimension, uint64 seed, uint64 snapshot count, int32 edge A/B tables, and layout positions;
    /// then per snapshot: int64 tick, float64 time, seven float64 diagnostics values, int32 active count,
    /// node states, saturations, dominant components, edge costs, and edge fluxes.
    /// </summary>
    public static class GraphLatticeSnapshotFile
    {
        /// <summary>Magic bytes that start every snapshot file.</summary>
        public static readonly byte[] BinaryMagic = Encoding.ASCII.GetBytes("LRDGLS01");

        /// <summary>Binary snapshot format version.</summary>
        public const uint BinaryVersion = 2;

        /// <summary>Maximum nodes accepted when reading a snapshot file.</summary>
        public const int MaxSnapshotNodes = SimLimits.MaxGraphNodes;

        /// <summary>Maximum edges accepted when reading a snapshot file.</summary>
        public const int MaxSnapshotEdges = 10_000_000;

        /// <summary>Maximum node vector dimension accepted when reading a snapshot file.</summary>
        public const int MaxSnapshotDimension = SimLimits.MaxDimensions;

        /// <summary>Maximum layout coordinate dimension accepted when reading a snapshot file.</summary>
        public const int MaxSnapshotLayoutDimension = 8;

        /// <summary>Writes a non-empty snapshot sequence atomically.</summary>
        /// <param name="path">Target path.</param>
        /// <param name="snapshots">Snapshots with matching topology, dimension, and seed headers.</param>
        public static void Write(string path, IReadOnlyList<GraphLatticeSnapshot> snapshots)
        {
            if (path is null) throw new ArgumentNullException(nameof(path));
            if (snapshots is null) throw new ArgumentNullException(nameof(snapshots));
            if (snapshots.Count == 0) throw new ArgumentException("At least one snapshot is required.", nameof(snapshots));
            using GraphLatticeSnapshotWriter writer = new GraphLatticeSnapshotWriter(path, snapshots[0]);
            for (int i = 0; i < snapshots.Count; i++) writer.Write(snapshots[i]);
            writer.Complete();
        }

        /// <summary>Reads all snapshots from a file written by <see cref="Write"/> or the writer class.</summary>
        /// <param name="path">Source path.</param>
        /// <returns>Snapshots in file order.</returns>
        public static List<GraphLatticeSnapshot> ReadAll(string path)
        {
            if (path is null) throw new ArgumentNullException(nameof(path));
            using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            byte[] magic = reader.ReadBytes(BinaryMagic.Length);
            if (!magic.AsSpan().SequenceEqual(BinaryMagic)) throw new InvalidDataException("Bad magic in graph-lattice snapshot file.");
            uint version = reader.ReadUInt32();
            if (version != BinaryVersion) throw new InvalidDataException($"Unsupported graph-lattice snapshot version {version}.");
            uint nodeCountValue = reader.ReadUInt32();
            uint edgeCountValue = reader.ReadUInt32();
            uint dimensionValue = reader.ReadUInt32();
            uint layoutDimensionValue = reader.ReadUInt32();
            ulong seed = reader.ReadUInt64();
            ulong snapshotCount = reader.ReadUInt64();
            if (nodeCountValue < 1 || nodeCountValue > MaxSnapshotNodes)
                throw new InvalidDataException("Snapshot node count out of range.");
            if (edgeCountValue > MaxSnapshotEdges)
                throw new InvalidDataException("Snapshot edge count out of range.");
            if (dimensionValue < 1 || dimensionValue > MaxSnapshotDimension)
                throw new InvalidDataException("Snapshot dimension out of range.");
            if (layoutDimensionValue > MaxSnapshotLayoutDimension)
                throw new InvalidDataException("Snapshot layout dimension out of range.");
            int nodeCount = (int)nodeCountValue;
            int edgeCount = (int)edgeCountValue;
            int dimension = (int)dimensionValue;
            int layoutDimension = (int)layoutDimensionValue;

            ulong bytesPerSnapshot;
            ulong topologyBytes;
            try
            {
                checked
                {
                    ulong values = (ulong)nodeCount * dimensionValue * 8UL +
                                   (ulong)nodeCount * 8UL + (ulong)nodeCount * 4UL +
                                   (ulong)edgeCountValue * 8UL + (ulong)edgeCountValue * dimensionValue * 8UL;
                    bytesPerSnapshot = 76UL + values;
                    topologyBytes = (ulong)edgeCountValue * 4UL * 2UL + (ulong)nodeCount * layoutDimensionValue * 8UL;
                    ulong remaining = (ulong)(stream.Length - stream.Position);
                    ulong snapshotBytes = snapshotCount * bytesPerSnapshot;
                    if (snapshotCount > remaining / bytesPerSnapshot)
                        throw new InvalidDataException("Snapshot file is truncated.");
                    if (topologyBytes + snapshotBytes != remaining)
                        throw new InvalidDataException("Snapshot file has trailing data or an inconsistent length.");
                    if (snapshotCount > int.MaxValue)
                        throw new InvalidDataException("Snapshot count is too large.");
                }
            }
            catch (OverflowException)
            {
                throw new InvalidDataException("Snapshot file header sizes overflow.");
            }

            int[] edgeA = new int[edgeCount];
            int[] edgeB = new int[edgeCount];
            for (int i = 0; i < edgeCount; i++) edgeA[i] = reader.ReadInt32();
            for (int i = 0; i < edgeCount; i++) edgeB[i] = reader.ReadInt32();
            double[] layoutPositions = ReadDoubles(reader, checked(nodeCount * layoutDimension));

            List<GraphLatticeSnapshot> snapshots = new List<GraphLatticeSnapshot>((int)snapshotCount);
            try
            {
                for (ulong index = 0; index < snapshotCount; index++)
                {
                    long tick = reader.ReadInt64();
                    double time = reader.ReadDouble();
                    double totalLoad = reader.ReadDouble();
                    double totalAbsoluteLoad = reader.ReadDouble();
                    double conservationError = reader.ReadDouble();
                    double peakSaturation = reader.ReadDouble();
                    double overflowVolume = reader.ReadDouble();
                    double overflowRedistributed = reader.ReadDouble();
                    double overflowResidual = reader.ReadDouble();
                    int activeCount = reader.ReadInt32();
                    double[] nodeStates = ReadDoubles(reader, checked(nodeCount * dimension));
                    double[] saturations = ReadDoubles(reader, nodeCount);
                    int[] dominant = ReadInts(reader, nodeCount);
                    double[] edgeCosts = ReadDoubles(reader, edgeCount);
                    double[] edgeFluxes = ReadDoubles(reader, checked(edgeCount * dimension));
                    double normSquared = 0.0;
                    for (int i = 0; i < nodeStates.Length; i++) normSquared += nodeStates[i] * nodeStates[i];
                    GraphLatticeDiagnostics diagnostics = new GraphLatticeDiagnostics(tick, time, totalLoad, totalAbsoluteLoad,
                        conservationError, peakSaturation, activeCount, overflowVolume, overflowRedistributed, overflowResidual,
                        normSquared);
                    snapshots.Add(new GraphLatticeSnapshot(tick, time, seed, dimension, edgeCount, nodeStates, saturations,
                        dominant, edgeA, edgeB, edgeCosts, edgeFluxes, layoutDimension, layoutPositions, diagnostics));
                }
            }
            catch (EndOfStreamException ex)
            {
                throw new InvalidDataException("Snapshot file ended unexpectedly: " + ex.Message);
            }
            return snapshots;
        }

        private static double[] ReadDoubles(BinaryReader reader, int count)
        {
            double[] values = new double[count];
            for (int i = 0; i < count; i++) values[i] = reader.ReadDouble();
            return values;
        }

        private static int[] ReadInts(BinaryReader reader, int count)
        {
            int[] values = new int[count];
            for (int i = 0; i < count; i++) values[i] = reader.ReadInt32();
            return values;
        }
    }

    /// <summary>
    /// Streaming atomic writer for graph-lattice snapshot files. Call <see cref="Complete"/> after writing all
    /// snapshots to replace the target; disposing without completing deletes the temporary file.
    /// </summary>
    public sealed class GraphLatticeSnapshotWriter : IDisposable
    {
        private const long CountOffset = 36;

        private readonly string targetPath;
        private readonly string tempPath;
        private readonly int nodeCount;
        private readonly int edgeCount;
        private readonly int dimension;
        private readonly int layoutDimension;
        private readonly int[] edgeA;
        private readonly int[] edgeB;
        private readonly double[] layoutPositions;
        private FileStream? stream;
        private BinaryWriter? writer;
        private ulong snapshotCount;
        private bool completed;
        private bool disposed;

        /// <summary>Creates a writer whose file header topology comes from a template snapshot.</summary>
        /// <param name="path">Target path.</param>
        /// <param name="template">Snapshot supplying counts, edge endpoints, layout positions, and seed.</param>
        public GraphLatticeSnapshotWriter(string path, GraphLatticeSnapshot template)
        {
            if (path is null) throw new ArgumentNullException(nameof(path));
            if (template is null) throw new ArgumentNullException(nameof(template));
            nodeCount = template.NodeCount;
            edgeCount = template.EdgeCount;
            dimension = template.Dimension;
            layoutDimension = template.LayoutDimension;
            edgeA = (int[])template.EdgeAArray.Clone();
            edgeB = (int[])template.EdgeBArray.Clone();
            layoutPositions = (double[])template.LayoutPositionsArray.Clone();
            string fullPath = Path.GetFullPath(path);
            targetPath = fullPath;
            string directory = Path.GetDirectoryName(fullPath)
                ?? throw new ArgumentException("Path has no directory.", nameof(path));
            tempPath = Path.Combine(directory, "." + Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
                writer.Write(GraphLatticeSnapshotFile.BinaryMagic);
                writer.Write(GraphLatticeSnapshotFile.BinaryVersion);
                writer.Write((uint)nodeCount);
                writer.Write((uint)edgeCount);
                writer.Write((uint)dimension);
                writer.Write((uint)layoutDimension);
                writer.Write(template.Seed);
                writer.Write(0UL);
                for (int i = 0; i < edgeCount; i++) writer.Write(edgeA[i]);
                for (int i = 0; i < edgeCount; i++) writer.Write(edgeB[i]);
                for (int i = 0; i < layoutPositions.Length; i++) writer.Write(layoutPositions[i]);
            }
            catch
            {
                DisposeResources();
                DeleteTemp();
                throw;
            }
        }

        /// <summary>Number of snapshots written so far.</summary>
        public ulong SnapshotCount => snapshotCount;

        /// <summary>Appends one snapshot; topology, dimension, and seed headers must match the template.</summary>
        /// <param name="snapshot">Snapshot to write.</param>
        public void Write(GraphLatticeSnapshot snapshot)
        {
            ThrowIfFinished();
            if (snapshot is null) throw new ArgumentNullException(nameof(snapshot));
            if (snapshot.NodeCount != nodeCount || snapshot.EdgeCount != edgeCount || snapshot.Dimension != dimension ||
                snapshot.LayoutDimension != layoutDimension)
                throw new ArgumentException("Snapshot header does not match the writer.", nameof(snapshot));
            if (!snapshot.EdgeAArray.AsSpan().SequenceEqual(edgeA) || !snapshot.EdgeBArray.AsSpan().SequenceEqual(edgeB) ||
                !snapshot.LayoutPositionsArray.AsSpan().SequenceEqual(layoutPositions))
                throw new ArgumentException("Snapshot topology does not match the writer header.", nameof(snapshot));
            BinaryWriter output = writer!;
            output.Write(snapshot.Tick);
            output.Write(snapshot.Time);
            GraphLatticeDiagnostics diagnostics = snapshot.Diagnostics;
            output.Write(diagnostics.TotalLoad);
            output.Write(diagnostics.TotalAbsoluteLoad);
            output.Write(diagnostics.ConservationError);
            output.Write(diagnostics.PeakSaturation);
            output.Write(diagnostics.OverflowVolume);
            output.Write(diagnostics.OverflowRedistributed);
            output.Write(diagnostics.OverflowResidual);
            output.Write(diagnostics.ActiveCount);
            WriteDoubles(output, snapshot.NodeStatesArray);
            WriteDoubles(output, snapshot.SaturationsArray);
            int[] dominant = snapshot.DominantComponentsArray;
            for (int i = 0; i < dominant.Length; i++) output.Write(dominant[i]);
            WriteDoubles(output, snapshot.EdgeCostsArray);
            WriteDoubles(output, snapshot.EdgeFluxesArray);
            snapshotCount++;
        }

        /// <summary>Finalizes the file, writes the snapshot count, flushes, and atomically replaces the target.</summary>
        public void Complete()
        {
            ThrowIfFinished();
            writer!.Flush();
            stream!.Position = CountOffset;
            writer.Write(snapshotCount);
            writer.Flush();
            stream.Flush(true);
            DisposeResources();
            File.Move(tempPath, targetPath, overwrite: true);
            completed = true;
        }

        /// <summary>Disposes the writer; if <see cref="Complete"/> was not called, removes the temporary file.</summary>
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            DisposeResources();
            if (!completed) DeleteTemp();
        }

        private void ThrowIfFinished()
        {
            if (disposed) throw new ObjectDisposedException(nameof(GraphLatticeSnapshotWriter));
            if (completed) throw new InvalidOperationException("The snapshot writer is already complete.");
        }

        private void DisposeResources()
        {
            writer?.Dispose();
            writer = null;
            stream?.Dispose();
            stream = null;
        }

        private void DeleteTemp()
        {
            try
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void WriteDoubles(BinaryWriter writer, double[] values)
        {
            for (int i = 0; i < values.Length; i++) writer.Write(values[i]);
        }
    }
}
