using System;

namespace CodeChingu.Providers
{
    /// <summary>
    /// Creates provider implementations from settings.
    /// </summary>
    public static class ProviderFactory
    {
        public static IProvider CreateProvider(ProviderSettings settings)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            return settings.Provider switch
            {
                ProviderKind.OpenAI => new OpenAIProvider(settings),
                ProviderKind.OpenRouter => new OpenAIProvider(settings),
                ProviderKind.OpenRouterFree => new OpenAIProvider(settings),
                ProviderKind.Ollama => new OllamaProvider(settings),
                ProviderKind.OpenAICompatible => new OpenAIProvider(settings),
                ProviderKind.DeepSeek => new OpenAIProvider(settings),
                ProviderKind.Anthropic => new AnthropicProvider(settings),
                ProviderKind.Gemini => new GeminiProvider(settings),
                _ => new OpenAIProvider(settings)
            };
        }
    }
}
