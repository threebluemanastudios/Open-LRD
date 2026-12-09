using System;
using System.IO;
using System.Security.Cryptography;

namespace OPEN_LRD.ModelFormats.A12
{
    /// <summary>Result of verifying an A12 file's trailing SHA-256 checksum.</summary>
    public sealed class A12TrailerResult
    {
        /// <summary>True when the stored checksum equals the SHA-256 of every byte before the trailer.</summary>
        public bool Matches { get; init; }

        /// <summary>SHA-256 of the payload, lowercase hex.</summary>
        public string ComputedSha256 { get; init; } = "";

        /// <summary>Checksum stored in the trailer, lowercase hex.</summary>
        public string StoredSha256 { get; init; } = "";

        /// <summary>Number of payload bytes hashed.</summary>
        public long PayloadBytes { get; init; }
    }

    /// <summary>Verifies the 32-byte SHA-256 trailer of an A12 file before any field is parsed (HardInspector H2).</summary>
    public static class A12TrailerVerifier
    {
        /// <summary>Verifies the trailer of an A12 file.</summary>
        /// <param name="path">Path to the file.</param>
        /// <exception cref="ModelFormatException">The file is missing or too short.</exception>
        public static A12TrailerResult Verify(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new ModelFormatException("A12 file not found.");
            long length = info.Length;
            if (length < Limits.A12TrailerBytes) throw new ModelFormatException("A12 file is too short for a trailer.");

            long payloadBytes = length - Limits.A12TrailerBytes;
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[1 << 20];
            long remaining = payloadBytes;
            while (remaining > 0)
            {
                int n = fs.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (n <= 0) throw new ModelFormatException("A12 file is truncated.");
                hash.AppendData(buffer, 0, n);
                remaining -= n;
            }
            byte[] digest = hash.GetHashAndReset();
            byte[] stored = new byte[Limits.A12TrailerBytes];
            int read = 0;
            while (read < stored.Length)
            {
                int n = fs.Read(stored, read, stored.Length - read);
                if (n <= 0) throw new ModelFormatException("A12 trailer is truncated.");
                read += n;
            }

            return new A12TrailerResult
            {
                Matches = FixedTimeEquals(digest, stored),
                ComputedSha256 = Convert.ToHexString(digest).ToLowerInvariant(),
                StoredSha256 = Convert.ToHexString(stored).ToLowerInvariant(),
                PayloadBytes = payloadBytes,
            };
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            return CryptographicOperations.FixedTimeEquals(a, b);
        }
    }
}
