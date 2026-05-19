using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CodeChingu.Dialogs;
using CodeChingu.Providers;
using CodeChingu.Services;

namespace CodeChingu
{
    public partial class ToolWindowControl
    {
        private async Task<ProviderResponse> StreamToUiAsync(
            Func<Action<string>, CancellationToken, Task<ProviderResponse>> streamFactory,
            CancellationToken cancellationToken)
        {
            var accumulated = new StringBuilder();
            var transcriptBase = BuildCurrentSessionTranscriptBase();
            var lastFlush = DateTime.UtcNow;
            var startTime = DateTime.UtcNow;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                ProgressLabel.Text = "Connecting to provider...";
                ResponseTextBox.Text = string.Empty;
            }));

            Action<string> onToken = token =>
            {
                accumulated.Append(token);
                var now = DateTime.UtcNow;
                if ((now - lastFlush).TotalMilliseconds >= 16)
                {
                    lastFlush = now;
                    var snapshot = transcriptBase + accumulated.ToString();
                    var chars = accumulated.Length;
                    var elapsed = (now - startTime).TotalSeconds;
                    Dispatcher.InvokeAsync(() =>
                    {
                        ResponseTextBox.Text = snapshot;
                        ResponseScrollViewer.ScrollToEnd();
                        ProgressLabel.Text = $"Streaming... ({chars:N0} chars, {elapsed:F1}s elapsed)";
                    }, System.Windows.Threading.DispatcherPriority.Normal);
                }
            };

            var response = await streamFactory(onToken, cancellationToken);

            // Final flush
            var totalElapsed = (DateTime.UtcNow - startTime).TotalSeconds;
            if (response.Success)
            {
                var final = transcriptBase + (response.Content ?? accumulated.ToString());
                var totalChars = (response.Content ?? accumulated.ToString()).Length;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ResponseTextBox.Text = final;
                    ResponseScrollViewer.ScrollToEnd();
                    ProgressLabel.Text = $"Done ({totalChars:N0} chars, {totalElapsed:F1}s)";
                }));
            }
            else
            {
                Dispatcher.BeginInvoke(new Action(() =>
                    ProgressLabel.Text = $"Error after {totalElapsed:F1}s: {response.ErrorMessage}"));
            }

            return response;
        }

        private string BuildCurrentSessionTranscriptBase()
        {
            EnsureCurrentSession();
            if (currentSession == null || currentSession.Messages.Count == 0)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"Session: {currentSession.Title}");
            sb.AppendLine($"Mode: {ConvertRequestModeToText(currentSession.RequestMode)} | Reasoning: {ConvertReasoningToText(currentSession.ReasoningEffort)}");
            sb.AppendLine();

            foreach (var msg in currentSession.Messages)
            {
                var role = string.Equals(msg.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "Assistant" : "You";
                sb.AppendLine(role + ":");
                sb.AppendLine(TruncateForSessionDisplay(msg.Content, 8000));
                sb.AppendLine();
            }

            sb.AppendLine("Assistant:");
            return sb.ToString();
        }

        private async Task<bool> EnsureProviderSettingsReadyAsync()
        {
            var settings = await settingsStore.LoadAsync();
            if (settings.IsValid)
            {
                await UpdateProviderDisplayAsync();
                return true;
            }

            if (serviceProvider is CodeChinguPackage package)
            {
                var configured = await package.ShowSettingsDialogAsync();
                if (configured)
                {
                    await UpdateProviderDisplayAsync();
                    return true;
                }
            }

            MessageBox.Show(
                "Provider settings are missing or incomplete. Open Tools > CodeChingu Settings... to configure them.",
                "Provider Settings Required",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return false;
        }

        private async Task RunActionWithProgress(Func<Task> action)
        {
            ProgressLabel.Text = "Working...";

            try
            {
                await action();
            }
            finally
            {
                if (!ProgressLabel.Text.StartsWith("Streaming") &&
                    !ProgressLabel.Text.StartsWith("Done") &&
                    !ProgressLabel.Text.StartsWith("Error"))
                {
                    ProgressLabel.Text = "Ready";
                }
            }
        }

        private async Task RefreshAllContextAsync()
        {
            var context = await editorContextService.CaptureContextAsync();
            UpdateContextDisplay(context);
            await UpdateProviderDisplayAsync();
            UpdateCodebaseStatus(lastCodebaseContext);
        }

        private void UpdateContextDisplay(EditorContext context)
        {
            if (context == null)
            {
                FileNameText.Text = "No file open";
                LanguageText.Text = "Language: unknown";
                SelectionInfoText.Text = "Selection: none";
                return;
            }

            FileNameText.Text = string.IsNullOrWhiteSpace(context.FileName) ? "No file open" : context.FileName;
            LanguageText.Text = $"Language: {context.Language ?? "unknown"}";
            SelectionInfoText.Text = context.HasSelection
                ? $"Selection: {context.SelectionLength} chars"
                : "Selection: none";
        }

        private async Task UpdateProviderDisplayAsync()
        {
            var settings = await settingsStore.LoadAsync();
            ProviderInfoText.Text = $"Provider: {ProviderCatalog.GetDefinition(settings.Provider).DisplayName}";
            ModelInfoText.Text = $"Model: {(string.IsNullOrWhiteSpace(settings.Model) ? "not set" : settings.Model)}";
        }

        private void SetRequestState(bool isWorking)
        {
            isRequestInProgress = isWorking;
            SendButton.Content = isWorking ? "Stop" : "Send";
            PromptTextBox.IsEnabled = !isWorking;
            RequestModeComboBox.IsEnabled = !isWorking;
            ReasoningComboBox.IsEnabled = !isWorking;
            SessionsListBox.IsEnabled = !isWorking;
            NewChatButton.IsEnabled = !isWorking;
            AddSelectionContextButton.IsEnabled = !isWorking;
            AddFileContextButton.IsEnabled = !isWorking;
            RemoveContextButton.IsEnabled = !isWorking;
            ClearContextButton.IsEnabled = !isWorking;

            if (!isWorking &&
                !ProgressLabel.Text.StartsWith("Done") &&
                !ProgressLabel.Text.StartsWith("Error"))
            {
                ProgressLabel.Text = "Ready";
            }
        }

        private bool ShouldDeferContextRefresh()
        {
            return isRequestInProgress || PromptTextBox.IsKeyboardFocusWithin;
        }

private async Task<CodebaseContext> BuildCodebaseContextAsync(EditorContext context, string prompt, CancellationToken cancellationToken)
       {
           var settings = await settingsStore.LoadAsync();
           if (!settings.AutoCodebaseContextEnabled)
           {
               lastCodebaseContext = new CodebaseContext
               {
                   SearchEnabled = false
               };
               UpdateCodebaseStatus(lastCodebaseContext);
               return lastCodebaseContext;
           }

           ProgressLabel.Text = "Searching codebase (BM25)...";
           lastCodebaseContext = await codebaseContextService.BuildContextAsync(context, prompt, cancellationToken);
           UpdateCodebaseStatus(lastCodebaseContext);
           if (lastCodebaseContext?.Hits != null)
           {
               ProgressLabel.Text = $"Codebase search complete ??{lastCodebaseContext.Hits.Count} file(s) matched. Sending to model...";
           }

           return lastCodebaseContext;
       }

       private void UpdateCodebaseStatus(CodebaseContext context)
       {
           if (context != null)
           {
               CodeSearchStatusText.Text = context.GetDisplaySummary();
               return;
           }

           var settings = settingsStore.Load();
           CodeSearchStatusText.Text = settings.AutoCodebaseContextEnabled
               ? "Codebase: ready"
               : "Codebase: off";
       }

        private static string BuildAssistantMessageFromResponse(ProviderResponse response)
        {
            if (response == null)
            {
                return "Error: No response was returned.";
            }

            return response.Success
                ? (response.Content ?? string.Empty)
                : $"Error: {response.ErrorMessage}";
        }

        private async Task<EditRequestResult> PreviewAndApplyResponseToEditorAsync(EditorContext context, ProviderResponse response)
        {
            if (!response.Success)
            {
                editorIntegrationService.SetCurrentResponse(string.Empty);
                return new EditRequestResult
                {
                    TranscriptText = $"Error: {response.ErrorMessage}",
                    ClearPrompt = false
                };
            }

            // Check for SEARCH/REPLACE blocks.
            // Route single-file/local blocks through the normal single-file preview/apply flow,
            // and only use multi-file flow when at least one block explicitly targets another file.
            if (TryParseSearchReplaceBlocks(response.Content, out var blocks) && blocks.Count > 0)
            {
                var hasExplicitOtherFile = blocks.Any(b => !string.IsNullOrWhiteSpace(b.FilePath));

                if (hasExplicitOtherFile)
                {
                    var blocksWithPaths = new List<SearchReplaceBlock>();
                    foreach (var b in blocks)
                    {
                        blocksWithPaths.Add(new SearchReplaceBlock
                        {
                            FilePath = string.IsNullOrWhiteSpace(b.FilePath) ? (context?.FilePath ?? context?.FileName) : b.FilePath,
                            SearchText = b.SearchText,
                            ReplaceText = b.ReplaceText
                        });
                    }

                    return await ApplyMultiFileSearchReplaceAsync(context, response.Content, blocksWithPaths);
                }

                var originalCodeForLocalBlocks = context != null && context.HasSelection ? context.SelectedText : context?.FullText;
                if (!TryApplySearchReplaceBlocks(originalCodeForLocalBlocks, blocks, out var locallyUpdatedCode, out var localApplyFailure))
                {
                    editorIntegrationService.SetCurrentResponse(response.Content);
                    return new EditRequestResult
                    {
                        TranscriptText = string.IsNullOrWhiteSpace(localApplyFailure)
                            ? "The model returned SEARCH/REPLACE blocks, but applying them to the current file failed."
                            : localApplyFailure,
                        ClearPrompt = false
                    };
                }

                if (string.Equals(originalCodeForLocalBlocks ?? string.Empty, locallyUpdatedCode, StringComparison.Ordinal))
                {
                    editorIntegrationService.SetCurrentResponse(locallyUpdatedCode);
                    return new EditRequestResult
                    {
                        TranscriptText = "The model returned the same code, so nothing was changed.",
                        ClearPrompt = true
                    };
                }

                var localDiffText = BuildUnifiedDiff(originalCodeForLocalBlocks ?? string.Empty, locallyUpdatedCode);
                editorIntegrationService.SetCurrentResponse(locallyUpdatedCode);

                var localPreviewDialog = new CodeChangePreviewDialog(
                    localDiffText,
                    "Review the proposed diff and choose whether to apply it.");
                var localApproval = localPreviewDialog.ShowModal();

                if (localApproval != true)
                {
                    return new EditRequestResult
                    {
                        TranscriptText = "Prepared an edit and opened the diff preview, but you chose not to apply it.",
                        ClearPrompt = true
                    };
                }

                bool localSuccess;
                if (context != null && context.HasSelection && !string.IsNullOrWhiteSpace(context.FilePath) && context.SelectionStart > 0)
                {
                    localSuccess = await editorIntegrationService.ReplaceRangeAsync(
                        context.FilePath,
                        context.SelectionStart,
                        context.SelectionLength,
                        locallyUpdatedCode);
                }
                else if (context != null && !string.IsNullOrWhiteSpace(context.FilePath))
                {
                    localSuccess = await editorIntegrationService.ReplaceDocumentTextAsync(context.FilePath, locallyUpdatedCode);
                }
                else
                {
                    localSuccess = await editorIntegrationService.ReplaceSelectionAsync(locallyUpdatedCode);
                }

                if (!localSuccess)
                {
                    return new EditRequestResult
                    {
                        TranscriptText = "The model returned updated code, but applying it to the editor failed.",
                        ClearPrompt = false
                    };
                }

                return new EditRequestResult
                {
                    TranscriptText = BuildAppliedEditSummary(context),
                    ClearPrompt = true
                };
            }

            var originalCode = context != null && context.HasSelection ? context.SelectedText : context?.FullText;
            if (!TryResolveUpdatedCode(context, response.Content, out var updatedCode, out var extractionFailureMessage))
            {
                editorIntegrationService.SetCurrentResponse(response.Content);
                return new EditRequestResult
                {
                    TranscriptText = extractionFailureMessage,
                    ClearPrompt = false
                };
            }

            if (string.Equals(originalCode ?? string.Empty, updatedCode, StringComparison.Ordinal))
            {
                editorIntegrationService.SetCurrentResponse(updatedCode);
                return new EditRequestResult
                {
                    TranscriptText = "The model returned the same code, so nothing was changed.",
                    ClearPrompt = true
                };
            }

            var diffText = BuildUnifiedDiff(originalCode ?? string.Empty, updatedCode);
            editorIntegrationService.SetCurrentResponse(updatedCode);

            var previewDialog = new CodeChangePreviewDialog(
                diffText,
                "Review the proposed diff and choose whether to apply it.");
            var approval = previewDialog.ShowModal();

            if (approval != true)
            {
                return new EditRequestResult
                {
                    TranscriptText = "Prepared an edit and opened the diff preview, but you chose not to apply it.",
                    ClearPrompt = true
                };
            }

            bool success;
            if (context != null && context.HasSelection && !string.IsNullOrWhiteSpace(context.FilePath) && context.SelectionStart > 0)
            {
                success = await editorIntegrationService.ReplaceRangeAsync(
                    context.FilePath,
                    context.SelectionStart,
                    context.SelectionLength,
                    updatedCode);
            }
            else if (context != null && !string.IsNullOrWhiteSpace(context.FilePath))
            {
                success = await editorIntegrationService.ReplaceDocumentTextAsync(context.FilePath, updatedCode);
            }
            else
            {
                success = await editorIntegrationService.ReplaceSelectionAsync(updatedCode);
            }

            if (!success)
            {
                return new EditRequestResult
                {
                    TranscriptText = "The model returned updated code, but applying it to the editor failed.",
                    ClearPrompt = false
                };
            }

            return new EditRequestResult
            {
                TranscriptText = BuildAppliedEditSummary(context),
                ClearPrompt = true
            };
        }

        private async Task<EditRequestResult> ApplyMultiFileSearchReplaceAsync(
            EditorContext context,
            string responseContent,
            IReadOnlyList<SearchReplaceBlock> blocks)
        {
            // Group blocks by resolved file path
            var workspaceRoot = lastCodebaseContext?.WorkspaceRoot
                ?? (context?.FilePath != null ? System.IO.Path.GetDirectoryName(context.FilePath) : null)
                ?? string.Empty;

            var fileGroups = new Dictionary<string, List<SearchReplaceBlock>>(StringComparer.OrdinalIgnoreCase);
            var currentFilePath = context?.FilePath ?? string.Empty;

            foreach (var block in blocks)
            {
                var targetPath = block.FilePath == null
                    ? currentFilePath
                    : ResolveFilePath(block.FilePath, workspaceRoot);

                if (!fileGroups.TryGetValue(targetPath, out var group))
                {
                    group = new List<SearchReplaceBlock>();
                    fileGroups[targetPath] = group;
                }

                group.Add(block);
            }

            // Build combined diff preview
            var combinedDiff = new StringBuilder();
            var updatedContents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var failedFiles = new List<string>();

            foreach (var kvp in fileGroups)
            {
                var filePath = kvp.Key;
                var fileBlocks = kvp.Value;
                var originalContent = await editorIntegrationService.ReadFileTextAsync(filePath);

                if (!TryApplySearchReplaceBlocks(originalContent, fileBlocks, out var updatedContent, out var failure))
                {
                    failedFiles.Add($"{System.IO.Path.GetFileName(filePath)}: {failure}");
                    continue;
                }

                updatedContents[filePath] = updatedContent;
                combinedDiff.AppendLine($"=== {System.IO.Path.GetFileName(filePath)} ===");
                combinedDiff.AppendLine(BuildUnifiedDiff(originalContent, updatedContent));
                combinedDiff.AppendLine();
            }

            if (failedFiles.Count > 0 && updatedContents.Count == 0)
            {
                return new EditRequestResult
                {
                    TranscriptText = "Multi-file edit failed:\n" + string.Join("\n", failedFiles),
                    ClearPrompt = false
                };
            }

            if (updatedContents.Count == 0)
            {
                return new EditRequestResult
                {
                    TranscriptText = "No files were updated.",
                    ClearPrompt = true
                };
            }

            var previewDialog = new Dialogs.CodeChangePreviewDialog(
                combinedDiff.ToString().TrimEnd(),
                $"Review changes across {updatedContents.Count} file(s) and choose whether to apply.");
            var approval = previewDialog.ShowModal();

            if (approval != true)
            {
                return new EditRequestResult
                {
                    TranscriptText = "Prepared multi-file edits but you chose not to apply them.",
                    ClearPrompt = true
                };
            }

            var appliedCount = 0;
            foreach (var kvp in updatedContents)
            {
                if (await editorIntegrationService.ReplaceDocumentTextAsync(kvp.Key, kvp.Value))
                {
                    appliedCount++;
                }
            }

            var summary = $"Applied edits to {appliedCount}/{updatedContents.Count} file(s).";
            if (failedFiles.Count > 0)
            {
                summary += "\nFailed: " + string.Join(", ", failedFiles);
            }

            return new EditRequestResult
            {
                TranscriptText = summary,
                ClearPrompt = true
            };
        }

        private static string ResolveFilePath(string relativePath, string workspaceRoot)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
            {
                return relativePath;
            }

            if (System.IO.Path.IsPathRooted(relativePath))
            {
                return relativePath;
            }

            if (string.IsNullOrWhiteSpace(workspaceRoot))
            {
                return relativePath;
            }

            return System.IO.Path.GetFullPath(System.IO.Path.Combine(workspaceRoot, relativePath));
        }

        private static string BuildAppliedEditSummary(EditorContext context)
        {
            if (context == null)
            {
                return "Applied the requested edit.";
            }

            if (context.HasSelection)
            {
                return $"Applied changes to the selected code in {context.FileName}.";
            }

            return $"Applied changes to {context.FileName}.";
        }

        private static bool IsModificationRequest(string prompt)
        {
            if (string.IsNullOrWhiteSpace(prompt))
            {
                return false;
            }

            var text = prompt.ToLowerInvariant();
            var editKeywords = new[]
            {
                "fix", "modify", "change", "rewrite", "refactor", "improve", "update", "edit", "cleanup",
                "patch", "replace", "add", "remove",
                "\uC218\uC815", "\uACE0\uCCD0", "\uACE0\uCCD0\uC918", "\uACE0\uCCD0\uC8FC\uC138\uC694",
                "\uBC14\uAFD4", "\uBC14\uAFD4\uC918", "\uBC14\uAFD4\uC8FC\uC138\uC694",
                "\uBCC0\uACBD", "\uAC1C\uC120", "\uB9AC\uD329\uD1A0\uB9C1", "\uC815\uB9AC",
                "\uCD94\uAC00", "\uC81C\uAC70", "\uCC98\uB9AC"
            };

            if (editKeywords.Any(keyword => text.Contains(keyword)))
            {
                return true;
            }

            var nonEditKeywords = new[]
            {
                "explain", "what does", "analyze", "why", "summary",
                "\uC124\uBA85", "\uBD84\uC11D", "\uC694\uC57D", "\uC65C"
            };

            if (nonEditKeywords.Any(keyword => text.Contains(keyword)))
            {
                return false;
            }

            return false;
        }
    }
}
