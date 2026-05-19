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
    /// Anthropic Messages API provider implementation.
    /// </summary>
    public class AnthropicProvider : IProvider
    {
        private const string AnthropicVersion = "2023-06-01";
        private readonly ProviderSettings settings;

        public AnthropicProvider(ProviderSettings settings)
        {
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public string Name => "Anthropic";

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
                var systemText = string.Join(
                    "\n\n",
                    messages?
                        .Where(message => string.Equals(message.Role, "system", StringComparison.OrdinalIgnoreCase))
                        .Select(message => message.Content)
                        .Where(content => !string.IsNullOrWhiteSpace(content))
                    ?? Enumerable.Empty<string>());

                var apiMessages = messages?
                    .Where(message => !string.Equals(message.Role, "system", StringComparison.OrdinalIgnoreCase))
                    .Select(message => new
                    {
                        role = string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user",
                        content = message.Content ?? string.Empty
                    })
                    .Cast<object>()
                    .ToList()
                    ?? new List<object>();

                if (apiMessages.Count == 0)
                {
                    apiMessages.Add(new
                    {
                        role = "user",
                        content = "Hello"
                    });
                }

                var requestBody = BuildRequestBody(systemText, apiMessages, temperature, maxTokens, stream: false, reasoningEffort);

                var json = JsonConvert.SerializeObject(requestBody);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync(BuildEndpoint("messages"), content, cancellationToken);
                var responseJson = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    string errorMessage;
                    try
                    {
                        var errorPayload = JObject.Parse(responseJson);
                        var apiMessage = (string)errorPayload["error"]?["message"];
                        var apiType = (string)errorPayload["error"]?["type"];
                        errorMessage = !string.IsNullOrWhiteSpace(apiMessage)
                            ? $"HTTP {(int)response.StatusCode} ({apiType}): {apiMessage}"
                            : $"HTTP {(int)response.StatusCode}: {responseJson}";
                    }
                    catch
                    {
                        errorMessage = $"HTTP {(int)response.StatusCode}: {responseJson}";
                    }

                    return new ProviderResponse
                    {
                        Success = false,
                        ErrorMessage = errorMessage
                    };
                }

                var payload = JObject.Parse(responseJson);
                var text = string.Join(
                    "",
                    payload["content"]?
                        .Children()
                        .Where(item => string.Equals((string)item["type"], "text", StringComparison.OrdinalIgnoreCase))
                        .Select(item => (string)item["text"])
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                    ?? Enumerable.Empty<string>());

                return new ProviderResponse
                {
                    Success = true,
                    Content = text,
                    Model = (string)payload["model"] ?? settings.Model,
                    UsagePromptTokens = (int?)payload["usage"]?["input_tokens"] ?? 0,
                    UsageCompletionTokens = (int?)payload["usage"]?["output_tokens"] ?? 0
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
                var systemText = string.Join(
                    "\n\n",
                    messages?
                        .Where(m => string.Equals(m.Role, "system", StringComparison.OrdinalIgnoreCase))
                        .Select(m => m.Content)
                        .Where(c => !string.IsNullOrWhiteSpace(c))
                    ?? Enumerable.Empty<string>());

                var apiMessages = messages?
                    .Where(m => !string.Equals(m.Role, "system", StringComparison.OrdinalIgnoreCase))
                    .Select(m => new
                    {
                        role = string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user",
                        content = m.Content ?? string.Empty
                    })
                    .Cast<object>()
                    .ToList()
                    ?? new List<object>();

                if (apiMessages.Count == 0)
                {
                    apiMessages.Add(new { role = "user", content = "Hello" });
                }

                var requestBody = BuildRequestBody(systemText, apiMessages, temperature, maxTokens, stream: true, reasoningEffort);

                var json = JsonConvert.SerializeObject(requestBody);
                using var requestContent = new StringContent(json, Encoding.UTF8, "application/json");
                using var request = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint("messages"))
                {
                    Content = requestContent
                };

                using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    var errBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    string errorMessage;
                    try
                    {
                        var errPayload = JObject.Parse(errBody);
                        var apiMsg = (string)errPayload["error"]?["message"];
                        var apiType = (string)errPayload["error"]?["type"];
                        errorMessage = !string.IsNullOrWhiteSpace(apiMsg)
                            ? $"HTTP {(int)response.StatusCode} ({apiType}): {apiMsg}"
                            : $"HTTP {(int)response.StatusCode}: {errBody}";
                    }
                    catch
                    {
                        errorMessage = $"HTTP {(int)response.StatusCode}: {errBody}";
                    }
                    return new ProviderResponse { Success = false, ErrorMessage = errorMessage };
                }

                var accumulated = new StringBuilder();
                using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var reader = new System.IO.StreamReader(stream);

                string eventType = null;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line == null)
                    {
                        break;
                    }

                    if (line.StartsWith("event: ", StringComparison.Ordinal))
                    {
                        eventType = line.Substring(7).Trim();
                        continue;
                    }

                    if (!line.StartsWith("data: ", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (string.Equals(eventType, "message_stop", StringComparison.Ordinal))
                    {
                        break;
                    }

                    var data = line.Substring(6).Trim();
                    try
                    {
                        var chunk = JObject.Parse(data);
                        if (string.Equals((string)chunk["type"], "content_block_delta", StringComparison.Ordinal))
                        {
                            var token = (string)chunk["delta"]?["text"];
                            if (!string.IsNullOrEmpty(token))
                            {
                                accumulated.Append(token);
                                onToken?.Invoke(token);
                            }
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
                string errorMessage;
                try
                {
                    var errorPayload = JObject.Parse(responseJson);
                    var apiMessage = (string)errorPayload["error"]?["message"];
                    var apiType = (string)errorPayload["error"]?["type"];
                    errorMessage = !string.IsNullOrWhiteSpace(apiMessage)
                        ? $"HTTP {(int)response.StatusCode} ({apiType}): {apiMessage}"
                        : $"HTTP {(int)response.StatusCode}: {responseJson}";
                }
                catch
                {
                    errorMessage = $"HTTP {(int)response.StatusCode}: {responseJson}";
                }

                throw new InvalidOperationException(errorMessage);
            }

            var payload = JObject.Parse(responseJson);
            return payload["data"]?
                .Children()
                .Select(item => (string)item["id"])
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToArray()
                ?? Array.Empty<string>();
        }

        public async Task<bool> TestConnectionAsync()
        {
            var response = await SendChatCompletionAsync(
                new List<ChatMessage>
                {
                    new ChatMessage
                    {
                        Role = "user",
                        Content = "Reply with 'Test successful'."
                    }
                },
                temperature: 0);

            return response.Success;
        }

        private Dictionary<string, object> BuildRequestBody(
            string systemText,
            List<object> apiMessages,
            float temperature,
            int? maxTokens,
            bool stream,
            ReasoningEffort reasoningEffort)
        {
            var body = new Dictionary<string, object>
            {
                ["model"] = settings.Model,
                ["messages"] = apiMessages,
                ["temperature"] = temperature,
                ["max_tokens"] = maxTokens ?? settings.MaxTokens ?? 2048,
                ["stream"] = stream
            };

            if (!string.IsNullOrWhiteSpace(systemText))
            {
                body["system"] = systemText;
            }

            // Add extended thinking for Deep/Thorough reasoning effort
            if (reasoningEffort == ReasoningEffort.Deep || reasoningEffort == ReasoningEffort.Thorough)
            {
                var budgetTokens = reasoningEffort == ReasoningEffort.Thorough ? 10000 : 5000;
                body["thinking"] = new Dictionary<string, object>
                {
                    ["type"] = "enabled",
                    ["budget_tokens"] = budgetTokens
                };
            }

            return body;
        }

        private HttpClient CreateHttpClient()
        {
            var httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromMinutes(2)
            };

            httpClient.DefaultRequestHeaders.Add("x-api-key", settings.ApiKey);
            httpClient.DefaultRequestHeaders.Add("anthropic-version", AnthropicVersion);
            return httpClient;
        }

        private string BuildEndpoint(string relativePath)
        {
            return settings.BaseUrl.TrimEnd('/') + "/" + relativePath.TrimStart('/');
        }
    }
}
