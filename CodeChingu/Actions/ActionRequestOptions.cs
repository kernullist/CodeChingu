using System.Collections.Generic;
using CodeChingu.Providers;

namespace CodeChingu.Actions
{
    public enum ReasoningEffort
    {
        Fast,
        Balanced,
        Deep,
        Thorough
    }

    public enum RequestMode
    {
        Auto,
        Ask,
        Edit,
        Review
    }

    public sealed class ActionRequestOptions
    {
        public IReadOnlyList<ChatMessage> ConversationHistory { get; set; } = new ChatMessage[0];
        public string AdditionalContext { get; set; } = string.Empty;
        public ReasoningEffort ReasoningEffort { get; set; } = ReasoningEffort.Balanced;
        public RequestMode Mode { get; set; } = RequestMode.Ask;
        public List<CodeChingu.Services.PinnedContextEntry> PinnedContexts { get; set; } = new List<CodeChingu.Services.PinnedContextEntry>();
    }
}
