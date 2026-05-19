using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using CodeChingu.Actions;

namespace CodeChingu.Providers
{
    /// <summary>
    /// Represents a message in a chat conversation.
    /// </summary>
    public class ChatMessage
    {
        [JsonProperty("role")]
        public string Role { get; set; } // "system", "user", "assistant"

        [JsonProperty("content")]
        public string Content { get; set; }
    }

    /// <summary>
    /// Represents the response from a provider.
    /// </summary>
    public class ProviderResponse
    {
        public string Content { get; set; }
        public string Model { get; set; }
        public int UsagePromptTokens { get; set; }
        public int UsageCompletionTokens { get; set; }
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
    }

    /// <summary>
    /// Interface for AI provider implementations.
    /// </summary>
    public interface IProvider
    {
        /// <summary>
        /// Gets the provider name.
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Whether this provider supports real-time token streaming.
        /// </summary>
        bool SupportsStreaming { get; }

        /// <summary>
        /// Sends a chat completion request to the provider.
        /// </summary>
        Task<ProviderResponse> SendChatCompletionAsync(
            List<ChatMessage> messages,
            float temperature = 0.7f,
            int? maxTokens = null,
            ReasoningEffort reasoningEffort = ReasoningEffort.Balanced,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Streams a chat completion, invoking onToken for each received token.
        /// For providers that do not support streaming, onToken is called once with the full response.
        /// </summary>
        Task<ProviderResponse> StreamChatCompletionAsync(
            List<ChatMessage> messages,
            Action<string> onToken,
            float temperature = 0.7f,
            int? maxTokens = null,
            ReasoningEffort reasoningEffort = ReasoningEffort.Balanced,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Returns the models available from the configured provider.
        /// </summary>
        Task<IReadOnlyList<string>> GetAvailableModelsAsync();

        /// <summary>
        /// Tests the provider connection with a simple request.
        /// </summary>
        Task<bool> TestConnectionAsync();
    }
}
