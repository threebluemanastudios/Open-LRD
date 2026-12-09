using System;

namespace OPEN_LRD.Skills
{
    /// <summary>Capability tier of an allowlisted tool call.</summary>
    public enum DictionaryToolEffect
    {
        /// <summary>Read-only inspection. Always allowed while knowledge tools are enabled.</summary>
        Read = 0,

        /// <summary>Stage or edit untrusted boxes. Disabled unless explicitly enabled.</summary>
        Stage = 1,

        /// <summary>Promote an untrusted candidate to trusted state. Disabled unless explicitly enabled with approval.</summary>
        Trust = 2,

        /// <summary>Write or create files. Disabled unless explicitly enabled with per-call approval.</summary>
        Write = 3,
    }

    /// <summary>
    /// Fail-closed policy that gates mutating tool effects. Read is always permitted; Stage and Trust default off, and
    /// Trust cannot be enabled unless Stage is also enabled. A missing policy behaves like <see cref="ReadOnly"/>.
    /// </summary>
    public sealed class DictionaryToolPolicy
    {
        /// <summary>Policy that permits read effects only. This is the default when no policy is supplied.</summary>
        public static DictionaryToolPolicy ReadOnly { get; } = new DictionaryToolPolicy(enableStageTools: false, enableTrustTools: false);

        /// <summary>Policy that permits every effect, including trust.</summary>
        public static DictionaryToolPolicy All { get; } = new DictionaryToolPolicy(enableStageTools: true, enableTrustTools: true, enableWriteTools: true);

        /// <summary>Creates a policy. Trust stays disabled unless stage is also enabled.</summary>
        /// <param name="enableStageTools">True to permit Stage/Edit effects.</param>
        /// <param name="enableTrustTools">True to permit Trust effects; ignored unless <paramref name="enableStageTools"/> is also true.</param>
        /// <param name="enableWriteTools">True to permit file-write effects when the coding policy also has an approval sink.</param>
        public DictionaryToolPolicy(bool enableStageTools, bool enableTrustTools, bool enableWriteTools = false)
        {
            EnableStageTools = enableStageTools;
            EnableTrustTools = enableStageTools && enableTrustTools;
            EnableWriteTools = enableWriteTools;
        }

        /// <summary>True when Stage/Edit effects are permitted.</summary>
        public bool EnableStageTools { get; }

        /// <summary>True when Trust effects are permitted. Requires stage to be enabled.</summary>
        public bool EnableTrustTools { get; }

        /// <summary>True when file-write effects are permitted.</summary>
        public bool EnableWriteTools { get; }

        /// <summary>Returns whether the given effect is permitted by this policy.</summary>
        /// <param name="effect">Effect tier requested by the allowlist entry.</param>
        /// <returns>True when the effect is permitted; otherwise false.</returns>
        public bool Allows(DictionaryToolEffect effect) => effect switch
        {
            DictionaryToolEffect.Read => true,
            DictionaryToolEffect.Stage => EnableStageTools,
            DictionaryToolEffect.Trust => EnableTrustTools,
            DictionaryToolEffect.Write => EnableWriteTools,
            _ => false,
        };
    }
}
