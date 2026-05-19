using System;
using System.Collections.Generic;
using System.Linq;

namespace CodeChingu.Providers
{
    /// <summary>
    /// Metadata for a supported provider.
    /// </summary>
    public sealed class ProviderDefinition
    {
        public ProviderDefinition(
            ProviderKind kind,
            string displayName,
            string defaultBaseUrl,
            string defaultModel,
            params string[] suggestedModels)
        {
            Kind = kind;
            DisplayName = displayName;
            DefaultBaseUrl = defaultBaseUrl;
            DefaultModel = defaultModel;
            SuggestedModels = suggestedModels ?? Array.Empty<string>();
        }

        public ProviderKind Kind { get; }
        public string DisplayName { get; }
        public string DefaultBaseUrl { get; }
        public string DefaultModel { get; }
        public IReadOnlyList<string> SuggestedModels { get; }
    }

    /// <summary>
    /// Static catalog of provider defaults and model suggestions.
    /// </summary>
    public static class ProviderCatalog
    {
        private static readonly IReadOnlyList<ProviderDefinition> DefinitionsInternal =
            new[]
            {
                new ProviderDefinition(
                    ProviderKind.OpenAI,
                    "OpenAI",
                    "https://api.openai.com/v1",
                    "gpt-4.1-mini",
                    "gpt-4.1-mini",
                    "gpt-4.1",
                    "gpt-4o-mini"),
                new ProviderDefinition(
                    ProviderKind.OpenRouter,
                    "OpenRouter",
                    "https://openrouter.ai/api/v1",
                    "openai/gpt-4.1-mini",
                    "openai/gpt-4.1-mini",
                    "anthropic/claude-sonnet-4",
                    "google/gemini-2.5-flash"),
                new ProviderDefinition(
                    ProviderKind.OpenRouterFree,
                    "OpenRouter (Free)",
                    "https://openrouter.ai/api/v1",
                    "google/gemini-2.5-flash:free",
                    "google/gemini-2.5-flash:free",
                    "deepseek/deepseek-r1:free",
                    "google/gemini-2.0-pro-exp-02-05:free"),
                new ProviderDefinition(
                    ProviderKind.Anthropic,
                    "Anthropic",
                    "https://api.anthropic.com/v1",
                    "claude-sonnet-4-20250514",
                    "claude-sonnet-4-20250514",
                    "claude-opus-4-20250514",
                    "claude-3-7-sonnet-20250219"),
                new ProviderDefinition(
                    ProviderKind.Gemini,
                    "Google Gemini",
                    "https://generativelanguage.googleapis.com/v1beta",
                    "gemini-2.5-flash",
                    "gemini-2.5-flash",
                    "gemini-2.5-pro",
                    "gemini-2.0-flash"),
                new ProviderDefinition(
                    ProviderKind.DeepSeek,
                    "DeepSeek",
                    "https://api.deepseek.com/v1",
                    "deepseek-chat",
                    "deepseek-chat",
                    "deepseek-reasoner"),
                new ProviderDefinition(
                    ProviderKind.Ollama,
                    "Ollama",
                    "http://localhost:11434/api",
                    "llama3.2",
                    "llama3.2",
                    "qwen2.5-coder",
                    "gemma3"),
                new ProviderDefinition(
                    ProviderKind.OpenAICompatible,
                    "OpenAI-compatible",
                    "https://api.openai.com/v1",
                    "gpt-4.1-mini",
                    "gpt-4.1-mini",
                    "gpt-4o-mini",
                    "local-model")
            };

        public static IReadOnlyList<ProviderDefinition> Definitions => DefinitionsInternal;

        public static ProviderDefinition GetDefinition(ProviderKind kind)
        {
            return DefinitionsInternal.FirstOrDefault(definition => definition.Kind == kind)
                ?? DefinitionsInternal[0];
        }
    }
}
