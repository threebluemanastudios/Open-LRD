using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace OPEN_LRD.Persistence
{
    internal enum DiskPartition : byte
    {
        Symbols = 1,
        Words = 2,
        Sentences = 3,
        Senses = 4,
        Usages = 5,
        Groups = 6,
        Sources = 7,
        Functions = 8,
        Nodes = 9,
        Links = 10,
        NodePresentations = 11,
        LayoutSettings = 12,
        /// <summary>ConversationText dictionaries, keyed by conversation ID. Absent in formats 1 to 3, which load empty.</summary>
        TextConversations = 13,
        /// <summary>ConversationSymbolic dictionaries, keyed by conversation ID. Absent in formats 1 to 3, which load empty.</summary>
        SymbolicConversations = 14,
        /// <summary>Reasoning Cache sessions and their turns, keyed by session ID.</summary>
        RcSessions = 15,
        /// <summary>Per-assertion base cost and penalty, keyed by assertion ID. Absent in formats 1 to 3, so penalties reset on upgrade.</summary>
        LinkCosts = 16
    }

    internal readonly record struct DiskRecord(Guid Key, byte[] Payload);
    internal readonly record struct DiskPartitionDiagnostics(DiskPartition Partition, int RecordCount, long DataBytes, long IndexBytes);
    /// <summary>Validation counts and per-status details for trusted function provenance integrity in a checkpoint.</summary>
    internal sealed record DiskValidationProvenanceSummary(
        int VerifiedProvenanceCount,
        int UnverifiedProvenanceCount,
        int TamperedProvenanceCount,
        int StagedNonDeterministicCount = 0,
        IReadOnlyList<Guid>? VerifiedFunctionIds = null,
        IReadOnlyList<Guid>? UnverifiedFunctionIds = null,
        IReadOnlyList<Guid>? TamperedFunctionIds = null,
        IReadOnlyList<Guid>? StagedNonDeterministicFunctionIds = null)
    {
        /// <summary>Gets the total number of function records inspected during validation.</summary>
        public int TotalInspectedCount => VerifiedProvenanceCount + UnverifiedProvenanceCount + TamperedProvenanceCount + StagedNonDeterministicCount;
    }

    internal sealed record DiskStoreDiagnostics(string? StorePath, int FormatVersion, bool IsPagedReadOnly,
        long CacheHits, long CacheMisses, string? LastValidationError,
        DiskValidationProvenanceSummary? LastValidationProvenanceSummary,
        IReadOnlyList<DiskPartitionDiagnostics> Partitions);

    internal sealed class PartitionedBinaryStore : IDisposable
    {
        // Format 4 writes index entries sorted by key. Formats 1 to 3 store record order and are sorted at load.
        private const int CurrentFormatVersion = 4;
        private const int LegacyFormatVersion = 1;
        private const int PreviousFormatVersion = 2;
        private const int ThirdFormatVersion = 3;
        private const int SortedIndexFormatVersion = 4;
        private const int HeaderLength = 9;
        private const int KeyLength = 16;
        private const int RecordHeaderLength = KeyLength + 4;
        private const int IndexHeaderLength = 12;
        private const int IndexEntryLength = KeyLength + 8 + 4;
        private const int IndexChunkEntries = 4096;
        private const int MaximumRecordPayloadLength = 64 * 1024 * 1024;
        private const int MaximumRecordsPerPartition = 10_000_000;
        private const int MaximumCachedRecordsPerPartition = 4_096;
        private const int DataMagic = 0x44524C4F; // OLRD, little-endian
        private const int IndexMagic = 0x49524C4F;
        private const int ManifestMagic = 0x4D524C4F;
        private static readonly DiskPartition[] AllPartitions = Enum.GetValues<DiskPartition>();

        private readonly string directoryPath;
        private readonly int maxCachedRecords;
        private readonly Dictionary<DiskPartition, PartitionReader> readers = new Dictionary<DiskPartition, PartitionReader>();
        private bool disposed;
        internal int FormatVersion { get; private set; }
        internal bool IsLegacyFormat => FormatVersion == LegacyFormatVersion;

        private PartitionedBinaryStore(string directoryPath, int maxCachedRecords, IProgress<DiskStoreProgress>? progress = null)
        {
            this.directoryPath = directoryPath;
            this.maxCachedRecords = Math.Max(0, maxCachedRecords);
            try
            {
                OpenAndValidate(progress);
            }
            catch
            {
                // A failed validation must not leak the partition readers it already opened: on Windows the open
                // data streams keep the files locked and the caller cannot delete or replace the directory.
                Dispose();
                throw;
            }
        }

        internal static PartitionedBinaryStore Create(string directoryPath,
            IReadOnlyDictionary<DiskPartition, IEnumerable<DiskRecord>> partitions, bool replaceExisting = true,
            IProgress<DiskStoreProgress>? progress = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
            ArgumentNullException.ThrowIfNull(partitions);
            IProgress<DiskStoreProgress>? reporter = StoreProgressReporter.Wrap(progress);
            reporter?.Report(new DiskStoreProgress(0, "Preparing checkpoint write"));
            string fullPath = Path.GetFullPath(directoryPath);
            string parent = Path.GetDirectoryName(fullPath) ?? throw new ArgumentException("A parent directory is required.", nameof(directoryPath));
            if (!replaceExisting && Directory.Exists(fullPath) && Directory.EnumerateFileSystemEntries(fullPath).Any())
            {
                throw new CheckpointExportException(
                    $"The checkpoint export target '{fullPath}' already exists and is not empty. " +
                    "Choose an empty or new directory; the existing directory was left untouched.");
            }
            Directory.CreateDirectory(parent);
            string staging = fullPath + ".staging-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(staging);
            try
            {
                Dictionary<DiskPartition, PartitionManifestEntry> manifest = new Dictionary<DiskPartition, PartitionManifestEntry>();
                int partitionIndex = 0;
                foreach (DiskPartition partition in AllPartitions)
                {
                    IEnumerable<DiskRecord> records = partitions.TryGetValue(partition, out IEnumerable<DiskRecord>? supplied)
                        ? supplied
                        : Array.Empty<DiskRecord>();
                    int startPercent = AllPartitions.Length == 0 ? 0 : partitionIndex * 95 / AllPartitions.Length;
                    int endPercent = AllPartitions.Length == 0 ? 95 : (partitionIndex + 1) * 95 / AllPartitions.Length;
                    manifest.Add(partition, WritePartition(staging, partition, records,
                        StoreProgressReporter.Map(reporter, startPercent, endPercent)));
                    partitionIndex++;
                }
                reporter?.Report(new DiskStoreProgress(95, "Writing manifest"));
                WriteManifest(staging, manifest);

                string backup = fullPath + ".previous-" + Guid.NewGuid().ToString("N");
                bool hadExisting = Directory.Exists(fullPath);
                if (hadExisting) Directory.Move(fullPath, backup);
                try
                {
                    Directory.Move(staging, fullPath);
                    if (hadExisting) Directory.Delete(backup, true);
                }
                catch
                {
                    if (Directory.Exists(fullPath)) Directory.Delete(fullPath, true);
                    if (hadExisting && Directory.Exists(backup)) Directory.Move(backup, fullPath);
                    throw;
                }
            }
            catch
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                throw;
            }
            reporter?.Report(new DiskStoreProgress(100, "Checkpoint written"));
            return new PartitionedBinaryStore(fullPath, 0);
        }

        internal static PartitionedBinaryStore Open(string directoryPath, int maxCachedRecordsPerPartition = 128,
            IProgress<DiskStoreProgress>? progress = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
            if (maxCachedRecordsPerPartition < 0 || maxCachedRecordsPerPartition > MaximumCachedRecordsPerPartition)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCachedRecordsPerPartition),
                    $"Cache limit must be between 0 and {MaximumCachedRecordsPerPartition} records per partition.");
            }
            return new PartitionedBinaryStore(Path.GetFullPath(directoryPath), maxCachedRecordsPerPartition,
                StoreProgressReporter.Wrap(progress));
        }

        internal bool TryRead(DiskPartition partition, Guid key, out byte[] payload)
        {
            ThrowIfDisposed();
            if (!readers.TryGetValue(partition, out PartitionReader? reader) || !reader.Index.TryGetValue(key, out IndexEntry entry))
            {
                payload = Array.Empty<byte>();
                return false;
            }
            payload = reader.Read(key, entry, maxCachedRecords);
            return true;
        }

        internal IEnumerable<DiskRecord> ReadAll(DiskPartition partition)
        {
            ThrowIfDisposed();
            if (!readers.TryGetValue(partition, out PartitionReader? reader)) yield break;
            foreach ((Guid key, IndexEntry entry) in reader.Index.EnumerateByOffset())
            {
                yield return new DiskRecord(key, reader.Read(key, entry, maxCachedRecords));
            }
        }

        internal int GetRecordCount(DiskPartition partition)
        {
            ThrowIfDisposed();
            return readers.TryGetValue(partition, out PartitionReader? reader) ? reader.Index.Count : 0;
        }

        internal IReadOnlyList<DiskPartitionDiagnostics> GetPartitionDiagnostics()
        {
            ThrowIfDisposed();
            List<DiskPartitionDiagnostics> result = new List<DiskPartitionDiagnostics>(AllPartitions.Length);
            foreach (DiskPartition partition in AllPartitions)
            {
                string dataPath = DataPath(directoryPath, partition);
                string indexPath = IndexPath(directoryPath, partition);
                result.Add(new DiskPartitionDiagnostics(partition, GetRecordCount(partition),
                    File.Exists(dataPath) ? new FileInfo(dataPath).Length : 0L,
                    File.Exists(indexPath) ? new FileInfo(indexPath).Length : 0L));
            }
            return result.AsReadOnly();
        }

        internal bool HasPartition(DiskPartition partition)
        {
            ThrowIfDisposed();
            return readers.ContainsKey(partition);
        }

        internal bool Contains(DiskPartition partition, Guid key)
        {
            ThrowIfDisposed();
            return readers.TryGetValue(partition, out PartitionReader? reader) && reader.Index.ContainsKey(key);
        }

        internal void Validate(IProgress<DiskStoreProgress>? progress = null)
        {
            ThrowIfDisposed();
            IProgress<DiskStoreProgress>? reporter = StoreProgressReporter.Wrap(progress);
            int totalPartitions = readers.Count;
            int partitionIndex = 0;
            foreach (KeyValuePair<DiskPartition, PartitionReader> reader in readers)
            {
                int startPercent = totalPartitions == 0 ? 0 : partitionIndex * 95 / totalPartitions;
                int endPercent = totalPartitions == 0 ? 95 : (partitionIndex + 1) * 95 / totalPartitions;
                reporter?.Report(new DiskStoreProgress(startPercent, $"Validating {reader.Key}"));
                foreach ((Guid key, IndexEntry entry) in reader.Value.Index.EnumerateByOffset())
                {
                    _ = reader.Value.Read(key, entry, 0);
                }
                reporter?.Report(new DiskStoreProgress(endPercent, $"Validated {reader.Key}"));
                partitionIndex++;
            }
            reporter?.Report(new DiskStoreProgress(100, "Validation complete"));
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (PartitionReader reader in readers.Values) reader.Dispose();
            readers.Clear();
        }

        private void OpenAndValidate(IProgress<DiskStoreProgress>? progress = null)
        {
            IProgress<DiskStoreProgress>? reporter = StoreProgressReporter.Wrap(progress);
            reporter?.Report(new DiskStoreProgress(0, "Reading manifest"));
            var manifestInfo = ReadManifest(directoryPath);
            FormatVersion = manifestInfo.FormatVersion;
            Dictionary<DiskPartition, PartitionManifestEntry> manifest = manifestInfo.Entries;
            int partitionIndex = 0;
            foreach (DiskPartition partition in AllPartitions)
            {
                int startPercent = partitionIndex * 90 / AllPartitions.Length;
                int endPercent = (partitionIndex + 1) * 90 / AllPartitions.Length;
                partitionIndex++;
                if (!manifest.TryGetValue(partition, out PartitionManifestEntry item))
                {
                    if (IsOptionalPartition(partition, FormatVersion))
                    {
                        continue;
                    }
                    throw new InvalidDataException($"Manifest is missing partition {partition}.");
                }
                string dataPath = DataPath(directoryPath, partition);
                string indexPath = IndexPath(directoryPath, partition);
                reporter?.Report(new DiskStoreProgress(startPercent, $"Hashing {partition}"));
                ValidateHash(dataPath, item.DataHash);
                ValidateHash(indexPath, item.IndexHash);
                reporter?.Report(new DiskStoreProgress((startPercent + endPercent) / 2, $"Loading {partition} index"));
                PartitionReader reader = new PartitionReader(dataPath, indexPath, partition, FormatVersion);
                if (reader.Index.Count != item.RecordCount)
                {
                    reader.Dispose();
                    throw new InvalidDataException($"Record count mismatch in {partition} partition.");
                }
                readers.Add(partition, reader);
                reporter?.Report(new DiskStoreProgress(endPercent, $"Opened {partition}"));
            }
            reporter?.Report(new DiskStoreProgress(90, "Validating records"));
            Validate(StoreProgressReporter.Map(reporter, 90, 100));
            reporter?.Report(new DiskStoreProgress(100, "Store opened"));
        }

        private static PartitionManifestEntry WritePartition(string directory, DiskPartition partition,
            IEnumerable<DiskRecord> records, IProgress<DiskStoreProgress>? progress = null)
        {
            IProgress<DiskStoreProgress>? reporter = StoreProgressReporter.Wrap(progress);
            reporter?.Report(new DiskStoreProgress(0, $"Writing {partition} data"));
            string dataPath = DataPath(directory, partition);
            string indexPath = IndexPath(directory, partition);
            int count = 0;
            byte[] dataDigest;
            byte[] indexDigest;
            HashSet<Guid> keys = new HashSet<Guid>();
            List<IndexRecord> entries = new List<IndexRecord>();

            // Pass 1: stream data records and collect their index entries in memory. Index entries are
            // sorted by key before the index is written (format v4), so the record count must be known
            // before the index is produced. Entries are small fixed-size structs, not per-record arrays.
            using (FileStream data = new FileStream(dataPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.SequentialScan))
            using (IncrementalHash dataHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            using (HashingWriteStream hashingData = new HashingWriteStream(data, dataHash))
            using (BinaryWriter writer = new BinaryWriter(hashingData))
            {
                writer.Write(DataMagic);
                writer.Write(CurrentFormatVersion);
                writer.Write((byte)partition);
                writer.Flush();
                foreach (DiskRecord record in records)
                {
                    if (count >= MaximumRecordsPerPartition)
                        throw new InvalidDataException($"Partition {partition} exceeds the record-count limit.");
                    if (record.Key == Guid.Empty || !keys.Add(record.Key))
                        throw new InvalidDataException($"Partition {partition} contains an empty or duplicate key.");
                    if (record.Payload == null || record.Payload.Length > MaximumRecordPayloadLength)
                        throw new InvalidDataException($"Partition {partition} contains an invalid payload.");
                    long recordOffset = data.Position;
                    writer.Write(record.Key.ToByteArray());
                    writer.Write(record.Payload.Length);
                    writer.Write(record.Payload);
                    writer.Write(Crc32(record.Payload));
                    entries.Add(new IndexRecord(record.Key, recordOffset, record.Payload.Length));
                    count++;
                }
                writer.Flush();
                data.Flush(true);
                dataDigest = dataHash.GetHashAndReset();
            }

            // Sort by key bytes. The reader binary-searches this order directly, so no index is
            // rebuilt in memory at load time.
            entries.Sort();
            reporter?.Report(new DiskStoreProgress(50, $"Writing {partition} index"));

            // Pass 2: write the header and the sorted fixed-width entries, hashing every byte as written.
            using (FileStream index = new FileStream(indexPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.SequentialScan))
            using (IncrementalHash indexHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            using (HashingWriteStream hashingIndex = new HashingWriteStream(index, indexHash))
            {
                Span<byte> header = stackalloc byte[IndexHeaderLength];
                BinaryPrimitives.WriteInt32LittleEndian(header.Slice(0, 4), IndexMagic);
                BinaryPrimitives.WriteInt32LittleEndian(header.Slice(4, 4), CurrentFormatVersion);
                BinaryPrimitives.WriteInt32LittleEndian(header.Slice(8, 4), count);
                hashingIndex.Write(header);

                Span<byte> entry = stackalloc byte[IndexEntryLength];
                foreach (IndexRecord record in entries)
                {
                    record.Key.TryWriteBytes(entry.Slice(0, 16));
                    BinaryPrimitives.WriteInt64LittleEndian(entry.Slice(16, 8), record.Offset);
                    BinaryPrimitives.WriteInt32LittleEndian(entry.Slice(24, 4), record.PayloadLength);
                    hashingIndex.Write(entry);
                }
                hashingIndex.Flush();
                index.Flush(true);
                indexDigest = indexHash.GetHashAndReset();
            }
            reporter?.Report(new DiskStoreProgress(100, $"Wrote {partition}"));
            return new PartitionManifestEntry(count, dataDigest, indexDigest);
        }

        private static void WriteManifest(string directory, IReadOnlyDictionary<DiskPartition, PartitionManifestEntry> entries)
        {
            string path = Path.Combine(directory, "manifest.lrdmeta");
            using FileStream stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using BinaryWriter writer = new BinaryWriter(stream);
            writer.Write(ManifestMagic);
            writer.Write(CurrentFormatVersion);
            writer.Write(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            writer.Write(entries.Count);
            foreach (DiskPartition partition in AllPartitions)
            {
                PartitionManifestEntry entry = entries[partition];
                writer.Write((byte)partition);
                writer.Write(entry.RecordCount);
                writer.Write(entry.DataHash);
                writer.Write(entry.IndexHash);
            }
            writer.Flush();
            stream.Flush(true);
        }

        private static (int FormatVersion, Dictionary<DiskPartition, PartitionManifestEntry> Entries) ReadManifest(string directory)
        {
            string path = Path.Combine(directory, "manifest.lrdmeta");
            using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using BinaryReader reader = new BinaryReader(stream);
            try
            {
                int magic = reader.ReadInt32();
                int formatVersion = reader.ReadInt32();
                if (magic != ManifestMagic || formatVersion is not (LegacyFormatVersion or PreviousFormatVersion or ThirdFormatVersion or CurrentFormatVersion))
                {
                    throw new InvalidDataException("Unsupported or invalid disk-store manifest.");
                }
                _ = reader.ReadInt64();
                int count = reader.ReadInt32();
                int minimumCount = AllPartitions.Count(partition => !IsOptionalPartition(partition, formatVersion));
                if (count < minimumCount || count > AllPartitions.Length)
                    throw new InvalidDataException("Manifest partition count is invalid.");
                Dictionary<DiskPartition, PartitionManifestEntry> result = new Dictionary<DiskPartition, PartitionManifestEntry>();
                for (int i = 0; i < count; i++)
                {
                    DiskPartition partition = (DiskPartition)reader.ReadByte();
                    int recordCount = reader.ReadInt32();
                    byte[] dataHash = reader.ReadBytes(32);
                    byte[] indexHash = reader.ReadBytes(32);
                    if (!Enum.IsDefined(partition) || recordCount < 0 || recordCount > MaximumRecordsPerPartition ||
                        dataHash.Length != 32 || indexHash.Length != 32 ||
                        !result.TryAdd(partition, new PartitionManifestEntry(recordCount, dataHash, indexHash)))
                    {
                        throw new InvalidDataException("Manifest contains an invalid partition entry.");
                    }
                }
                foreach (DiskPartition partition in AllPartitions)
                {
                    if (!IsOptionalPartition(partition, formatVersion) && !result.ContainsKey(partition))
                    {
                        throw new InvalidDataException($"Manifest is missing partition {partition}.");
                    }
                }
                if (stream.Position != stream.Length) throw new InvalidDataException("Manifest has trailing data.");
                return (formatVersion, result);
            }
            catch (EndOfStreamException exception)
            {
                throw new InvalidDataException("Manifest is truncated.", exception);
            }
        }

        /// <summary>
        /// Partitions that may be absent from a manifest. NodePresentations and LayoutSettings are always optional.
        /// Formats 1 to 3 predate partitions 13 to 16, so those load empty when absent (link penalties reset).
        /// </summary>
        private static bool IsOptionalPartition(DiskPartition partition, int formatVersion)
        {
            if (partition is DiskPartition.NodePresentations or DiskPartition.LayoutSettings) return true;
            return formatVersion < SortedIndexFormatVersion &&
                   partition is DiskPartition.TextConversations or DiskPartition.SymbolicConversations
                       or DiskPartition.RcSessions or DiskPartition.LinkCosts;
        }

        private static void ValidateHash(string path, byte[] expected)
        {
            if (!CryptographicOperations.FixedTimeEquals(ComputeHash(path), expected))
            {
                throw new InvalidDataException($"Checksum validation failed for '{Path.GetFileName(path)}'.");
            }
        }

        private static byte[] ComputeHash(string path)
        {
            using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
            return SHA256.HashData(stream);
        }

        // Reflected CRC-32 (IEEE 802.3, polynomial 0xEDB88320) table, generated once from the
        // same polynomial the previous bit-by-bit loop used, so stored checksums are unchanged.
        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint crc = i;
                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
                }
                table[i] = crc;
            }
            return table;
        }

        private static uint Crc32(ReadOnlySpan<byte> bytes)
        {
            uint crc = 0xFFFFFFFF;
            foreach (byte value in bytes)
            {
                crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
            }
            return ~crc;
        }

        private static string DataPath(string directory, DiskPartition partition) => Path.Combine(directory, PartitionName(partition) + ".lrdpart");
        private static string IndexPath(string directory, DiskPartition partition) => Path.Combine(directory, PartitionName(partition) + ".lrdidx");
        private static string PartitionName(DiskPartition partition) => partition.ToString().ToLowerInvariant();

        private void ThrowIfDisposed()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
        }

        private readonly record struct IndexEntry(long Offset, int PayloadLength);
        private readonly record struct PartitionManifestEntry(int RecordCount, byte[] DataHash, byte[] IndexHash);

        private sealed class HashingWriteStream : Stream
        {
            private readonly Stream destination;
            private readonly IncrementalHash hash;

            internal HashingWriteStream(Stream destination, IncrementalHash hash)
            {
                this.destination = destination;
                this.hash = hash;
            }

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => destination.CanWrite;
            public override long Length => destination.Length;
            public override long Position { get => destination.Position; set => throw new NotSupportedException(); }
            public override void Flush() => destination.Flush();
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count)
            {
                hash.AppendData(buffer, offset, count);
                destination.Write(buffer, offset, count);
            }

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                hash.AppendData(buffer);
                destination.Write(buffer);
            }

            public override void WriteByte(byte value)
            {
                hash.AppendData(new[] { value });
                destination.WriteByte(value);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) destination.Flush();
                base.Dispose(disposing);
            }
        }

        /// <summary>
        /// Index record used while writing. Sorted by key bytes (lexicographic order of the 16-byte
        /// <see cref="Guid.TryWriteBytes(Span{byte})"/> layout), which matches the reader's binary search.
        /// </summary>
        private readonly struct IndexRecord : IComparable<IndexRecord>
        {
            internal IndexRecord(Guid key, long offset, int payloadLength)
            {
                Span<byte> bytes = stackalloc byte[KeyLength];
                key.TryWriteBytes(bytes);
                High = BinaryPrimitives.ReadUInt64BigEndian(bytes);
                Low = BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(8));
                Key = key;
                Offset = offset;
                PayloadLength = payloadLength;
            }

            internal Guid Key { get; }
            internal long Offset { get; }
            internal int PayloadLength { get; }
            private ulong High { get; }
            private ulong Low { get; }

            public int CompareTo(IndexRecord other)
            {
                int high = High.CompareTo(other.High);
                return high != 0 ? high : Low.CompareTo(other.Low);
            }
        }

        /// <summary>
        /// Flat, allocation-free index: keys are stored back to back in byte order, with parallel
        /// offset and length arrays. Lookups are binary searches over the sorted key bytes.
        /// </summary>
        private sealed class PartitionIndex
        {
            private readonly byte[] keys;
            private readonly long[] offsets;
            private readonly int[] payloadLengths;

            internal PartitionIndex(byte[] keys, long[] offsets, int[] payloadLengths)
            {
                this.keys = keys;
                this.offsets = offsets;
                this.payloadLengths = payloadLengths;
            }

            internal int Count => offsets.Length;

            internal bool TryGetValue(Guid key, out IndexEntry entry)
            {
                Span<byte> probe = stackalloc byte[KeyLength];
                key.TryWriteBytes(probe);
                int low = 0;
                int high = offsets.Length - 1;
                while (low <= high)
                {
                    int middle = low + ((high - low) >> 1);
                    int comparison = keys.AsSpan(middle * KeyLength, KeyLength).SequenceCompareTo(probe);
                    if (comparison == 0)
                    {
                        entry = new IndexEntry(offsets[middle], payloadLengths[middle]);
                        return true;
                    }
                    if (comparison < 0) low = middle + 1;
                    else high = middle - 1;
                }
                entry = default;
                return false;
            }

            internal bool ContainsKey(Guid key) => TryGetValue(key, out _);

            /// <summary>Enumerates entries in data-file offset order, so paged reads move forward through the file.</summary>
            internal IEnumerable<(Guid Key, IndexEntry Entry)> EnumerateByOffset()
            {
                long[] sortedOffsets = (long[])offsets.Clone();
                int[] order = new int[offsets.Length];
                for (int i = 0; i < order.Length; i++) order[i] = i;
                Array.Sort(sortedOffsets, order);
                for (int i = 0; i < order.Length; i++)
                {
                    int slot = order[i];
                    yield return (new Guid(keys.AsSpan(slot * KeyLength, KeyLength)),
                        new IndexEntry(offsets[slot], payloadLengths[slot]));
                }
            }
        }

        private sealed class PartitionReader : IDisposable
        {
            private readonly FileStream data;
            private readonly Dictionary<Guid, byte[]> cache = new Dictionary<Guid, byte[]>();
            private readonly LinkedList<Guid> lru = new LinkedList<Guid>();
            private readonly Dictionary<Guid, LinkedListNode<Guid>> lruNodes = new Dictionary<Guid, LinkedListNode<Guid>>();
            internal PartitionIndex Index { get; }

            internal PartitionReader(string dataPath, string indexPath, DiskPartition partition, int formatVersion)
            {
                data = new FileStream(dataPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.RandomAccess);
                try
                {
                    using (BinaryReader dataReader = new BinaryReader(data, System.Text.Encoding.UTF8, true))
                    {
                        if (dataReader.ReadInt32() != DataMagic || dataReader.ReadInt32() != formatVersion || dataReader.ReadByte() != (byte)partition)
                        {
                            throw new InvalidDataException($"Invalid data header for {partition} partition.");
                        }
                    }
                    Index = LoadIndex(indexPath, partition, formatVersion, data.Length);
                }
                catch
                {
                    data.Dispose();
                    throw;
                }
            }

            /// <summary>
            /// Reads the index in fixed-size chunks into flat arrays. Format v4 indexes are sorted by key and
            /// must be strictly increasing. Older indexes are sorted in memory once at load.
            /// </summary>
            private static PartitionIndex LoadIndex(string indexPath, DiskPartition partition, int formatVersion, long dataLength)
            {
                using FileStream indexStream = new FileStream(indexPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
                int count;
                byte[] keys;
                long[] offsets;
                int[] payloadLengths;
                try
                {
                    Span<byte> header = stackalloc byte[IndexHeaderLength];
                    indexStream.ReadExactly(header);
                    if (BinaryPrimitives.ReadInt32LittleEndian(header.Slice(0, 4)) != IndexMagic ||
                        BinaryPrimitives.ReadInt32LittleEndian(header.Slice(4, 4)) != formatVersion)
                    {
                        throw new InvalidDataException($"Invalid index header for {partition} partition.");
                    }
                    count = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(8, 4));
                    if (count < 0 || count > MaximumRecordsPerPartition ||
                        indexStream.Length != IndexHeaderLength + (long)count * IndexEntryLength)
                    {
                        throw new InvalidDataException($"Invalid index length for {partition} partition.");
                    }

                    keys = new byte[count * KeyLength];
                    offsets = new long[count];
                    payloadLengths = new int[count];
                    byte[] chunk = ArrayPool<byte>.Shared.Rent(IndexChunkEntries * IndexEntryLength);
                    try
                    {
                        for (int start = 0; start < count;)
                        {
                            int batch = Math.Min(IndexChunkEntries, count - start);
                            indexStream.ReadExactly(chunk, 0, batch * IndexEntryLength);
                            for (int j = 0; j < batch; j++)
                            {
                                ReadOnlySpan<byte> record = chunk.AsSpan(j * IndexEntryLength, IndexEntryLength);
                                int slot = start + j;
                                ReadOnlySpan<byte> keyBytes = record.Slice(0, KeyLength);
                                long offset = BinaryPrimitives.ReadInt64LittleEndian(record.Slice(16, 8));
                                int payloadLength = BinaryPrimitives.ReadInt32LittleEndian(record.Slice(24, 4));
                                if (keyBytes.IndexOfAnyExcept((byte)0) < 0 || offset < HeaderLength || payloadLength < 0 ||
                                    payloadLength > MaximumRecordPayloadLength || offset > dataLength - payloadLength - 24)
                                {
                                    throw new InvalidDataException($"Invalid index entry in {partition} partition.");
                                }
                                keyBytes.CopyTo(keys.AsSpan(slot * KeyLength, KeyLength));
                                offsets[slot] = offset;
                                payloadLengths[slot] = payloadLength;
                            }
                            start += batch;
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(chunk);
                    }
                }
                catch (EndOfStreamException exception)
                {
                    throw new InvalidDataException($"Index for {partition} partition is truncated.", exception);
                }

                if (formatVersion >= SortedIndexFormatVersion)
                {
                    for (int i = 1; i < count; i++)
                    {
                        if (keys.AsSpan((i - 1) * KeyLength, KeyLength).SequenceCompareTo(keys.AsSpan(i * KeyLength, KeyLength)) >= 0)
                        {
                            throw new InvalidDataException($"Index entries in {partition} partition are not strictly sorted by key.");
                        }
                    }
                    return new PartitionIndex(keys, offsets, payloadLengths);
                }

                // Legacy indexes (formats 1 to 3) are stored in record order. Sort once here.
                int[] order = new int[count];
                for (int i = 0; i < count; i++) order[i] = i;
                Array.Sort(order, (a, b) => keys.AsSpan(a * KeyLength, KeyLength).SequenceCompareTo(keys.AsSpan(b * KeyLength, KeyLength)));
                byte[] sortedKeys = new byte[keys.Length];
                long[] sortedOffsets = new long[count];
                int[] sortedLengths = new int[count];
                for (int i = 0; i < count; i++)
                {
                    int source = order[i];
                    keys.AsSpan(source * KeyLength, KeyLength).CopyTo(sortedKeys.AsSpan(i * KeyLength, KeyLength));
                    sortedOffsets[i] = offsets[source];
                    sortedLengths[i] = payloadLengths[source];
                    if (i > 0 && sortedKeys.AsSpan((i - 1) * KeyLength, KeyLength).SequenceEqual(sortedKeys.AsSpan(i * KeyLength, KeyLength)))
                    {
                        throw new InvalidDataException($"Index for {partition} partition contains a duplicate key.");
                    }
                }
                return new PartitionIndex(sortedKeys, sortedOffsets, sortedLengths);
            }

            internal byte[] Read(Guid key, IndexEntry entry, int cacheLimit)
            {
                if (cache.TryGetValue(key, out byte[]? cached))
                {
                    Touch(key);
                    return cached;
                }
                lock (data)
                {
                    byte[] payload;
                    try
                    {
                        data.Position = entry.Offset;
                        Span<byte> header = stackalloc byte[RecordHeaderLength];
                        data.ReadExactly(header);
                        if (new Guid(header.Slice(0, KeyLength)) != key)
                        {
                            throw new InvalidDataException("Record key does not match its offset index.");
                        }
                        int length = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(KeyLength, 4));
                        if (length != entry.PayloadLength || length < 0 || length > MaximumRecordPayloadLength)
                        {
                            throw new InvalidDataException("Record length does not match its offset index or exceeds the payload limit.");
                        }
                        payload = new byte[length];
                        data.ReadExactly(payload);
                        Span<byte> checksum = stackalloc byte[4];
                        data.ReadExactly(checksum);
                        if (BinaryPrimitives.ReadUInt32LittleEndian(checksum) != Crc32(payload))
                        {
                            throw new InvalidDataException("Record payload has an invalid CRC32 checksum.");
                        }
                    }
                    catch (EndOfStreamException exception)
                    {
                        throw new InvalidDataException("Record payload is truncated.", exception);
                    }

                    if (cacheLimit > 0)
                    {
                        cache.Add(key, payload);
                        LinkedListNode<Guid> node = lru.AddLast(key);
                        lruNodes.Add(key, node);
                        while (cache.Count > cacheLimit)
                        {
                            Guid oldest = lru.First!.Value;
                            lru.RemoveFirst();
                            lruNodes.Remove(oldest);
                            cache.Remove(oldest);
                        }
                    }
                    return payload;
                }
            }

            private void Touch(Guid key)
            {
                if (lruNodes.TryGetValue(key, out LinkedListNode<Guid>? node))
                {
                    lru.Remove(node);
                    lru.AddLast(node);
                }
            }

            public void Dispose()
            {
                data.Dispose();
                cache.Clear();
                lru.Clear();
                lruNodes.Clear();
            }
        }
    }
}
