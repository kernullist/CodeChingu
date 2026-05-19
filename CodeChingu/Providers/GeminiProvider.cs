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
    /// Google Gemini API provider implementation.
    /// </summary>
    public class GeminiProvider : IProvider
    {
        private readonly ProviderSettings settings;

        public GeminiProvider(ProviderSettings settings)
        {
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public string Name => "Google Gemini";

        public bool SupportsStreaming => true;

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
                        .Where(message => string.Equals(message.Role, "system", StringComparison.OrdinalIgnoreCase))
                        .Select(message => message.Content)
                        .Where(content => !string.IsNullOrWhiteSpace(content))
                    ?? Enumerable.Empty<string>());

                var contents = messages?
                    .Where(message => !string.Equals(message.Role, "system", StringComparison.OrdinalIgnoreCase))
                    .Select(message => new
                    {
                        role = string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "model" : "user",
                        parts = new[]
                        {
                            new
                            {
                                text = message.Content ?? string.Empty
                            }
                        }
                    })
                    .Cast<object>()
                    .ToList()
                    ?? new List<object>();

                if (contents.Count == 0)
                {
                    contents.Add(new
                    {
                        role = "user",
                        parts = new[] { new { text = "Hello" } }
                    });
                }

                var requestBody = new
                {
                    systemInstruction = string.IsNullOrWhiteSpace(systemText)
                        ? null
                        : new
                        {
                            parts = new[] { new { text = systemText } }
                        },
                    contents = contents,
                    generationConfig = BuildGenerationConfig(temperature, maxTokens, reasoningEffort)
                };

                var json = JsonConvert.SerializeObject(requestBody);
                using var requestContent = new StringContent(json, Encoding.UTF8, "application/json");
                
                var endpoint = BuildEndpoint($"models/{settings.Model}:streamGenerateContent?alt=sse");
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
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

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    if (!line.StartsWith("data: ", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var data = line.Substring(6).Trim();
                    if (string.IsNullOrEmpty(data))
                    {
                        continue;
                    }

                    try
                    {
                        var chunk = JObject.Parse(data);
                        var text = string.Join(
                            "",
                            chunk["candidates"]?
                                .Children()
                                .SelectMany(c => c["content"]?["parts"]?.Children() ?? Enumerable.Empty<JToken>())
                                .Select(part => (string)part["text"])
                                .Where(value => !string.IsNullOrWhiteSpace(value))
                            ?? Enumerable.Empty<string>());

                        if (!string.IsNullOrEmpty(text))
                        {
                            accumulated.Append(text);
                            onToken?.Invoke(text);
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

                var contents = messages?
                    .Where(message => !string.Equals(message.Role, "system", StringComparison.OrdinalIgnoreCase))
                    .Select(message => new
                    {
                        role = string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "model" : "user",
                        parts = new[]
                        {
                            new
                            {
                                text = message.Content ?? string.Empty
                            }
                        }
                    })
                    .Cast<object>()
                    .ToList()
                    ?? new List<object>();

                if (contents.Count == 0)
                {
                    contents.Add(new
                    {
                        role = "user",
                        parts = new[]
                        {
                            new
                            {
                                text = "Hello"
                            }
                        }
                    });
                }

                var requestBody = new
                {
                    systemInstruction = string.IsNullOrWhiteSpace(systemText)
                        ? null
                        : new
                        {
                            parts = new[]
                            {
                                new
                                {
                                    text = systemText
                                }
                            }
                        },
                    contents = contents,
                    generationConfig = BuildGenerationConfig(temperature, maxTokens, reasoningEffort)
                };

                var json = JsonConvert.SerializeObject(requestBody);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                var endpoint = BuildEndpoint($"models/{settings.Model}:generateContent");
                var response = await httpClient.PostAsync(endpoint, content, cancellationToken);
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
                var text = string.Join(
                    "",
                    payload["candidates"]?
                        .Children()
                        .SelectMany(candidate => candidate["content"]?["parts"]?.Children() ?? Enumerable.Empty<JToken>())
                        .Select(part => (string)part["text"])
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                    ?? Enumerable.Empty<string>());

                return new ProviderResponse
                {
                    Success = true,
                    Content = text,
                    Model = settings.Model,
                    UsagePromptTokens = (int?)payload["usageMetadata"]?["promptTokenCount"] ?? 0,
                    UsageCompletionTokens = (int?)payload["usageMetadata"]?["candidatesTokenCount"] ?? 0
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

        public async Task<IReadOnlyList<string>> GetAvailableModelsAsync()
        {
            if (string.IsNullOrWhiteSpace(settings.ApiKey) || string.IsNullOrWhiteSpace(settings.BaseUrl))
            {
                return Array.Empty<string>();
            }

            using var httpClient = CreateHttpClient();
            var response = await httpClient.GetAsync(BuildEndpoint("models?pageSize=1000"));
            var responseJson = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"HTTP {response.StatusCode}: {responseJson}");
            }

            var payload = JObject.Parse(responseJson);
            return payload["models"]?
                .Children()
                .Where(item => item["supportedGenerationMethods"]?.Children().Any(method =>
                    string.Equals((string)method, "generateContent", StringComparison.OrdinalIgnoreCase)) == true)
                .Select(item => ((string)item["name"])?.Replace("models/", string.Empty))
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

            httpClient.DefaultRequestHeaders.Add("x-goog-api-key", settings.ApiKey);
            return httpClient;
        }

        private string BuildEndpoint(string relativePath)
        {
            return settings.BaseUrl.TrimEnd('/') + "/" + relativePath.TrimStart('/');
        }

        private object BuildGenerationConfig(float temperature, int? maxTokens, ReasoningEffort reasoningEffort)
        {
            var config = new Dictionary<string, object>
            {
                ["temperature"] = temperature,
                ["maxOutputTokens"] = maxTokens ?? settings.MaxTokens ?? 8192
            };

            if (reasoningEffort == ReasoningEffort.Deep)
            {
                config["thinkingConfig"] = new Dictionary<string, object> { ["thinkingBudget"] = 8192 };
            }

            return config;
        }
    }
}
