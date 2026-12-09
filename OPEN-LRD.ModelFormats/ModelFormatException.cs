using System;

namespace OPEN_LRD.ModelFormats
{
    /// <summary>Raised when a model file is refused or its header is invalid. The message is safe to print.</summary>
    public sealed class ModelFormatException : Exception
    {
        /// <summary>Creates an exception with a user-facing message.</summary>
        /// <param name="message">What was refused and why.</param>
        public ModelFormatException(string message) : base(message) { }
    }
}
