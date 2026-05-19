using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using CodeChingu.Actions;

namespace CodeChingu.Providers
{
    /// <summary>
    /// OpenAI-compatible HTTP provider implementation.
    /// Works with OpenAI API and compatible endpoints (e.g., Azure OpenAI, local LLM servers).
    /// </summary>
    public class OpenAIProvider : IProvider
    {
        private readonly ProviderSettings settings;

        public OpenAIProvider(ProviderSettings settings)
        {
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public string Name => settings.Provider switch
        {
            ProviderKind.OpenRouter => "OpenRouter",
            ProviderKind.OpenRouterFree => "OpenRouter (Free)",
            ProviderKind.OpenAICompatible => "OpenAI-compatible",
            _ => "OpenAI"
        };

        public bool SupportsStreaming => true;

        public async Task<ProviderResponse> SendChatCompletionAsync(
            List<ChatMessage> messages,
            float temperature = 0.7f,
            int? maxTokens = null,
            ReasoningEffort reasoningEffort = ReasoningEffort.Balanced,
            CancellationToken cancellationToken = default)
        {
            if (!settings.IsValid)
            {
                return new ProviderResponse
                {
                    Success = false,
                    ErrorMessage = "Invalid provider settings. Please configure provider, API key, base URL, and model."
                };
            }

            using var httpClient = CreateHttpClient();

            try
            {
                var requestBody = BuildRequestBody(messages, temperature, maxTokens, stream: false, reasoningEffort);

                var json = JsonConvert.SerializeObject(requestBody);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync(BuildEndpoint("chat/completions"), content, cancellationToken);
                var responseJson = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    return new ProviderResponse
                    {
                        Success = false,
                        ErrorMessage = $"HTTP {response.StatusCode}: {responseJson}"
                    };
                }

                var apiResponse = JsonConvert.DeserializeObject<OpenAIApiResponse>(responseJson);
                return new ProviderResponse
                {
                    Success = true,
                    Content = apiResponse.Choices?[0]?.Message?.Content ?? "No response content",
                    Model = apiResponse.Model,
                    UsagePromptTokens = apiResponse.Usage?.PromptTokens ?? 0,
                    UsageCompletionTokens = apiResponse.Usage?.CompletionTokens ?? 0
                };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (HttpRequestException httpEx)
            {
                return new ProviderResponse
                {
                    Success = false,
                    ErrorMessage = $"HTTP request failed: {httpEx.Message}"
                };
            }
            catch (Exception ex)
            {
                return new ProviderResponse
                {
                    Success = false,
                    ErrorMessage = $"Request failed: {ex.Message}"
                };
            }
        }

        public async Task<ProviderResponse> StreamChatCompletionAsync(
            List<ChatMessage> messages,
            Action<string> onToken,
            float temperature = 0.7f,
            int? maxTokens = null,
            ReasoningEffort reasoningEffort = ReasoningEffort.Balanced,
            CancellationToken cancellationToken = default)
        {
            if (!settings.IsValid)
            {
                return new ProviderResponse { Success = false, ErrorMessage = "Invalid provider settings." };
            }

            using var httpClient = CreateHttpClient();
            httpClient.Timeout = System.Threading.Timeout.InfiniteTimeSpan;

            try
            {
                var requestBody = BuildRequestBody(messages, temperature, maxTokens, stream: true, reasoningEffort);

                var json = JsonConvert.SerializeObject(requestBody);
                using var requestContent = new StringContent(json, Encoding.UTF8, "application/json");
                using var request = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint("chat/completions"))
                {
                    Content = requestContent
                };

                using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    var errBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return new ProviderResponse { Success = false, ErrorMessage = $"HTTP {(int)response.StatusCode}: {errBody}" };
                }

                var accumulated = new StringBuilder();
                using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var reader = new System.IO.StreamReader(stream);

                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line == null)
                    {
                        break;
                    }

                    if (!line.StartsWith("data: ", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var data = line.Substring(6).Trim();
                    if (string.Equals(data, "[DONE]", StringComparison.Ordinal))
                    {
                        break;
                    }

                    try
                    {
                        var chunk = JObject.Parse(data);
                        var delta = chunk["choices"]?[0]?["delta"];
                        var reasoning = (string)delta?["reasoning_content"] ?? (string)delta?["reasoning"];
                        var token = (string)delta?["content"];

                        if (!string.IsNullOrEmpty(reasoning))
                        {
                            accumulated.Append(reasoning);
                            onToken?.Invoke(reasoning);
                        }
                        if (!string.IsNullOrEmpty(token))
                        {
                            accumulated.Append(token);
                            onToken?.Invoke(token);
                        }
                    }
                    catch
                    {
                    }
                }

                return new ProviderResponse { Success = true, Content = accumulated.ToString(), Model = settings.Model };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new ProviderResponse { Success = false, ErrorMessage = $"Stream failed: {ex.Message}" };
            }
        }

        /// <summary>
        /// Builds the request body dictionary, conditionally including reasoning_effort.
        /// </summary>
        private Dictionary<string, object> BuildRequestBody(
            List<ChatMessage> messages,
            float temperature,
            int? maxTokens,
            bool stream,
            ReasoningEffort reasoningEffort)
        {
            var body = new Dictionary<string, object>
            {
                ["model"] = settings.Model,
                ["messages"] = messages?.Select(m => new Dictionary<string, string>
                {
                    ["role"] = string.IsNullOrWhiteSpace(m?.Role) ? "user" : m.Role,
                    ["content"] = m?.Content ?? string.Empty
                }).ToArray() ?? Array.Empty<object>(),
                ["temperature"] = temperature,
                ["max_tokens"] = maxTokens ?? settings.MaxTokens,
                ["stream"] = stream
            };

            // Add reasoning_effort for models that support it (OpenAI o-series, DeepSeek, etc.)
            if (reasoningEffort != ReasoningEffort.Balanced)
            {
                body["reasoning_effort"] = reasoningEffort switch
                {
                    ReasoningEffort.Fast => "low",
                    ReasoningEffort.Thorough => "high",
                    _ => "medium"
                };
            }

            return body;
        }

        public async Task<IReadOnlyList<string>> GetAvailableModelsAsync()
        {
            if (string.IsNullOrWhiteSpace(settings.ApiKey) || string.IsNullOrWhiteSpace(settings.BaseUrl))
            {
                return Array.Empty<string>();
            }

            using var httpClient = CreateHttpClient();
            var response = await httpClient.GetAsync(BuildEndpoint("models"));
            var responseJson = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"HTTP {response.StatusCode}: {responseJson}");
            }

            var payload = JObject.Parse(responseJson);
            var models = payload["data"]?
                .Children()
                .Where(IsOpenRouterModelRecentEnough)
                .Where(IsOpenRouterFreeModel)
                .Select(item => (string)item["id"])
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToArray()
                ?? Array.Empty<string>();

            return models;
        }

        public async Task<bool> TestConnectionAsync()
        {
            var testMessages = new List<ChatMessage>
            {
                new ChatMessage { Role = "user", Content = "Hello" }
            };

            var response = await SendChatCompletionAsync(testMessages, temperature: 0);
            return response.Success;
        }

        private HttpClient CreateHttpClient()
        {
            var httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromMinutes(2)
            };

            if (!string.IsNullOrWhiteSpace(settings.ApiKey))
            {
                httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {settings.ApiKey}");
            }
            return httpClient;
        }

        private string BuildEndpoint(string relativePath)
        {
            return settings.BaseUrl.TrimEnd('/') + "/" + relativePath.TrimStart('/');
        }

        private bool IsOpenRouterModelRecentEnough(JToken item)
        {
            if (settings.Provider != ProviderKind.OpenRouter)
            {
                return true;
            }

            var createdUnixSeconds = (long?)item["created"];
            if (createdUnixSeconds == null)
            {
                return true;
            }

            var cutoff = DateTimeOffset.UtcNow.AddDays(-365).ToUnixTimeSeconds();
            return createdUnixSeconds.Value >= cutoff;
        }

        private bool IsOpenRouterFreeModel(JToken item)
        {
            if (settings.Provider != ProviderKind.OpenRouterFree)
            {
                return true;
            }

            var id = item["id"]?.ToString();
            if (id != null && id.EndsWith(":free", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var pricing = item["pricing"];
            if (pricing != null)
            {
                var prompt = pricing["prompt"]?.ToString();
                var completion = pricing["completion"]?.ToString();
                if ((prompt == "0" || prompt == "0.0") && (completion == "0" || completion == "0.0"))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Internal classes for JSON deserialization of OpenAI API responses.
    /// </summary>
    internal class OpenAIApiResponse
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("model")]
        public string Model { get; set; }

        [JsonProperty("choices")]
        public List<OpenAIChoice> Choices { get; set; }

        [JsonProperty("usage")]
        public OpenAIUsage Usage { get; set; }
    }

    internal class OpenAIChoice
    {
        [JsonProperty("message")]
        public OpenAIMessage Message { get; set; }
    }

    internal class OpenAIMessage
    {
        [JsonProperty("role")]
        public string Role { get; set; }

        [JsonProperty("content")]
        public string Content { get; set; }
    }

    internal class OpenAIUsage
    {
        [JsonProperty("prompt_tokens")]
        public int PromptTokens { get; set; }

        [JsonProperty("completion_tokens")]
        public int CompletionTokens { get; set; }

        [JsonProperty("total_tokens")]
        public int TotalTokens { get; set; }
    }
}
