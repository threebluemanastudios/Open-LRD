using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Reasoning.Consensus;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class ConsensusTests
    {
        private const string ApproveJson = "{\"verdict\":\"APPROVE\",\"confidence\":0.9,\"normalized_claim\":\"alpha beta\",\"rationale\":\"supported\",\"contradictions\":[]}";
        private const string RejectJson = "{\"verdict\":\"REJECT\",\"confidence\":0.9,\"normalized_claim\":\"alpha beta\",\"rationale\":\"unsupported\",\"contradictions\":[]}";

        public static void RunAll()
        {
            Run("Consensus: default gateway pair uses two distinct free-model families", TestDefaults);
            Run("Consensus: gateway request shape and response parsing", TestGatewayTransport);
            Run("Consensus: OpenAI-compatible transport uses environment credentials", TestOpenAiCompatibleTransport);
            Run("Consensus: gateway HTTP failures throw and are not treated as approval", TestGatewayFailure);
            Run("Consensus: scoring thresholds, conflicts, and contradictions", TestScoring);
            Run("Consensus: async evaluation parses two verdicts and fails closed", TestAsyncEvaluation);
            Run("Consensus: transient 429/5xx retries with bounded attempts", TestRetryPolicy);
        }

        private static void TestDefaults()
        {
            IReadOnlyList<ConsensusProviderOptions> pair = ConsensusDefaults.GatewayFreePair;
            Assert(pair.Count == 2, "exactly two defaults");
            Assert(pair.All(p => p.Transport == ConsensusTransport.OpenCodeGateway), "defaults use the local gateway");
            Assert(pair.All(p => p.ProviderId == "opencode"), "defaults use the OpenCode provider");
            Assert(pair.Select(p => p.Family).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 2,
                "defaults use distinct families");
        }

        private static void TestGatewayTransport()
        {
            var handler = new StubHandler(_ => Json("{\"data\":{\"text\":\"hello\"}}"));
            var client = new ExternalModelClient(new HttpClient(handler));
            string text = client.GenerateAsync(ConsensusDefaults.GatewayPrimary, "prompt").GetAwaiter().GetResult();
            Assert(text == "hello", "gateway data.text is returned");
            Assert(handler.Calls == 1, "one gateway call");
            Assert(handler.Urls.Single().EndsWith("/api/experimental/generate/text", StringComparison.Ordinal), "gateway route is used");
            Assert(handler.Bodies.Single().Contains("deepseek-v4.1-flash-free", StringComparison.Ordinal), "model id is sent");
            Assert(handler.Bodies.Single().Contains("\"providerID\":\"opencode\"", StringComparison.Ordinal), "provider id is sent");
        }

        private static void TestOpenAiCompatibleTransport()
        {
            const string variable = "OPEN_LRD_TEST_CONSENSUS_KEY";
            string? previous = Environment.GetEnvironmentVariable(variable);
            Environment.SetEnvironmentVariable(variable, "secret-key");
            try
            {
                var handler = new StubHandler(_ => Json("{\"choices\":[{\"message\":{\"content\":\"body\"}}]}"));
                var client = new ExternalModelClient(new HttpClient(handler));
                var provider = new ConsensusProviderOptions
                {
                    Transport = ConsensusTransport.OpenAiCompatible,
                    BaseUrl = "https://example.test/v1/chat/completions",
                    ProviderId = "custom",
                    ModelId = "custom-model",
                    Family = "Custom",
                    ApiKeyEnvironmentVariable = variable,
                };
                string text = client.GenerateAsync(provider, "prompt").GetAwaiter().GetResult();
                Assert(text == "body", "chat completion content is returned");
                Assert(handler.Authorizations.Single() == "Bearer secret-key", "bearer key comes from the environment");
                Assert(handler.Bodies.Single().Contains("custom-model", StringComparison.Ordinal), "custom model id is sent");
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable, previous);
            }
        }

        private static void TestGatewayFailure()
        {
            var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
            var client = new ExternalModelClient(new HttpClient(handler));
            AssertThrows<InvalidOperationException>(() =>
                client.GenerateAsync(ConsensusDefaults.GatewayPrimary, "prompt").GetAwaiter().GetResult(),
                "gateway error is not swallowed");
        }

        private static void TestScoring()
        {
            ConsensusResult approved = ConsensusEvaluator.Evaluate(
                Verdict(ConsensusVerdict.Approve, 0.9, "alpha beta"),
                Verdict(ConsensusVerdict.Approve, 0.9, "alpha beta"));
            Assert(approved.Approved && approved.AgreementScore >= 0.999, "identical approvals promote");

            ConsensusResult conflict = ConsensusEvaluator.Evaluate(
                Verdict(ConsensusVerdict.Approve, 0.9, "alpha"),
                Verdict(ConsensusVerdict.Reject, 0.9, "alpha"));
            Assert(conflict.Status == ConsensusStatus.ConflictQuarantine, "approve/reject is a conflict");

            ConsensusResult dissimilar = ConsensusEvaluator.Evaluate(
                Verdict(ConsensusVerdict.Approve, 1.0, "alpha"),
                Verdict(ConsensusVerdict.Approve, 0.0, "beta"));
            Assert(dissimilar.Status == ConsensusStatus.RetainUntrusted && dissimilar.AgreementScore < ConsensusEvaluator.PromotionThreshold,
                "low harmony and claim similarity fall below the threshold");

            ConsensusResult penalized = ConsensusEvaluator.Evaluate(
                new ConsensusModelVerdict { Verdict = ConsensusVerdict.Approve, Confidence = 1.0, NormalizedClaim = "alpha", Contradictions = new[] { "a", "b", "c" } },
                new ConsensusModelVerdict { Verdict = ConsensusVerdict.Approve, Confidence = 1.0, NormalizedClaim = "alpha" });
            Assert(penalized.Status == ConsensusStatus.RetainUntrusted, "contradiction penalty pushes below the threshold");
        }

        private static void TestAsyncEvaluation()
        {
            var handler = new StubHandler(index => Json(index == 0
                ? "{\"data\":{\"text\":\"" + Escape(ApproveJson) + "\"}}"
                : "{\"data\":{\"text\":\"" + Escape(ApproveJson) + "\"}}"));
            var client = new ExternalModelClient(new HttpClient(handler));
            ConsensusResult result = ConsensusEvaluator.EvaluateAsync(client, ConsensusDefaults.GatewayFreePair, "claim")
                .GetAwaiter().GetResult();
            Assert(result.Approved, "two approvals promote: " + result.Message);
            Assert(handler.Calls == 2, "both slots are called");

            var sameFamily = new[]
            {
                ConsensusDefaults.GatewayPrimary,
                new ConsensusProviderOptions { Transport = ConsensusTransport.OpenCodeGateway, ModelId = "other", Family = "DeepSeek" },
            };
            ConsensusResult denied = ConsensusEvaluator.EvaluateAsync(client, sameFamily, "claim").GetAwaiter().GetResult();
            Assert(!denied.Approved && denied.Status == ConsensusStatus.RetainUntrusted, "same family fails closed");

            var malformedHandler = new StubHandler(_ => Json("{\"data\":{\"text\":\"not json\"}}"));
            var malformedClient = new ExternalModelClient(new HttpClient(malformedHandler));
            ConsensusResult malformed = ConsensusEvaluator.EvaluateAsync(malformedClient, ConsensusDefaults.GatewayFreePair, "claim")
                .GetAwaiter().GetResult();
            Assert(!malformed.Approved && malformed.Message.Contains("failed closed", StringComparison.Ordinal),
                "malformed verdicts fail closed");
        }

        private static void TestRetryPolicy()
        {
            var retrying = new StubHandler(index => index < 2
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : Json("{\"data\":{\"text\":\"recovered\"}}"));
            var client = new ExternalModelClient(new HttpClient(retrying));
            string text = client.GenerateAsync(ConsensusDefaults.GatewayPrimary, "prompt").GetAwaiter().GetResult();
            Assert(text == "recovered" && retrying.Calls == 3, "503 retries exactly twice then succeeds");

            var fatal = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest));
            var fatalClient = new ExternalModelClient(new HttpClient(fatal));
            AssertThrows<InvalidOperationException>(() =>
                fatalClient.GenerateAsync(ConsensusDefaults.GatewayPrimary, "prompt").GetAwaiter().GetResult(),
                "4xx is terminal");
            Assert(fatal.Calls == 1, "4xx is not retried");
        }

        private static ConsensusModelVerdict Verdict(ConsensusVerdict verdict, double confidence, string claim) =>
            new ConsensusModelVerdict { Verdict = verdict, Confidence = confidence, NormalizedClaim = claim };

        private static string Escape(string value) =>
            value.Replace("\\", "\\\\", StringComparison.Ordinal)
                 .Replace("\"", "\\\"", StringComparison.Ordinal);

        private static HttpResponseMessage Json(string body) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly Func<int, HttpResponseMessage> responder;

            public StubHandler(Func<int, HttpResponseMessage> responder)
            {
                this.responder = responder;
            }

            public int Calls { get; private set; }

            public List<string> Bodies { get; } = new List<string>();

            public List<string> Urls { get; } = new List<string>();

            public List<string> Authorizations { get; } = new List<string>();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                int index = Calls++;
                Urls.Add(request.RequestUri?.ToString() ?? "");
                Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
                Authorizations.Add(request.Headers.TryGetValues("Authorization", out IEnumerable<string>? values)
                    ? string.Join(",", values)
                    : "");
                return responder(index);
            }
        }
    }
}
