using System;

namespace OPEN_LRD.Foundations
{
    /// <summary>
    /// Thrown when an expression calls an allowlisted skill function with arguments that exceed the bounded
    /// expression-call limits. It derives from <see cref="FormatException"/> so evaluation fails closed instead of
    /// being silently treated as an unresolved call.
    /// </summary>
    public sealed class ExpressionCallLimitException : FormatException
    {
        /// <summary>Creates an exception with a message that names the limit that was exceeded.</summary>
        /// <param name="message">Description of the problem.</param>
        public ExpressionCallLimitException(string message) : base(message) { }
    }
}
