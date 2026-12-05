using System;
using System.Security.Cryptography;
using System.Text;

namespace OPEN_LRD.Model_Importer
{
    /// <summary>
    /// Creates stable identifiers for imported <c>.a12</c> foundations. Every identifier is derived from a purpose
    /// tag, the source file SHA-256, and a purpose-specific key, so re-importing the same model file is idempotent
    /// and two different model files never share a token or symbol identity.
    /// </summary>
    internal static class A12DeterministicIds
    {
        /// <summary>Creates a deterministic non-empty identifier.</summary>
        /// <param name="purpose">Purpose tag, for example <c>word</c> or <c>symbol</c>.</param>
        /// <param name="fileSha256">Normalized lowercase SHA-256 of the source weight file.</param>
        /// <param name="key">Purpose-specific key, for example a token id or a UTF-16 character code.</param>
        /// <returns>A stable identifier derived from the inputs.</returns>
        public static Guid Create(string purpose, string fileSha256, string key)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
            ArgumentException.ThrowIfNullOrWhiteSpace(fileSha256);
            ArgumentNullException.ThrowIfNull(key);

            byte[] payload = Encoding.UTF8.GetBytes("OPEN-LRD/A12/" + purpose + "/" + fileSha256 + "/" + key);
            byte[] hash = SHA256.HashData(payload);
            Guid id = new Guid(hash.AsSpan(0, 16));
            if (id == Guid.Empty)
            {
                id = new Guid(hash.AsSpan(16, 16));
            }
            if (id == Guid.Empty)
            {
                throw new InvalidOperationException("Unable to derive a non-empty deterministic identifier.");
            }
            return id;
        }

        /// <summary>Normalizes and validates a SHA-256 hex string.</summary>
        /// <param name="fileSha256">SHA-256 hex string, in either case.</param>
        /// <returns>The lowercase hex string.</returns>
        public static string NormalizeSha256(string fileSha256)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileSha256);
            if (fileSha256.Length != 64)
            {
                throw new ArgumentException("A SHA-256 string must contain exactly 64 hexadecimal characters.", nameof(fileSha256));
            }
            string normalized = fileSha256.ToLowerInvariant();
            foreach (char c in normalized)
            {
                if (!Uri.IsHexDigit(c))
                {
                    throw new ArgumentException("A SHA-256 string must contain only hexadecimal characters.", nameof(fileSha256));
                }
            }
            return normalized;
        }
    }
}
