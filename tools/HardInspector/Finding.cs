using System;

namespace HardInspector
{
    /// <summary>Finding severity, ordered from least to most serious.</summary>
    public enum Severity
    {
        /// <summary>Informational observation.</summary>
        Info = 0,
        /// <summary>Weak anomaly worth reviewing.</summary>
        Warn = 1,
        /// <summary>Strong anomaly or hard failure.</summary>
        Suspect = 2,
    }

    /// <summary>One deterministic integrity finding.</summary>
    public sealed class Finding
    {
        /// <summary>Severity.</summary>
        public Severity Severity { get; init; }

        /// <summary>Check family name.</summary>
        public string Check { get; init; } = "";

        /// <summary>Tensor, region, or metadata target.</summary>
        public string Target { get; init; } = "";

        /// <summary>Observed value as text.</summary>
        public string Value { get; init; } = "";

        /// <summary>Threshold or expected value as text.</summary>
        public string Threshold { get; init; } = "";

        /// <summary>Human-readable explanation.</summary>
        public string Message { get; init; } = "";
    }
}
