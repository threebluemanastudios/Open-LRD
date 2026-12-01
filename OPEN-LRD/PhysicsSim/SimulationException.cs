using System;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>Indicates that a simulation produced a non-finite or otherwise unusable numerical result.</summary>
    public sealed class SimulationException : Exception
    {
        /// <summary>Creates a simulation exception with a message.</summary>
        public SimulationException(string message) : base(message) { }

        /// <summary>Creates a simulation exception with a message and an inner cause.</summary>
        public SimulationException(string message, Exception innerException) : base(message, innerException) { }
    }
}
