using System.Collections.Generic;
using Newtonsoft.Json;

namespace CodeChingu.Providers
{
    /// <summary>
    /// Supported LLM provider types.
    /// </summary>
    public enum ProviderKind
    {
        OpenAI,
        OpenRouter,
        OpenRouterFree,
        Anthropic,
        Gemini,
        Ollama,
        DeepSeek,
        OpenAICompatible
    }

    /// <summary>
    /// Settings for configuring AI providers.
    /// </summary>
    public class ProviderSettings
    {
        /// <summary>
        /// Selected provider type.
        /// </summary>
        public ProviderKind Provider { get; set; } = ProviderKind.OpenAI;

        /// <summary>
        /// Base URL for the API endpoint.
        /// </summary>
        public string BaseUrl { get; set; } = "https://api.openai.com/v1";

        /// <summary>
        /// API key for authentication.
        /// </summary>
        public string ApiKey { get; set; }

        /// <summary>
        /// Stored API keys per provider.
        /// </summary>
        [JsonProperty("providerApiKeys")]
        public Dictionary<string, string> ProviderApiKeys { get; set; } = new Dictionary<string, string>();

        /// <summary>
        /// Stored model selections per provider.
        /// </summary>
        [JsonProperty("providerModels")]
        public Dictionary<string, string> ProviderModels { get; set; } = new Dictionary<string, string>();

        /// <summary>
        /// Model name to use (e.g., "gpt-4", "gpt-3.5-turbo").
        /// </summary>
        public string Model { get; set; } = "gpt-4.1-mini";

        /// <summary>
        /// Temperature for response generation (0-2).
        /// </summary>
        public float Temperature { get; set; } = 0.7f;

        /// <summary>
        /// Maximum tokens in response (null for model default).
        /// </summary>
        public int? MaxTokens { get; set; }

        /// <summary>
        /// Additional instructions that are always appended to the system prompt.
        /// </summary>
        [JsonProperty("customInstructions")]
        public string CustomInstructions { get; set; } = string.Empty;

        /// <summary>
        /// Whether to instruct the AI to respond in the current user's locale.
        /// </summary>
        [JsonProperty("useCurrentLocale")]
        public bool UseCurrentLocale { get; set; } = true;

        /// <summary>
        /// Whether to automatically include codebase context in prompts.
        /// </summary>
        [JsonProperty("autoCodebaseContextEnabled")]
        public bool AutoCodebaseContextEnabled { get; set; } = true;

        /// <summary>
        /// Gets whether the selected provider generally requires an API key.
        /// </summary>
        public bool RequiresApiKey => Provider != ProviderKind.Ollama;

        /// <summary>
        /// Gets whether the settings are valid for making requests.
        /// </summary>
        public bool IsValid =>
            !string.IsNullOrWhiteSpace(BaseUrl) &&
            !string.IsNullOrWhiteSpace(Model) &&
            (!RequiresApiKey || !string.IsNullOrWhiteSpace(ApiKey));

        public string GetSavedApiKey(ProviderKind provider)
        {
            if (ProviderApiKeys == null)
            {
                return string.Empty;
            }

            return ProviderApiKeys.TryGetValue(provider.ToString(), out var apiKey)
                ? apiKey ?? string.Empty
                : string.Empty;
        }

        public void SetSavedApiKey(ProviderKind provider, string apiKey)
        {
            ProviderApiKeys ??= new Dictionary<string, string>();

            var key = provider.ToString();
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                ProviderApiKeys.Remove(key);
            }
            else
            {
                ProviderApiKeys[key] = apiKey;
            }
        }

        public string GetSavedModel(ProviderKind provider)
        {
            if (ProviderModels == null)
            {
                return string.Empty;
            }

            return ProviderModels.TryGetValue(provider.ToString(), out var model)
                ? model ?? string.Empty
                : string.Empty;
        }

        public void SetSavedModel(ProviderKind provider, string model)
        {
            ProviderModels ??= new Dictionary<string, string>();

            var key = provider.ToString();
            if (string.IsNullOrWhiteSpace(model))
            {
                ProviderModels.Remove(key);
            }
            else
            {
                ProviderModels[key] = model;
            }
        }
    }
}
