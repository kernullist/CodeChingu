using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CodeChingu.Providers;
using CodeChingu.Services;

namespace CodeChingu
{
    public partial class ToolWindowControl
    {
        private async Task<bool> TryExecuteSlashCommandAsync(string prompt)
        {
            if (string.IsNullOrWhiteSpace(prompt))
            {
                return false;
            }

            var trimmed = prompt.Trim();
            if (!trimmed.StartsWith("/", StringComparison.Ordinal))
            {
                return false;
            }

            var firstSpace = trimmed.IndexOf(' ');
            var command = (firstSpace < 0 ? trimmed.Substring(1) : trimmed.Substring(1, firstSpace - 1)).Trim().ToLowerInvariant();
            var args = firstSpace < 0 ? string.Empty : trimmed.Substring(firstSpace + 1).Trim();

            switch (command)
            {
                case "help":
                    SetResponseText(BuildSlashHelpText());
                    PromptTextBox.Clear();
                    currentSession.DraftPrompt = string.Empty;
                    return true;

                case "new":
                    SaveCurrentSessionUiState();
                    CreateNewSession(makeActive: true);
                    PromptTextBox.Clear();
                    currentSession.DraftPrompt = string.Empty;
                    return true;

                case "clear":
                    EnsureCurrentSession();
                    currentSession.Messages.Clear();
                    currentSession.DisplayText = "Chat cleared. Ask a question, request an edit, or pin context from the editor.";
                    RefreshCurrentSessionDisplay();
                    PromptTextBox.Clear();
                    currentSession.DraftPrompt = string.Empty;
                    return true;

                case "status":
                    SetResponseText(BuildStatusText(), persistToSession: false);
                    return true;

                case "mode":
                    if (!ApplyModeSlashCommand(args))
                    {
                        SetResponseText("Usage: /mode auto|ask|edit|review", persistToSession: false);
                    }
                    else
                    {
                        SetResponseText($"Mode set to {RequestModeComboBox.Text}.", persistToSession: false);
                        PromptTextBox.Clear();
                        currentSession.DraftPrompt = string.Empty;
                    }
                    return true;

                case "reasoning":
                    if (!ApplyReasoningSlashCommand(args))
                    {
                        SetResponseText("Usage: /reasoning fast|balanced|deep", persistToSession: false);
                    }
                    else
                    {
                        SetResponseText($"Reasoning set to {ReasoningComboBox.Text}.", persistToSession: false);
                        PromptTextBox.Clear();
                        currentSession.DraftPrompt = string.Empty;
                    }
                    return true;

                case "pin-selection":
                    await AddSelectionContextAsync();
                    PromptTextBox.Clear();
                    currentSession.DraftPrompt = string.Empty;
                    return true;

                case "pin-file":
                    await AddFileContextAsync();
                    PromptTextBox.Clear();
                    currentSession.DraftPrompt = string.Empty;
                    return true;

                case "clear-context":
                    if (currentSession != null)
                    {
                        currentSession.PinnedContexts.Clear();
                        RefreshPinnedContextList();
                        RefreshCurrentSessionDisplay();
                    }
                    PromptTextBox.Clear();
                    currentSession.DraftPrompt = string.Empty;
                    return true;

                case "review":
                    await ExecuteSlashReviewAsync(trimmed, args);
                    return true;

                case "explain":
                    await ExecuteSlashExplainAsync(trimmed, args);
                    return true;

                case "build":
                    await ExecuteSlashBuildAsync();
                    return true;

                case "agent":
                    if (string.IsNullOrWhiteSpace(args))
                    {
                        SetResponseText("Usage: /agent <task description>", persistToSession: false);
                        return true;
                    }

                    await ExecuteSlashAgentAsync(trimmed, args);
                    return true;

                default:
                    SetResponseText($"Unknown slash command: /{command}\n\n{BuildSlashHelpText()}", persistToSession: false);
                    return true;
            }
        }

        private async Task ExecuteSlashReviewAsync(string originalPrompt, string args)
        {
            EnsureCurrentSession();

            if (!await EnsureProviderSettingsReadyAsync())
            {
                return;
            }

            currentRequestCancellationSource = new CancellationTokenSource();
            SetRequestState(true);

            try
            {
                await RunActionWithProgress(async () =>
                {
                    var context = await editorContextService.CaptureContextAsync();
                    UpdateContextDisplay(context);
                    await UpdateProviderDisplayAsync();
                    var instructions = string.IsNullOrWhiteSpace(args)
                        ? "Review the current changes and prioritize concrete bugs, regressions, risks, and missing tests."
                        : args;
                    var codebaseContext = await BuildCodebaseContextAsync(context, instructions, currentRequestCancellationSource.Token);
                    var requestOptions = BuildActionRequestOptions();
                    var diffContext = await gitDiffService.CaptureWorkingTreeDiffAsync(context, currentRequestCancellationSource.Token);

                    ProviderResponse response;
                    if (diffContext.HasDiff)
                    {
                        ProgressLabel.Text = "Reviewing git diff...";
                        response = await actionService.ReviewDiffAsync(diffContext.DiffText, instructions, codebaseContext, requestOptions, currentRequestCancellationSource.Token);
                    }
                    else
                    {
                        ProgressLabel.Text = "Reviewing current file...";
                        var fallbackInstructions = diffContext.HasError
                            ? instructions + "\n\nGit diff was unavailable: " + diffContext.ErrorMessage
                            : instructions;
                        response = await actionService.ReviewAsync(context, fallbackInstructions, codebaseContext, requestOptions, currentRequestCancellationSource.Token);
                    }

                    editorIntegrationService.SetCurrentResponse(response.Success ? response.Content : string.Empty);
                    AppendConversationTurn(originalPrompt, BuildAssistantMessageFromResponse(response));
                    PromptTextBox.Clear();
                    currentSession.DraftPrompt = string.Empty;
                });
            }
            catch (OperationCanceledException)
            {
                AppendAssistantOnlyMessage("Review canceled.");
            }
            finally
            {
                currentRequestCancellationSource?.Dispose();
                currentRequestCancellationSource = null;
                SetRequestState(false);
            }
        }

        private bool ApplyModeSlashCommand(string args)
        {
            switch ((args ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "auto":
                    RequestModeComboBox.SelectedItem = "Auto";
                    SaveCurrentSessionUiState();
                    return true;
                case "ask":
                    RequestModeComboBox.SelectedItem = "Ask";
                    SaveCurrentSessionUiState();
                    return true;
                case "edit":
                    RequestModeComboBox.SelectedItem = "Edit";
                    SaveCurrentSessionUiState();
                    return true;
                case "review":
                    RequestModeComboBox.SelectedItem = "Review";
                    SaveCurrentSessionUiState();
                    return true;
                default:
                    return false;
            }
        }

        private bool ApplyReasoningSlashCommand(string args)
        {
            switch ((args ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "fast":
                    ReasoningComboBox.SelectedItem = "Fast";
                    SaveCurrentSessionUiState();
                    return true;
                case "balanced":
                    ReasoningComboBox.SelectedItem = "Balanced";
                    SaveCurrentSessionUiState();
                    return true;
                case "deep":
                    ReasoningComboBox.SelectedItem = "Deep";
                    SaveCurrentSessionUiState();
                    return true;
                default:
                    return false;
            }
        }

        private string BuildStatusText()
        {
            EnsureCurrentSession();
            var builder = new StringBuilder();
            builder.AppendLine($"Session: {currentSession.Title}");
            builder.AppendLine($"Mode: {RequestModeComboBox.Text}");
            builder.AppendLine($"Reasoning: {ReasoningComboBox.Text}");
            builder.AppendLine($"Messages: {currentSession.Messages.Count}");
            builder.AppendLine($"Pinned context: {currentSession.PinnedContexts.Count}");
            var settings = settingsStore.Load();
            builder.AppendLine($"Auto codebase context: {(settings.AutoCodebaseContextEnabled ? "on" : "off")}");
            builder.AppendLine();
            builder.Append(BuildSlashHelpText());
            return builder.ToString().TrimEnd();
        }

        private async Task ExecuteSlashBuildAsync()
        {
            EnsureCurrentSession();

            var workspaceRoot = lastCodebaseContext?.WorkspaceRoot ?? string.Empty;
            var solutionPath = BuildService.FindSolutionFile(workspaceRoot);

            if (string.IsNullOrWhiteSpace(solutionPath))
            {
                SetResponseText(
                    "No .sln file found in workspace root. Enable codebase context so the workspace root is known.",
                    persistToSession: false);
                PromptTextBox.Clear();
                currentSession.DraftPrompt = string.Empty;
                return;
            }

            if (!await EnsureProviderSettingsReadyAsync())
            {
                return;
            }

            currentRequestCancellationSource = new CancellationTokenSource();
            SetRequestState(true);

            try
            {
                await RunActionWithProgress(async () =>
                {
                    ProgressLabel.Text = "Building...";
                    SetResponseText($"Running MSBuild on {System.IO.Path.GetFileName(solutionPath)}...", persistToSession: false);

                    var buildResult = await BuildService.RunAsync(solutionPath, "Debug", currentRequestCancellationSource.Token);

                    if (buildResult.ErrorMessage != null)
                    {
                        AppendConversationTurn("/build", $"Build failed to start: {buildResult.ErrorMessage}");
                        PromptTextBox.Clear();
                        currentSession.DraftPrompt = string.Empty;
                        return;
                    }

                    var errorCount = buildResult.Diagnostics.Count(d => d.Severity == "error");
                    var warningCount = buildResult.Diagnostics.Count(d => d.Severity == "warning");
                    var buildSummary = $"Build {(buildResult.Success ? "succeeded" : "failed")}: {errorCount} error(s), {warningCount} warning(s)";

                    if (!buildResult.Success && errorCount > 0)
                    {
                        var diagText = new StringBuilder();
                        diagText.AppendLine("Build errors:");
                        foreach (var diag in buildResult.Diagnostics.Where(d => d.Severity == "error"))
                        {
                            diagText.AppendLine($"  {diag.FilePath}({diag.Line},{diag.Column}): {diag.Code}: {diag.Message}");
                        }

                        ProgressLabel.Text = "Analyzing errors...";
                        var context = await editorContextService.CaptureContextAsync();
                        var codebaseContext = await BuildCodebaseContextAsync(context, diagText.ToString(), currentRequestCancellationSource.Token);
                        var requestOptions = BuildActionRequestOptions();
                        var aiPrompt = $"The build failed. Please diagnose and fix these errors:\n\n{diagText}";

                        ProviderResponse response;
                        if (await actionService.ProviderSupportsStreamingAsync())
                        {
                            response = await StreamToUiAsync(
                                (tok, ct) => actionService.StreamGenerateAsync(aiPrompt, context, codebaseContext, requestOptions, tok, ct),
                                currentRequestCancellationSource.Token);
                        }
                        else
                        {
                            response = await actionService.GenerateAsync(aiPrompt, context, codebaseContext, requestOptions, currentRequestCancellationSource.Token);
                        }

                        AppendConversationTurn($"/build → {errorCount} error(s)", BuildAssistantMessageFromResponse(response));
                    }
                    else
                    {
                        AppendConversationTurn("/build", buildSummary);
                    }

                    PromptTextBox.Clear();
                    currentSession.DraftPrompt = string.Empty;
                });
            }
            catch (OperationCanceledException)
            {
                AppendAssistantOnlyMessage("Build canceled.");
            }
            finally
            {
                currentRequestCancellationSource?.Dispose();
                currentRequestCancellationSource = null;
                SetRequestState(false);
            }
        }

        private async Task ExecuteSlashAgentAsync(string originalPrompt, string userTask)
        {
            EnsureCurrentSession();

            if (!await EnsureProviderSettingsReadyAsync())
            {
                return;
            }

            currentRequestCancellationSource = new CancellationTokenSource();
            SetRequestState(true);

            try
            {
                await RunActionWithProgress(async () =>
                {
                    var settings = await settingsStore.LoadAsync();
                    var agentProvider = ProviderFactory.CreateProvider(settings);
                    var workspaceRoot = lastCodebaseContext?.WorkspaceRoot ?? string.Empty;
                    var agentService = new AgentToolService(codebaseContextService, workspaceRoot);

                    var messages = new List<ChatMessage>
                    {
                        new ChatMessage { Role = "system", Content = AgentToolService.BuildAgentSystemPrompt() }
                    };

                    // Add recent session history as context (last 6 messages)
                    var historyStart = Math.Max(0, currentSession.Messages.Count - 6);
                    for (var i = historyStart; i < currentSession.Messages.Count; i++)
                    {
                        var msg = currentSession.Messages[i];
                        messages.Add(new ChatMessage { Role = msg.Role, Content = msg.Content });
                    }

                    messages.Add(new ChatMessage { Role = "user", Content = userTask });

                    var progressText = new StringBuilder();
                    var agentResult = await agentService.RunAgentLoopAsync(
                        agentProvider,
                        messages,
                        settings.Temperature,
                        settings.MaxTokens,
                        progress =>
                        {
                            progressText.Append(progress);
                            var snapshot = progressText.ToString();
                            Dispatcher.BeginInvoke(new Action(() => SetResponseText(snapshot, persistToSession: false)));
                        },
                        currentRequestCancellationSource.Token);

                    AppendConversationTurn(originalPrompt, agentResult);
                    PromptTextBox.Clear();
                    currentSession.DraftPrompt = string.Empty;
                });
            }
            catch (OperationCanceledException)
            {
                AppendAssistantOnlyMessage("Agent canceled.");
            }
            finally
            {
                currentRequestCancellationSource?.Dispose();
                currentRequestCancellationSource = null;
                SetRequestState(false);
            }
        }

        private async Task ExecuteSlashExplainAsync(string originalPrompt, string args)
        {
            EnsureCurrentSession();

            if (!await EnsureProviderSettingsReadyAsync())
            {
                return;
            }

            currentRequestCancellationSource = new CancellationTokenSource();
            SetRequestState(true);

            try
            {
                await RunActionWithProgress(async () => {
                    var context = await editorContextService.CaptureContextAsync();
                    UpdateContextDisplay(context);
                    await UpdateProviderDisplayAsync();
                    var instructions = string.IsNullOrWhiteSpace(args)
                        ? "Explain the selected code or file clearly and concisely."
                        : args;
                    var codebaseContext = await BuildCodebaseContextAsync(context, instructions, currentRequestCancellationSource.Token);
                    var requestOptions = BuildActionRequestOptions();

                    ProviderResponse response;
                    if (await actionService.ProviderSupportsStreamingAsync())
                    {
                        response = await StreamToUiAsync(
                            (tok, ct) => actionService.StreamExplainAsync(context, instructions, requestOptions, tok, ct),
                            currentRequestCancellationSource.Token);
                    }
                    else
                    {
                        response = await actionService.ExplainAsync(context, instructions, requestOptions);
                    }

                    editorIntegrationService.SetCurrentResponse(response.Success ? response.Content : string.Empty);
                    AppendConversationTurn(originalPrompt, BuildAssistantMessageFromResponse(response));
                    PromptTextBox.Clear();
                    currentSession.DraftPrompt = string.Empty;
                });
            }
            catch (OperationCanceledException)
            {
                AppendAssistantOnlyMessage("Explain canceled.");
            }
            finally
            {
                currentRequestCancellationSource?.Dispose();
                currentRequestCancellationSource = null;
                SetRequestState(false);
            }
        }

        private static string BuildSlashHelpText()
        {
            return string.Join(
                Environment.NewLine,
                "Slash commands:",
                "/help",
                "/new",
                "/clear",
                "/status",
                "/mode auto|ask|edit|review|explain",
                "/reasoning fast|balanced|deep",
                "/pin-selection",
                "/pin-file",
                "/clear-context",
                "/review [extra instructions]",
                "/build  — run MSBuild, send errors to AI for analysis",
                "/agent <task>  — agentic loop with read_file/search_code/list_files tools");
        }
    }
}
