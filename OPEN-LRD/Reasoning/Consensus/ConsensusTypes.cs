using System;
using System.Collections.Generic;

namespace OPEN_LRD.Reasoning.Consensus
{
    /// <summary>Transport used to reach one consensus model.</summary>
    public enum ConsensusTransport
    {
        /// <summary>Use the local OpenCode server gateway, which owns provider authentication.</summary>
        OpenCodeGateway = 0,

        /// <summary>Use an OpenAI-compatible chat-completions endpoint directly.</summary>
        OpenAiCompatible = 1,

        /// <summary>Consensus is disabled for this slot; any evaluation fails closed.</summary>
        Disabled = 2,
    }

    /// <summary>Verdict returned by one consensus model.</summary>
    public enum ConsensusVerdict
    {
        /// <summary>The model approves promotion.</summary>
        Approve = 0,

        /// <summary>The model rejects promotion.</summary>
        Reject = 1,

        /// <summary>The model could not decide.</summary>
        Uncertain = 2,
    }

    /// <summary>Final outcome of a consensus evaluation.</summary>
    public enum ConsensusStatus
    {
        /// <summary>Both models approved with a sufficient score and no conflict.</summary>
        PromoteEligible = 0,

        /// <summary>Promotion is not approved; the candidate stays untrusted.</summary>
        RetainUntrusted = 1,

        /// <summary>Direct disagreement; the candidate is quarantined as untrusted.</summary>
        ConflictQuarantine = 2,
    }

    /// <summary>Configuration for one consensus model slot.</summary>
    public sealed class ConsensusProviderOptions
    {
        /// <summary>Transport used to call the model.</summary>
        public ConsensusTransport Transport { get; init; } = ConsensusTransport.OpenCodeGateway;

        /// <summary>Base URL of the local OpenCode server, or the full endpoint for the OpenAI-compatible transport.</summary>
        public string BaseUrl { get; init; } = "http://127.0.0.1:4096";

        /// <summary>Provider identifier. OpenCode gateway slots use <c>opencode</c>.</summary>
        public string ProviderId { get; init; } = "opencode";

        /// <summary>Model identifier.</summary>
        public string ModelId { get; init; } = "";

        /// <summary>Optional model variant.</summary>
        public string? Variant { get; init; }

        /// <summary>Model family used to enforce two genuinely distinct families.</summary>
        public string Family { get; init; } = "";

        /// <summary>Environment variable holding the API key for the OpenAI-compatible transport. Keys are never stored here.</summary>
        public string? ApiKeyEnvironmentVariable { get; init; }

        /// <summary>Per-call timeout in seconds.</summary>
        public int TimeoutSeconds { get; init; } = 45;

        /// <summary>Maximum accepted response size in bytes.</summary>
        public int MaximumResponseBytes { get; init; } = 64 * 1024;
    }

    /// <summary>Default consensus slots: two OpenCode free models from distinct families.</summary>
    public static class ConsensusDefaults
    {
        /// <summary>Primary default slot: DeepSeek V4.1 Flash Free.</summary>
        public static ConsensusProviderOptions GatewayPrimary { get; } = new ConsensusProviderOptions
        {
            Transport = ConsensusTransport.OpenCodeGateway,
            BaseUrl = "http://127.0.0.1:4096",
            ProviderId = "opencode",
            ModelId = "deepseek-v4.1-flash-free",
            Family = "DeepSeek",
        };

        /// <summary>Secondary default slot: Nemotron 3.5 Lightning Free.</summary>
        public static ConsensusProviderOptions GatewaySecondary { get; } = new ConsensusProviderOptions
        {
            Transport = ConsensusTransport.OpenCodeGateway,
            BaseUrl = "http://127.0.0.1:4096",
            ProviderId = "opencode",
            ModelId = "nemotron-3.5-lightning-free",
            Family = "NVIDIA",
        };

        /// <summary>Returns the two default gateway slots.</summary>
        public static IReadOnlyList<ConsensusProviderOptions> GatewayFreePair { get; } =
            Array.AsReadOnly(new[] { GatewayPrimary, GatewaySecondary });
    }

    /// <summary>One model's parsed verdict.</summary>
    public sealed class ConsensusModelVerdict
    {
        /// <summary>Verdict value.</summary>
        public ConsensusVerdict Verdict { get; init; }

        /// <summary>Model confidence in [0, 1].</summary>
        public double Confidence { get; init; }

        /// <summary>Model-normalized restatement of the claim.</summary>
        public string NormalizedClaim { get; init; } = "";

        /// <summary>Short rationale.</summary>
        public string Rationale { get; init; } = "";

        /// <summary>Claim fragments the model marks as contradictory.</summary>
        public IReadOnlyList<string> Contradictions { get; init; } = Array.Empty<string>();
    }

    /// <summary>Result of a consensus evaluation.</summary>
    public sealed class ConsensusResult
    {
        /// <summary>Creates a result.</summary>
        /// <param name="status">Final status.</param>
        /// <param name="agreementScore">Agreement score in [0, 1].</param>
        /// <param name="message">Short diagnostic message.</param>
        /// <param name="first">First model verdict, when parsed.</param>
        /// <param name="second">Second model verdict, when parsed.</param>
        public ConsensusResult(ConsensusStatus status, double agreementScore, string message,
            ConsensusModelVerdict? first = null, ConsensusModelVerdict? second = null)
        {
            Status = status;
            AgreementScore = agreementScore;
            Message = message;
            First = first;
            Second = second;
        }

        /// <summary>Final status.</summary>
        public ConsensusStatus Status { get; }

        /// <summary>Agreement score in [0, 1].</summary>
        public double AgreementScore { get; }

        /// <summary>Short diagnostic message.</summary>
        public string Message { get; }

        /// <summary>First model verdict, when parsed.</summary>
        public ConsensusModelVerdict? First { get; }

        /// <summary>Second model verdict, when parsed.</summary>
        public ConsensusModelVerdict? Second { get; }

        /// <summary>True when promotion is eligible.</summary>
        public bool Approved => Status == ConsensusStatus.PromoteEligible;
    }
}
