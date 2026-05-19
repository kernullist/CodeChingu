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
    /// Ollama native API provider implementation.
    /// </summary>
    public class OllamaProvider : IProvider
    {
        private readonly ProviderSettings settings;

        public OllamaProvider(ProviderSettings settings)
        {
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public string Name => "Ollama";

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
                    ErrorMessage = "Invalid provider settings. Please configure provider, base URL, and model."
                };
            }

            using var httpClient = CreateHttpClient();

            try
            {
                var requestBody = new
                {
                    model = settings.Model,
                    messages = messages?.Select(message => new
                    {
                        role = message.Role ?? "user",
                        content = message.Content ?? string.Empty
                    }).Cast<object>().ToArray() ?? Array.Empty<object>(),
                    stream = false
                };

                var json = JsonConvert.SerializeObject(requestBody);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync(BuildEndpoint("chat"), content, cancellationToken);
                var responseJson = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    return new ProviderResponse
                    {
                        Success = false,
                        ErrorMessage = $"HTTP {response.StatusCode}: {responseJson}"
                    };
                }

                var payload = JObject.Parse(responseJson);
                return new ProviderResponse
                {
                    Success = true,
                    Content = (string)payload["message"]?["content"] ?? "No response content",
                    Model = (string)payload["model"] ?? settings.Model,
                    UsagePromptTokens = (int?)payload["prompt_eval_count"] ?? 0,
                    UsageCompletionTokens = (int?)payload["eval_count"] ?? 0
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
                var requestBody = new
                {
                    model = settings.Model,
                    messages = messages?.Select(m => new
                    {
                        role = m.Role ?? "user",
                        content = m.Content ?? string.Empty
                    }).Cast<object>().ToArray() ?? Array.Empty<object>(),
                    stream = true
                };

                var json = JsonConvert.SerializeObject(requestBody);
                using var requestContent = new StringContent(json, Encoding.UTF8, "application/json");
                using var request = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint("chat"))
                {
                    Content = requestContent
                };

                using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    var errBody = await response.Content.ReadAsStringAsync();
                    return new ProviderResponse { Success = false, ErrorMessage = $"HTTP {(int)response.StatusCode}: {errBody}" };
                }

                var accumulated = new StringBuilder();
                using var stream = await response.Content.ReadAsStreamAsync();
                using var reader = new System.IO.StreamReader(stream);

                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var line = await reader.ReadLineAsync();
                    if (line == null)
                    {
                        break;
                    }

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    try
                    {
                        var chunk = JObject.Parse(line);
                        var token = (string)chunk["message"]?["content"];
                        if (!string.IsNullOrEmpty(token))
                        {
                            accumulated.Append(token);
                            onToken?.Invoke(token);
                        }

                        if ((bool?)chunk["done"] == true)
                        {
                            break;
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
            if (string.IsNullOrWhiteSpace(settings.BaseUrl))
            {
                return Array.Empty<string>();
            }

            using var httpClient = CreateHttpClient();
            var response = await httpClient.GetAsync(BuildEndpoint("tags"));
            var responseJson = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"HTTP {response.StatusCode}: {responseJson}");
            }

            var payload = JObject.Parse(responseJson);
            return payload["models"]?
                .Children()
                .Select(item => (string)item["model"] ?? (string)item["name"])
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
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
    }
}
