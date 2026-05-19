using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CodeChingu.Providers;
using CodeChingu.Services;
using Microsoft.VisualStudio.Shell;

namespace CodeChingu.Actions
{
    /// <summary>
    /// Service for executing AI actions (Explain, Rewrite, Generate).
    /// </summary>
    public interface IActionService
    {
        /// <summary>
        /// Explains the selected code or entire document.
        /// </summary>
        Task<ProviderResponse> ExplainAsync(EditorContext context, string userPrompt = null, ActionRequestOptions requestOptions = null);

        /// <summary>
        /// Rewrites the selected code.
        /// </summary>
        Task<ProviderResponse> RewriteAsync(EditorContext context, string instructions = null, ActionRequestOptions requestOptions = null);

        /// <summary>
        /// Generates code or answers questions using current file and workspace context.
        /// </summary>
        Task<ProviderResponse> GenerateAsync(
            string prompt,
            EditorContext context = null,
            CodebaseContext codebaseContext = null,
            ActionRequestOptions requestOptions = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Rewrites selected code or the whole active file as requested.
        /// </summary>
        Task<ProviderResponse> ModifyAsync(
            EditorContext context,
            string instructions,
            CodebaseContext codebaseContext = null,
            ActionRequestOptions requestOptions = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reviews selected code or the current file.
        /// </summary>
        Task<ProviderResponse> ReviewAsync(
            EditorContext context,
            string instructions = null,
            CodebaseContext codebaseContext = null,
            ActionRequestOptions requestOptions = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reviews a git diff or other diff-style change set.
        /// </summary>
        Task<ProviderResponse> ReviewDiffAsync(
            string diffText,
            string instructions = null,
            CodebaseContext codebaseContext = null,
            ActionRequestOptions requestOptions = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Streams a Generate response, invoking onToken for each received token.
        /// Returns the full accumulated response.
        /// </summary>
        Task<ProviderResponse> StreamGenerateAsync(
            string prompt,
            EditorContext context,
            CodebaseContext codebaseContext,
            ActionRequestOptions requestOptions,
            Action<string> onToken,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Streams a Modify response, invoking onToken for each received token.
        /// </summary>
        Task<ProviderResponse> StreamModifyAsync(
            EditorContext context,
            string instructions,
            CodebaseContext codebaseContext,
            ActionRequestOptions requestOptions,
            Action<string> onToken,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Streams a Review response, invoking onToken for each received token.
        /// </summary>
        Task<ProviderResponse> StreamReviewAsync(
            EditorContext context,
            string instructions,
            CodebaseContext codebaseContext,
            ActionRequestOptions requestOptions,
            Action<string> onToken,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Streams an Explain response, invoking onToken for each received token.
        /// </summary>
        Task<ProviderResponse> StreamExplainAsync(
            EditorContext context,
            string userPrompt,
            ActionRequestOptions requestOptions,
            Action<string> onToken,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Returns whether the current provider supports streaming.
        /// </summary>
        Task<bool> ProviderSupportsStreamingAsync();
    }

    /// <summary>
    /// Implementation of IActionService.
    /// </summary>
    public class ActionService : IActionService
    {
        private const int MaxHistoryTurns = 20;
        private const int MaxHistoryMessageChars = 8192;
        private const int MaxDiffChars = 65536;
        private const int MaxFileContextChars = 24576;

        private readonly Settings.LocalSettingsStore settingsStore;
        private IProvider provider;
        private Providers.ProviderSettings lastKnownSettings;

        public ActionService(IAsyncServiceProvider serviceProvider)
        {
            _ = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            this.settingsStore = new Settings.LocalSettingsStore();
            this.lastKnownSettings = this.settingsStore.Load();
        }

        /// <summary>
        /// Sets the provider to use for actions.
        /// </summary>
        public void SetProvider(IProvider newProvider)
        {
            this.provider = newProvider;
        }

        /// <summary>
        /// Gets the current provider settings from local storage.
        /// </summary>
        private async Task<Providers.ProviderSettings> GetProviderSettingsAsync()
        {
            return await settingsStore.LoadAsync();
        }

        /// <summary>
        /// Gets the current provider, creating one from settings if needed.
        /// </summary>
        private async Task<IProvider> GetProviderAsync(ActionRequestOptions requestOptions = null)
        {
            var settings = await GetProviderSettingsAsync();
            if (settings == null || !settings.IsValid)
            {
                return null;
            }

            var shouldRecreate =
                provider == null ||
                lastKnownSettings == null ||
                settings.Provider != lastKnownSettings.Provider ||
                settings.ApiKey != lastKnownSettings.ApiKey ||
                settings.UseCurrentLocale != lastKnownSettings.UseCurrentLocale ||
                settings.CustomInstructions != lastKnownSettings.CustomInstructions ||
                settings.BaseUrl != lastKnownSettings.BaseUrl ||
                settings.Model != lastKnownSettings.Model ||
                settings.Temperature != lastKnownSettings.Temperature ||
                settings.MaxTokens != lastKnownSettings.MaxTokens;

            if (shouldRecreate)
            {
                provider = ProviderFactory.CreateProvider(settings);
                lastKnownSettings = settings;
            }

            return provider;
        }

        public async Task<ProviderResponse> ExplainAsync(EditorContext context, string userPrompt = null, ActionRequestOptions requestOptions = null)
        {
            var settings = await GetProviderSettingsAsync();
            var provider = await GetProviderAsync();
            if (provider == null)
            {
                return CreateProviderInitializationError();
            }
            string userMessage;
            if (context.HasSelection)
            {
                userMessage = $"Explain this code:\n\n```{context.Language}\n{context.SelectedText}\n```";
            }
            else if (!string.IsNullOrEmpty(context.FullText))
            {
                userMessage = $"Explain this file ({context.FileName}):\n\n```{context.Language}\n{context.FullText}\n```";
            }
            else
            {
                return new ProviderResponse
                {
                    Success = false,
                    ErrorMessage = "No code selected and no active document found."
                };
            }

            // Append user's custom prompt if provided
            if (!string.IsNullOrWhiteSpace(userPrompt))
            {
                userMessage += $"\n\nUser request:\n{userPrompt}";
            }

            var messages = new List<ChatMessage>
            {
                new ChatMessage
                {
                    Role = "system",
                    Content = BuildSystemPrompt(
                        "You are a helpful coding assistant. Explain code clearly and concisely.",
                        settings,
                        new ActionRequestOptions { Mode = RequestMode.Ask })
                },
                new ChatMessage
                {
                    Role = "user",
                    Content = userMessage
                }
            };

            var reasoningEffort = requestOptions?.ReasoningEffort ?? ReasoningEffort.Balanced;
            return await provider.SendChatCompletionAsync(messages, settings.Temperature, settings.MaxTokens, reasoningEffort);
        }

        public async Task<ProviderResponse> RewriteAsync(EditorContext context, string instructions = null, ActionRequestOptions requestOptions = null)
        {
            var settings = await GetProviderSettingsAsync();
            var provider = await GetProviderAsync();
            if (provider == null)
            {
                return CreateProviderInitializationError();
            }

            if (!context.HasSelection)
            {
                return new ProviderResponse
                {
                    Success = false,
                    ErrorMessage = "Please select code to rewrite."
                };
            }

            var rewriteInstructions = instructions ?? "Improve this code: make it cleaner, more efficient, and follow best practices.";
            var messages = new List<ChatMessage>
            {
                new ChatMessage
                {
                    Role = "system",
                    Content = BuildSystemPrompt(
                        "You are a helpful coding assistant. Rewrite code as requested, maintaining functionality. Return only the updated code with no explanation and no markdown fences.",
                        settings,
                        new ActionRequestOptions { Mode = RequestMode.Edit })
                },
                new ChatMessage
                {
                    Role = "user",
                    Content = $"{rewriteInstructions}\n\n```{context.Language}\n{context.SelectedText}\n```"
                }
            };

            var rewriteReasoningEffort = requestOptions?.ReasoningEffort ?? ReasoningEffort.Balanced;
            return await provider.SendChatCompletionAsync(messages, settings.Temperature, settings.MaxTokens, rewriteReasoningEffort);
        }

        public async Task<ProviderResponse> ModifyAsync(
            EditorContext context,
            string instructions,
            CodebaseContext codebaseContext = null,
            ActionRequestOptions requestOptions = null,
            CancellationToken cancellationToken = default)
        {
            var provider = await GetProviderAsync(requestOptions);
            if (provider == null)
            {
                return CreateProviderInitializationError();
            }

            if (context == null)
            {
                return new ProviderResponse
                {
                    Success = false,
                    ErrorMessage = "No active editor context found."
                };
            }

            var targetCode = context.HasSelection ? context.SelectedText : context.FullText;
            if (string.IsNullOrWhiteSpace(targetCode))
            {
                return new ProviderResponse
                {
                    Success = false,
                    ErrorMessage = "No code was found to modify."
                };
            }

            var targetDescription = context.HasSelection ? "selected code" : $"entire file ({context.FileName})";
            var userInstructions = string.IsNullOrWhiteSpace(instructions)
                ? "Update this code as requested."
                : instructions;
            var currentFilePath = string.IsNullOrWhiteSpace(context.FilePath) ? context.FileName ?? "unknown" : context.FilePath;
            var workspaceContext = BuildWorkspaceContextSection(codebaseContext);
            var pinnedContext = BuildPinnedContextSection(requestOptions?.PinnedContexts);
            var settings = await GetProviderSettingsAsync();

            var messages = CreateConversationMessages(
                BuildSystemPrompt(
                    "You are a coding assistant embedded in Visual Studio. " +
                    "Use the provided current-file context and workspace search context when they are relevant. " +
                    "Always prefer surgical edits using one or more SEARCH/REPLACE blocks in this exact format:\n" +
                    "<<<<<<< SEARCH\n" +
                    "exact existing text\n" +
                    "=======\n" +
                    "new text\n" +
                    ">>>>>>> REPLACE\n" +
                    "To edit a different file, add its relative path in brackets after SEARCH:\n" +
                    "<<<<<<< SEARCH [relative/path/to/OtherFile.cs]\n" +
                    "exact existing text\n" +
                    "=======\n" +
                    "new text\n" +
                    ">>>>>>> REPLACE\n" +
                    "If the user selected code, your SEARCH block must exactly match existing lines from or around the selection to anchor your changes. " +
                    "Return the full updated file ONLY when the change is extremely broad. Do not include commentary or markdown fences around the final edit.",
                    settings,
                    requestOptions),
                requestOptions,
                BuildUserMessage(
                    $"User request:\n{userInstructions}\n\n" +
                    $"Target: {targetDescription}\n" +
                    $"Current file path: {currentFilePath}\n" +
                    $"{(context.HasSelection ? $"Selection offset: {context.SelectionStart}, length: {context.SelectionLength}\n" : string.Empty)}\n" +
                    $"Target code:\n```{context.Language}\n{targetCode}\n```\n\n" +
                    workspaceContext + pinnedContext,
                    requestOptions));

            var modifyReasoningEffort = requestOptions?.ReasoningEffort ?? ReasoningEffort.Balanced;
            return await provider.SendChatCompletionAsync(messages, settings.Temperature, settings.MaxTokens, modifyReasoningEffort, cancellationToken);
        }

        public async Task<ProviderResponse> ReviewAsync(
            EditorContext context,
            string instructions = null,
            CodebaseContext codebaseContext = null,
            ActionRequestOptions requestOptions = null,
            CancellationToken cancellationToken = default)
        {
            var provider = await GetProviderAsync(requestOptions);
            if (provider == null)
            {
                return CreateProviderInitializationError();
            }

            if (context == null)
            {
                return new ProviderResponse
                {
                    Success = false,
                    ErrorMessage = "No active editor context found."
                };
            }

            var reviewTarget = context.HasSelection ? context.SelectedText : context.FullText;
            if (string.IsNullOrWhiteSpace(reviewTarget))
            {
                return new ProviderResponse
                {
                    Success = false,
                    ErrorMessage = "No code was found to review."
                };
            }

            var reviewInstructions = string.IsNullOrWhiteSpace(instructions)
                ? "Review this code and list concrete bugs, risks, regressions, and missing tests."
                : instructions;
            var settings = await GetProviderSettingsAsync();
            var workspaceContext = BuildWorkspaceContextSection(codebaseContext);
            var pinnedContext = BuildPinnedContextSection(requestOptions?.PinnedContexts);

            var messages = CreateConversationMessages(
                BuildSystemPrompt(
                    "You are a senior code reviewer embedded in Visual Studio. " +
                    "Prioritize findings: bugs, regressions, risky assumptions, and missing tests. " +
                    "Lead with findings ordered by severity. Be direct and concise.",
                    settings,
                    requestOptions),
                requestOptions,
                BuildUserMessage(
                    $"Review request:\n{reviewInstructions}\n\n" +
                    $"Scope: {(context.HasSelection ? "selected code" : $"current file ({context.FileName})")}\n" +
                    $"File: {(string.IsNullOrWhiteSpace(context.FilePath) ? context.FileName ?? "unknown" : context.FilePath)}\n" +
                    $"Code to review:\n```{context.Language}\n{reviewTarget}\n```\n\n" +
                    workspaceContext + pinnedContext,
                    requestOptions));

            var reviewReasoningEffort = requestOptions?.ReasoningEffort ?? ReasoningEffort.Balanced;
            return await provider.SendChatCompletionAsync(messages, settings.Temperature, settings.MaxTokens, reviewReasoningEffort, cancellationToken);
        }

        public async Task<ProviderResponse> ReviewDiffAsync(
            string diffText,
            string instructions = null,
            CodebaseContext codebaseContext = null,
            ActionRequestOptions requestOptions = null,
            CancellationToken cancellationToken = default)
        {
            var provider = await GetProviderAsync(requestOptions);
            if (provider == null)
            {
                return CreateProviderInitializationError();
            }

            if (string.IsNullOrWhiteSpace(diffText))
            {
                return new ProviderResponse
                {
                    Success = false,
                    ErrorMessage = "No diff content was available to review."
                };
            }

            var reviewInstructions = string.IsNullOrWhiteSpace(instructions)
                ? "Review this git diff and list concrete bugs, regressions, risky assumptions, and missing tests."
                : instructions;
            var settings = await GetProviderSettingsAsync();
            var workspaceContext = BuildWorkspaceContextSection(codebaseContext);
            var pinnedContext = BuildPinnedContextSection(requestOptions?.PinnedContexts);

            var messages = CreateConversationMessages(
                BuildSystemPrompt(
                    "You are a senior code reviewer embedded in Visual Studio. " +
                    "You are reviewing a diff rather than a complete file. " +
                    "Prioritize findings: bugs, regressions, risky assumptions, and missing tests. " +
                    "Lead with findings ordered by severity. Be direct and concise.",
                    settings,
                    requestOptions),
                requestOptions,
                BuildUserMessage(
                    $"Review request:\n{reviewInstructions}\n\n" +
                    $"Diff to review:\n```diff\n{TruncateForPrompt(diffText, MaxDiffChars)}\n```\n\n" +
                    workspaceContext + pinnedContext,
                    requestOptions));

            var diffReviewReasoningEffort = requestOptions?.ReasoningEffort ?? ReasoningEffort.Balanced;
            return await provider.SendChatCompletionAsync(messages, settings.Temperature, settings.MaxTokens, diffReviewReasoningEffort, cancellationToken);
        }

        public async Task<ProviderResponse> GenerateAsync(
            string prompt,
            EditorContext context = null,
            CodebaseContext codebaseContext = null,
            ActionRequestOptions requestOptions = null,
            CancellationToken cancellationToken = default)
        {
            var provider = await GetProviderAsync(requestOptions);
            if (provider == null)
            {
                return CreateProviderInitializationError();
            }

            if (string.IsNullOrWhiteSpace(prompt))
            {
                return new ProviderResponse
                {
                    Success = false,
                    ErrorMessage = "Please enter a prompt for code generation."
                };
            }

            var contextInfo = string.Empty;
            if (context != null && !string.IsNullOrEmpty(context.FullText))
            {
                var filePath = string.IsNullOrWhiteSpace(context.FilePath) ? context.FileName ?? "unknown" : context.FilePath;
                var truncated = TruncateForPrompt(context.FullText, MaxFileContextChars);
                contextInfo =
                    $"Current file context:\n" +
                    $"File: {filePath}\n" +
                    $"```{context.Language}\n{truncated}\n```";
            }

            var workspaceContext = BuildWorkspaceContextSection(codebaseContext);
            var pinnedContext = BuildPinnedContextSection(requestOptions?.PinnedContexts);
            var settings = await GetProviderSettingsAsync();

            var messages = CreateConversationMessages(
                BuildSystemPrompt(
                    "You are a helpful coding assistant embedded in Visual Studio. " +
                    "Answer questions about the workspace, summarize relevant code, and generate code when requested. " +
                    "When workspace search context is provided, use it to ground your answer and mention the most relevant files.",
                    settings,
                    requestOptions),
                requestOptions,
                BuildUserMessage(
                    $"User request:\n{prompt}\n\n" +
                    $"{contextInfo}\n\n" +
                    workspaceContext +
                    (string.IsNullOrEmpty(pinnedContext) ? string.Empty : "\n\n" + pinnedContext),
                    requestOptions));

            var generateReasoningEffort = requestOptions?.ReasoningEffort ?? ReasoningEffort.Balanced;
            return await provider.SendChatCompletionAsync(messages, settings.Temperature, settings.MaxTokens, generateReasoningEffort, cancellationToken);
        }

        public async Task<bool> ProviderSupportsStreamingAsync()
        {
            var p = await GetProviderAsync();
            return p?.SupportsStreaming == true;
        }

        public async Task<ProviderResponse> StreamGenerateAsync(
            string prompt,
            EditorContext context,
            CodebaseContext codebaseContext,
            ActionRequestOptions requestOptions,
            Action<string> onToken,
            CancellationToken cancellationToken = default)
        {
            var p = await GetProviderAsync(requestOptions);
            if (p == null)
            {
                return CreateProviderInitializationError();
            }

            var settings = await GetProviderSettingsAsync();
            var contextInfo = string.Empty;
            if (context != null && !string.IsNullOrEmpty(context.FullText))
            {
                var filePath = string.IsNullOrWhiteSpace(context.FilePath) ? context.FileName ?? "unknown" : context.FilePath;
                var truncated = TruncateForPrompt(context.FullText, MaxFileContextChars);
                contextInfo = $"Current file context:\nFile: {filePath}\n```{context.Language}\n{truncated}\n```";
            }

            var workspaceContext = BuildWorkspaceContextSection(codebaseContext);
            var pinnedContext = BuildPinnedContextSection(requestOptions?.PinnedContexts);
            var messages = CreateConversationMessages(
                BuildSystemPrompt(
                    "You are a helpful coding assistant embedded in Visual Studio. " +
                    "Answer questions about the workspace, summarize relevant code, and generate code when requested. " +
                    "When workspace search context is provided, use it to ground your answer and mention the most relevant files.",
                    settings,
                    requestOptions),
                requestOptions,
                BuildUserMessage($"User request:\n{prompt}\n\n{contextInfo}\n\n{workspaceContext}" + (string.IsNullOrEmpty(pinnedContext) ? string.Empty : "\n\n" + pinnedContext), requestOptions));

            var streamGenerateReasoningEffort = requestOptions?.ReasoningEffort ?? ReasoningEffort.Balanced;
            return await p.StreamChatCompletionAsync(messages, onToken, settings.Temperature, settings.MaxTokens, streamGenerateReasoningEffort, cancellationToken);
        }

        public async Task<ProviderResponse> StreamModifyAsync(
            EditorContext context,
            string instructions,
            CodebaseContext codebaseContext,
            ActionRequestOptions requestOptions,
            Action<string> onToken,
            CancellationToken cancellationToken = default)
        {
            var p = await GetProviderAsync(requestOptions);
            if (p == null)
            {
                return CreateProviderInitializationError();
            }

            if (context == null)
            {
                return new ProviderResponse { Success = false, ErrorMessage = "No active editor context found." };
            }

            var targetCode = context.HasSelection ? context.SelectedText : context.FullText;
            if (string.IsNullOrWhiteSpace(targetCode))
            {
                return new ProviderResponse { Success = false, ErrorMessage = "No code was found to modify." };
            }

            var targetDescription = context.HasSelection ? "selected code" : $"entire file ({context.FileName})";
            var userInstructions = string.IsNullOrWhiteSpace(instructions) ? "Update this code as requested." : instructions;
            var currentFilePath = string.IsNullOrWhiteSpace(context.FilePath) ? context.FileName ?? "unknown" : context.FilePath;
            var workspaceContext = BuildWorkspaceContextSection(codebaseContext);
            var pinnedContext = BuildPinnedContextSection(requestOptions?.PinnedContexts);
            var settings = await GetProviderSettingsAsync();

            var messages = CreateConversationMessages(
                BuildSystemPrompt(
                    "You are a coding assistant embedded in Visual Studio. " +
                    "Use the provided current-file context and workspace search context when they are relevant. " +
                    "Always prefer surgical edits using one or more SEARCH/REPLACE blocks in this exact format:\n" +
                    "<<<<<<< SEARCH\n" +
                    "exact existing text\n" +
                    "=======\n" +
                    "new text\n" +
                    ">>>>>>> REPLACE\n" +
                    "To edit a different file, add its relative path in brackets after SEARCH:\n" +
                    "<<<<<<< SEARCH [relative/path/to/OtherFile.cs]\n" +
                    "exact existing text\n" +
                    "=======\n" +
                    "new text\n" +
                    ">>>>>>> REPLACE\n" +
                    "If the user selected code, your SEARCH block must exactly match existing lines from or around the selection to anchor your changes. " +
                    "Return the full updated file ONLY when the change is extremely broad. Do not include commentary or markdown fences around the final edit.",
                    settings,
                    requestOptions),
                requestOptions,
                BuildUserMessage(
                    $"User request:\n{userInstructions}\n\n" +
                    $"Target: {targetDescription}\n" +
                    $"Current file path: {currentFilePath}\n" +
                    $"{(context.HasSelection ? $"Selection offset: {context.SelectionStart}, length: {context.SelectionLength}\n" : string.Empty)}\n" +
                    $"Target code:\n```{context.Language}\n{targetCode}\n```\n\n" +
                    workspaceContext + pinnedContext,
                    requestOptions));

            var streamModifyReasoningEffort = requestOptions?.ReasoningEffort ?? ReasoningEffort.Balanced;
            return await p.StreamChatCompletionAsync(messages, onToken, settings.Temperature, settings.MaxTokens, streamModifyReasoningEffort, cancellationToken);
        }

        public async Task<ProviderResponse> StreamReviewAsync(
            EditorContext context,
            string instructions,
            CodebaseContext codebaseContext,
            ActionRequestOptions requestOptions,
            Action<string> onToken,
            CancellationToken cancellationToken = default)
        {
            var p = await GetProviderAsync(requestOptions);
            if (p == null)
            {
                return CreateProviderInitializationError();
            }

            var reviewTarget = context?.HasSelection == true ? context.SelectedText : context?.FullText;
            if (string.IsNullOrWhiteSpace(reviewTarget))
            {
                return new ProviderResponse { Success = false, ErrorMessage = "No code was found to review." };
            }

            var settings = await GetProviderSettingsAsync();
            var workspaceContext = BuildWorkspaceContextSection(codebaseContext);
            var pinnedContext = BuildPinnedContextSection(requestOptions?.PinnedContexts);
            var messages = CreateConversationMessages(
                BuildSystemPrompt(
                    "You are a senior code reviewer embedded in Visual Studio. " +
                    "Prioritize findings: bugs, regressions, risky assumptions, and missing tests. " +
                    "Lead with findings ordered by severity. Be direct and concise.",
                    settings,
                    requestOptions),
                requestOptions,
                BuildUserMessage(
                    $"Review request:\n{instructions}\n\n" +
                    $"Scope: {(context?.HasSelection == true ? "selected code" : $"current file ({context?.FileName})")}\n" +
                    $"File: {context?.FilePath ?? context?.FileName ?? "unknown"}\n" +
                    $"Code to review:\n```{context?.Language}\n{reviewTarget}\n```\n\n{workspaceContext}{pinnedContext}",
                    requestOptions));

            var streamReviewReasoningEffort = requestOptions?.ReasoningEffort ?? ReasoningEffort.Balanced;
            return await p.StreamChatCompletionAsync(messages, onToken, settings.Temperature, settings.MaxTokens, streamReviewReasoningEffort, cancellationToken);
        }

        public async Task<ProviderResponse> StreamExplainAsync(
            EditorContext context,
            string userPrompt,
            ActionRequestOptions requestOptions,
            Action<string> onToken,
            CancellationToken cancellationToken = default)
        {
            var p = await GetProviderAsync(requestOptions);
            if (p == null)
            {
                return CreateProviderInitializationError();
            }

            var settings = await GetProviderSettingsAsync();
            var pinnedContext = BuildPinnedContextSection(requestOptions?.PinnedContexts);
            string userMessage;
            if (context.HasSelection)
            {
                userMessage = $"Explain this code:\n\n```{context.Language}\n{context.SelectedText}\n```";
            }
            else if (!string.IsNullOrEmpty(context.FullText))
            {
                userMessage = $"Explain this file ({context.FileName}):\n\n```{context.Language}\n{context.FullText}\n```";
            }
            else
            {
                return new ProviderResponse { Success = false, ErrorMessage = "No code selected and no active document found." };
            }

            // Append user's custom prompt if provided
            if (!string.IsNullOrWhiteSpace(userPrompt))
            {
                userMessage += $"\n\nUser request:\n{userPrompt}";
            }

            var messages = CreateConversationMessages(
                BuildSystemPrompt(
                    "You are a helpful coding assistant. Explain code clearly and concisely.",
                    settings,
                    requestOptions),
                requestOptions,
                userMessage + (string.IsNullOrEmpty(pinnedContext) ? string.Empty : "\n\n" + pinnedContext));

            var streamExplainReasoningEffort = requestOptions?.ReasoningEffort ?? ReasoningEffort.Balanced;
            return await p.StreamChatCompletionAsync(messages, onToken, settings.Temperature, settings.MaxTokens, streamExplainReasoningEffort, cancellationToken);
        }

        private static ProviderResponse CreateProviderInitializationError()
        {
            return new ProviderResponse
            {
                Success = false,
                ErrorMessage = "Could not initialize provider. Please check settings."
            };
        }

        private static string BuildWorkspaceContextSection(CodebaseContext codebaseContext)
        {
            if (codebaseContext == null)
            {
                return "Workspace search context: unavailable";
            }

            return codebaseContext.BuildPromptSection();
        }

        private static string BuildPinnedContextSection(List<CodeChingu.Services.PinnedContextEntry> pinnedContexts)
        {
            if (pinnedContexts == null || pinnedContexts.Count == 0)
            {
                return string.Empty;
            }

            var builder = new StringBuilder();
            builder.AppendLine($"Pinned context ({pinnedContexts.Count} item(s)):");
            
            foreach (var item in pinnedContexts)
            {
                builder.AppendLine($"---");
                builder.AppendLine($"File: {item.FilePath}");
                if (!string.IsNullOrWhiteSpace(item.Language))
                {
                    builder.AppendLine($"Language: {item.Language}");
                }
                builder.AppendLine($"Content:");
                builder.AppendLine($"```{item.Language}");
                builder.AppendLine(item.Content ?? string.Empty);
                builder.AppendLine($"```");
            }
            
            return builder.ToString();
        }

        private static string BuildUserMessage(string content, ActionRequestOptions requestOptions)
        {
            if (requestOptions == null || string.IsNullOrWhiteSpace(requestOptions.AdditionalContext))
            {
                return content;
            }

            return content + "\n\nPinned IDE context:\n" + requestOptions.AdditionalContext.Trim();
        }

        private static List<ChatMessage> CreateConversationMessages(string systemPrompt, ActionRequestOptions requestOptions, string currentUserMessage, string localeReminder = null)
        {
            var messages = new List<ChatMessage>
            {
                new ChatMessage
                {
                    Role = "system",
                    Content = systemPrompt
                }
            };

            AppendConversationHistory(messages, requestOptions?.ConversationHistory);

            var userContent = string.IsNullOrWhiteSpace(localeReminder)
                ? currentUserMessage
                : currentUserMessage + "\n\n" + localeReminder;

            messages.Add(new ChatMessage
            {
                Role = "user",
                Content = userContent
            });

            return messages;
        }

        private static void AppendConversationHistory(List<ChatMessage> messages, IReadOnlyList<ChatMessage> conversationHistory)
        {
            if (conversationHistory == null || conversationHistory.Count == 0)
            {
                return;
            }

            var startIndex = Math.Max(0, conversationHistory.Count - MaxHistoryTurns);
            for (var i = startIndex; i < conversationHistory.Count; i++)
            {
                var message = conversationHistory[i];
                if (message == null || string.IsNullOrWhiteSpace(message.Content))
                {
                    continue;
                }

                if (string.Equals(message.Role, "system", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                messages.Add(new ChatMessage
                {
                    Role = string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user",
                    Content = TruncateForPrompt(message.Content, MaxHistoryMessageChars)
                });
            }
        }

        private string BuildSystemPrompt(string basePrompt, ProviderSettings settings, ActionRequestOptions requestOptions)
        {
            var reasoningGuidance = BuildReasoningGuidance(requestOptions?.ReasoningEffort ?? ReasoningEffort.Balanced);
            var effectiveSettings = settings ?? lastKnownSettings;
            var mode = requestOptions?.Mode ?? RequestMode.Ask;

            // Prepend language instruction so it appears first and is not ignored by the model
            var languagePrefix = string.Empty;
            if (effectiveSettings?.UseCurrentLocale == true)
            {
                var localeName = GetWindowsUserLocaleName();
                System.Globalization.CultureInfo culture;
                try
                {
                    culture = System.Globalization.CultureInfo.GetCultureInfo(localeName);
                }
                catch
                {
                    culture = System.Globalization.CultureInfo.CurrentCulture;
                }

                languagePrefix = $"CRITICAL INSTRUCTION: You MUST always reply in {culture.DisplayName} ({culture.Name}). Never reply in English or any other language unless the user explicitly asks you to.\n\n";
            }

            var result = languagePrefix + basePrompt;

            // Add mode-specific instructions
            if (mode == RequestMode.Edit)
            {
                result += "\n\nCRITICAL: You are in EDIT mode. You MUST return only the updated code using SEARCH/REPLACE blocks. Do not include any explanation, commentary, or markdown fences outside the SEARCH/REPLACE blocks. Return only the code changes.";
            }
            else if (mode == RequestMode.Review)
            {
                result += "\n\nCRITICAL: You are in REVIEW mode. You MUST list concrete bugs, risks, regressions, and missing tests. Be direct and concise. Do not include any code unless explicitly requested.";
            }

            if (!string.IsNullOrWhiteSpace(reasoningGuidance))
            {
                result += "\n\n" + reasoningGuidance;
            }

            if (effectiveSettings != null && !string.IsNullOrWhiteSpace(effectiveSettings.CustomInstructions))
            {
                result += "\n\nAlways follow these user-specific instructions unless the current request explicitly overrides them:\n"
                          + effectiveSettings.CustomInstructions.Trim();
            }

            return result;
        }

        private string GetLocaleReminder(ProviderSettings settings)
        {
            var effectiveSettings = settings ?? lastKnownSettings;
            if (effectiveSettings?.UseCurrentLocale != true)
            {
                return null;
            }

            var localeName = GetWindowsUserLocaleName();
            System.Globalization.CultureInfo culture;
            try
            {
                culture = System.Globalization.CultureInfo.GetCultureInfo(localeName);
            }
            catch
            {
                culture = System.Globalization.CultureInfo.CurrentCulture;
            }

            return $"(Reminder: Respond in {culture.NativeName} ({culture.Name}) only.)";
        }

        private static string GetWindowsUserLocaleName()
        {
            try
            {
                var value = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Control Panel\International",
                    "LocaleName",
                    null) as string;
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
            catch
            {
            }

            var culture = System.Globalization.CultureInfo.CurrentUICulture;
            return culture.Name;
        }

        private static string BuildReasoningGuidance(ReasoningEffort reasoningEffort)
        {
            switch (reasoningEffort)
            {
                case ReasoningEffort.Fast:
                    return "Reasoning effort: fast. Prefer the shortest correct path, keep answers concise, and avoid over-analyzing.";
                case ReasoningEffort.Deep:
                    return "Reasoning effort: deep. Think carefully about edge cases, tradeoffs, and correctness before answering.";
                case ReasoningEffort.Thorough:
                    return "Reasoning effort: thorough. Exhaustively analyze all aspects, consider every edge case, and provide the most comprehensive reasoning possible.";
                default:
                    return "Reasoning effort: balanced. Optimize for clarity, correctness, and reasonable depth.";
            }
        }

        private static string TruncateForPrompt(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
            {
                return text ?? string.Empty;
            }

            return text.Substring(0, maxLength) + "\n... (truncated)";
        }
    }
}
