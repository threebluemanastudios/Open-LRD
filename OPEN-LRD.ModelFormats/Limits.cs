namespace OPEN_LRD.ModelFormats
{
    /// <summary>
    /// Caps applied to untrusted header input (D20). Every count and length read from a file is checked against these
    /// before it is used for allocation or looping.
    /// </summary>
    public static class Limits
    {
        /// <summary>Largest string accepted in a GGUF key, value, or tensor name, in bytes.</summary>
        public const ulong MaxStringBytes = 1UL << 20;

        /// <summary>Largest metadata key-value count accepted.</summary>
        public const ulong MaxMetadataCount = 100_000;

        /// <summary>Largest tensor count accepted.</summary>
        public const ulong MaxTensorCount = 100_000;

        /// <summary>Largest array element count accepted (the vocabulary array is about 200k).</summary>
        public const ulong MaxArrayCount = 10_000_000;

        /// <summary>Largest tensor rank accepted.</summary>
        public const uint MaxDims = 8;

        /// <summary>Arrays up to this many elements are kept in the report. Larger arrays are counted and skipped.</summary>
        public const int MaxStoredArray = 64;

        /// <summary>Largest safetensors JSON header accepted, in bytes.</summary>
        public const ulong MaxSafetensorsHeaderBytes = 100UL << 20;

        /// <summary>Largest tensor count in a safetensors header.</summary>
        public const int MaxSafetensorsTensors = 100_000;

        /// <summary>Largest A12 JSON header accepted, in bytes.</summary>
        public const int MaxA12HeaderBytes = 64 * 1024 * 1024;

        /// <summary>Bytes in the trailing SHA-256 checksum of an A12 file.</summary>
        public const int A12TrailerBytes = 32;
    }
}
