using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OPEN_LRD.Reasoning.Consensus
{
    /// <summary>
    /// Calls one consensus model through either the local OpenCode server gateway or an OpenAI-compatible endpoint.
    /// Keys are read only from the configured environment variable and are never stored or logged here.
    /// </summary>
    public sealed class ExternalModelClient
    {
        private static readonly HttpClient SharedHttpClient = new HttpClient();

        private readonly HttpClient httpClient;

        /// <summary>Creates a client. Pass an <see cref="HttpClient"/> in tests; production uses a shared instance.</summary>
        /// <param name="httpClient">Optional HTTP client.</param>
        public ExternalModelClient(HttpClient? httpClient = null)
        {
            this.httpClient = httpClient ?? SharedHttpClient;
        }

        /// <summary>Runs one prompt through the configured transport and returns the assistant text.</summary>
        /// <param name="provider">Slot configuration.</param>
        /// <param name="prompt">Prompt text.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The model's text response.</returns>
        /// <exception cref="InvalidOperationException">Transport is disabled, misconfigured, or the endpoint returned an error.</exception>
        public async Task<string> GenerateAsync(ConsensusProviderOptions provider, string prompt,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(provider);
            ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
            return provider.Transport switch
            {
                ConsensusTransport.OpenCodeGateway => await GenerateGatewayAsync(provider, prompt, cancellationToken).ConfigureAwait(false),
                ConsensusTransport.OpenAiCompatible => await GenerateOpenAiCompatibleAsync(provider, prompt, cancellationToken).ConfigureAwait(false),
                _ => throw new InvalidOperationException("Consensus transport is disabled."),
            };
        }

        private async Task<string> GenerateGatewayAsync(ConsensusProviderOptions provider, string prompt,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(provider.ModelId))
                throw new InvalidOperationException("A consensus model id is required.");
            string text = await SendForTextAsync(() => CreateGatewayRequest(provider, prompt), provider, cancellationToken)
                .ConfigureAwait(false);
            using JsonDocument document = ParseObject(text, "gateway response");
            if (!document.RootElement.TryGetProperty("data", out JsonElement data) ||
                !data.TryGetProperty("text", out JsonElement textElement) ||
                textElement.ValueKind != JsonValueKind.String)
            {
                throw new InvalidOperationException("Consensus gateway response is missing data.text.");
            }
            return textElement.GetString() ?? string.Empty;
        }

        private async Task<string> GenerateOpenAiCompatibleAsync(ConsensusProviderOptions provider, string prompt,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(provider.ModelId))
                throw new InvalidOperationException("A consensus model id is required.");
            if (string.IsNullOrWhiteSpace(provider.ApiKeyEnvironmentVariable))
                throw new InvalidOperationException("An API-key environment variable name is required.");
            string? key = Environment.GetEnvironmentVariable(provider.ApiKeyEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException($"Environment variable '{provider.ApiKeyEnvironmentVariable}' is not set.");

            string text = await SendForTextAsync(() => CreateOpenAiRequest(provider, prompt, key), provider,
                cancellationToken).ConfigureAwait(false);
            using JsonDocument document = ParseObject(text, "chat-completions response");
            if (!document.RootElement.TryGetProperty("choices", out JsonElement choices) ||
                choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0 ||
                !choices[0].TryGetProperty("message", out JsonElement message) ||
                !message.TryGetProperty("content", out JsonElement content) ||
                content.ValueKind != JsonValueKind.String)
            {
                throw new InvalidOperationException("Consensus chat response is missing choices[0].message.content.");
            }
            return content.GetString() ?? string.Empty;
        }

        private static HttpRequestMessage CreateGatewayRequest(ConsensusProviderOptions provider, string prompt)
        {
            var request = new HttpRequestMessage(HttpMethod.Post,
                new Uri(provider.BaseUrl.TrimEnd('/') + "/api/experimental/generate/text"));
            var body = new
            {
                prompt,
                model = new
                {
                    providerID = provider.ProviderId,
                    id = provider.ModelId,
                    variant = provider.Variant,
                },
            };
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            return request;
        }

        private static HttpRequestMessage CreateOpenAiRequest(ConsensusProviderOptions provider, string prompt, string key)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, provider.BaseUrl);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            var body = new
            {
                model = provider.ModelId,
                messages = new[] { new { role = "user", content = prompt } },
                temperature = 0.1,
                response_format = new { type = "json_object" },
                stream = false,
            };
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            return request;
        }

        private async Task<string> SendForTextAsync(Func<HttpRequestMessage> requestFactory,
            ConsensusProviderOptions provider, CancellationToken cancellationToken)
        {
            const int maximumAttempts = 3;
            for (int attempt = 0; ; attempt++)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, provider.TimeoutSeconds)));
                using HttpRequestMessage request = requestFactory();
                try
                {
                    using HttpResponseMessage response = await httpClient
                        .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                        .ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        if (IsRetryable((int)response.StatusCode) && attempt < maximumAttempts - 1)
                        {
                            await DelayForRetryAsync(attempt, cancellationToken).ConfigureAwait(false);
                            continue;
                        }
                        throw new InvalidOperationException(
                            $"Consensus endpoint returned HTTP {(int)response.StatusCode}.");
                    }
                    return await ReadBoundedAsync(response.Content, Math.Max(1, provider.MaximumResponseBytes),
                        timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested &&
                    attempt < maximumAttempts - 1)
                {
                    await DelayForRetryAsync(attempt, cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException) when (attempt < maximumAttempts - 1)
                {
                    await DelayForRetryAsync(attempt, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private static bool IsRetryable(int statusCode) => statusCode == 429 || statusCode >= 500;

        private static Task DelayForRetryAsync(int attempt, CancellationToken cancellationToken) =>
            Task.Delay(TimeSpan.FromMilliseconds((attempt + 1) * 100 + Random.Shared.Next(0, 100)),
                cancellationToken);

        private static async Task<string> ReadBoundedAsync(HttpContent content, int maximumBytes, CancellationToken cancellationToken)
        {
            using Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > maximumBytes)
                    throw new InvalidOperationException("Consensus response exceeds the configured size limit.");
                buffer.Write(chunk, 0, read);
            }
            return Encoding.UTF8.GetString(buffer.ToArray());
        }

        private static JsonDocument ParseObject(string text, string description)
        {
            try
            {
                return JsonDocument.Parse(text);
            }
            catch (JsonException exception)
            {
                throw new InvalidOperationException($"Consensus {description} is not valid JSON: {exception.Message}");
            }
        }
    }

    /// <summary>Parses a strict consensus verdict JSON object from model text.</summary>
    internal static class ConsensusVerdictParser
    {
        /// <summary>Parses the first complete JSON object in <paramref name="text"/>.</summary>
        /// <param name="text">Model text, optionally wrapped in a code fence.</param>
        /// <returns>The parsed verdict.</returns>
        /// <exception cref="FormatException">No valid verdict object was found.</exception>
        internal static ConsensusModelVerdict Parse(string text)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(text);
            int start = text.IndexOf('{', StringComparison.Ordinal);
            int end = text.LastIndexOf('}');
            if (start < 0 || end <= start) throw new FormatException("Consensus response has no JSON object.");
            string json = text[start..(end + 1)];
            VerdictDto? dto;
            try
            {
                dto = JsonSerializer.Deserialize<VerdictDto>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                });
            }
            catch (JsonException exception)
            {
                throw new FormatException("Consensus verdict JSON is invalid: " + exception.Message, exception);
            }
            if (dto is null) throw new FormatException("Consensus verdict is empty.");
            ConsensusVerdict verdict = (dto.Verdict ?? "").Trim().ToUpperInvariant() switch
            {
                "APPROVE" => ConsensusVerdict.Approve,
                "REJECT" => ConsensusVerdict.Reject,
                "UNCERTAIN" => ConsensusVerdict.Uncertain,
                _ => throw new FormatException("Consensus verdict must be APPROVE, REJECT, or UNCERTAIN."),
            };
            if (dto.Confidence is null || !double.IsFinite(dto.Confidence.Value) ||
                dto.Confidence.Value < 0.0 || dto.Confidence.Value > 1.0)
            {
                throw new FormatException("Consensus confidence must be a finite number in [0, 1].");
            }
            return new ConsensusModelVerdict
            {
                Verdict = verdict,
                Confidence = dto.Confidence.Value,
                NormalizedClaim = dto.NormalizedClaim ?? "",
                Rationale = dto.Rationale ?? "",
                Contradictions = dto.Contradictions ?? Array.Empty<string>(),
            };
        }

        private sealed class VerdictDto
        {
            [System.Text.Json.Serialization.JsonPropertyName("verdict")] public string? Verdict { get; set; }
            [System.Text.Json.Serialization.JsonPropertyName("confidence")] public double? Confidence { get; set; }
            [System.Text.Json.Serialization.JsonPropertyName("normalized_claim")] public string? NormalizedClaim { get; set; }
            [System.Text.Json.Serialization.JsonPropertyName("rationale")] public string? Rationale { get; set; }
            [System.Text.Json.Serialization.JsonPropertyName("contradictions")] public string[]? Contradictions { get; set; }
        }
    }
}
