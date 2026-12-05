using System;
using System.IO;

namespace OPEN_LRD.Persistence
{
    /// <summary>
    /// Thrown when a checkpoint export cannot proceed without risking user data, for example when the
    /// requested destination already exists and is not empty. The destination is never modified when this
    /// exception is thrown.
    /// </summary>
    public sealed class CheckpointExportException : IOException
    {
        /// <summary>Creates an exception with a message that names the rejected destination.</summary>
        /// <param name="message">Description of the problem.</param>
        public CheckpointExportException(string message) : base(message) { }

        /// <summary>Creates an exception with a message and an underlying cause.</summary>
        /// <param name="message">Description of the problem.</param>
        /// <param name="innerException">The cause.</param>
        public CheckpointExportException(string message, Exception innerException) : base(message, innerException) { }
    }
}
