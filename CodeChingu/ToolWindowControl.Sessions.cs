using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CodeChingu.Actions;
using CodeChingu.Providers;
using CodeChingu.Services;

namespace CodeChingu
{
    public partial class ToolWindowControl
    {
        private readonly List<ChatSession> sessions = new List<ChatSession>();
        private ChatSession currentSession;
        private bool suppressSessionSelectionChanged;
        private bool suppressSessionOptionEvents;
        private int nextSessionNumber = 1;
        private DispatcherTimer saveDebounceTimer;

        private void InitializeSessionControls()
        {
            RequestModeComboBox.ItemsSource = new[] { "Auto", "Ask", "Edit", "Review" };
            ReasoningComboBox.ItemsSource = new[] { "Fast", "Balanced", "Deep" };
            RequestModeComboBox.SelectedItem = "Auto";
            ReasoningComboBox.SelectedItem = "Balanced";

            saveDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            saveDebounceTimer.Tick += (s, e) =>
            {
                saveDebounceTimer.Stop();
                SessionPersistenceService.Save(ToStoreDto());
            };
        }

        private void ScheduleSave()
        {
            saveDebounceTimer?.Stop();
            saveDebounceTimer?.Start();
        }

        private SessionStoreDto ToStoreDto()
        {
            var store = new SessionStoreDto
            {
                NextSessionNumber = nextSessionNumber
            };

            foreach (var session in sessions)
            {
                var dto = new SessionDto
                {
                    Title = session.Title,
                    DraftPrompt = session.DraftPrompt,
                    RequestMode = ConvertRequestModeToText(session.RequestMode),
                    ReasoningEffort = ConvertReasoningToText(session.ReasoningEffort),
                    DisplayText = session.DisplayText
                };

                foreach (var msg in session.Messages)
                {
                    dto.Messages.Add(new SessionMessageDto { Role = msg.Role, Content = msg.Content });
                }

                foreach (var pin in session.PinnedContexts)
                {
                    dto.PinnedContexts.Add(new PinnedContextDto
                    {
                        Kind = pin.Kind,
                        FilePath = pin.FilePath,
                        Label = pin.Label,
                        Language = pin.Language,
                        Content = pin.Content
                    });
                }

                store.Sessions.Add(dto);
            }

            return store;
        }

        internal void LoadFromStoreDto(SessionStoreDto store)
        {
            if (store?.Sessions == null || store.Sessions.Count == 0)
            {
                return;
            }

            sessions.Clear();
            nextSessionNumber = Math.Max(1, store.NextSessionNumber);

            foreach (var dto in store.Sessions)
            {
                var session = new ChatSession
                {
                    Title = dto.Title ?? $"Chat {nextSessionNumber}",
                    DraftPrompt = dto.DraftPrompt ?? string.Empty,
                    RequestMode = ConvertTextToRequestMode(dto.RequestMode),
                    ReasoningEffort = ConvertTextToReasoning(dto.ReasoningEffort),
                    DisplayText = dto.DisplayText ?? string.Empty
                };

                foreach (var msg in dto.Messages ?? new System.Collections.Generic.List<SessionMessageDto>())
                {
                    session.Messages.Add(new ChatMessage { Role = msg.Role, Content = msg.Content });
                }

                foreach (var pin in dto.PinnedContexts ?? new System.Collections.Generic.List<PinnedContextDto>())
                {
                    session.PinnedContexts.Add(new CodeChingu.Services.PinnedContextEntry
                    {
                        Kind = pin.Kind,
                        FilePath = pin.FilePath,
                        Label = pin.Label,
                        Language = pin.Language,
                        Content = pin.Content,
                        SelectionStartLine = pin.SelectionStartLine,
                        SelectionEndLine = pin.SelectionEndLine
                    });
                }

                sessions.Add(session);
            }

            currentSession = sessions.Count > 0 ? sessions[0] : null;
        }

        private void NewChatButton_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrentSessionUiState();
            CreateNewSession(makeActive: true);
        }

        private async void SessionsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (suppressSessionSelectionChanged)
            {
                return;
            }

            var selectedIndex = SessionsListBox.SelectedIndex;
            if (selectedIndex < 0 || selectedIndex >= sessions.Count)
            {
                return;
            }

            SaveCurrentSessionUiState();
            currentSession = sessions[selectedIndex];
            ApplySessionToUi(currentSession);
        }

        private void SessionOptions_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (suppressSessionOptionEvents || currentSession == null)
            {
                return;
            }

            SaveCurrentSessionUiState();
            RefreshSessionList();
        }

        private async void AddSelectionContextButton_Click(object sender, RoutedEventArgs e)
        {
            if (!await AddSelectionContextAsync())
            {
            }
        }

        private async void AddFileContextButton_Click(object sender, RoutedEventArgs e)
        {
            if (!await AddFileContextAsync())
            {
            }
        }

        private void RemoveContextButton_Click(object sender, RoutedEventArgs e)
        {
            if (currentSession == null || PinnedContextListBox.SelectedIndex < 0 || PinnedContextListBox.SelectedIndex >= currentSession.PinnedContexts.Count)
            {
                return;
            }

            currentSession.PinnedContexts.RemoveAt(PinnedContextListBox.SelectedIndex);
            RefreshPinnedContextList();
            RefreshCurrentSessionDisplay();
        }

        private void ClearContextButton_Click(object sender, RoutedEventArgs e)
        {
            if (currentSession == null || currentSession.PinnedContexts.Count == 0)
            {
                return;
            }

            currentSession.PinnedContexts.Clear();
            RefreshPinnedContextList();
            RefreshCurrentSessionDisplay();
        }

        private void EnsureCurrentSession()
        {
            if (currentSession == null)
            {
                CreateNewSession(makeActive: true);
            }
        }

        private void CreateNewSession(bool makeActive)
        {
            var session = new ChatSession
            {
                Title = $"Chat {nextSessionNumber++}",
                RequestMode = SessionRequestMode.Auto,
                ReasoningEffort = ReasoningEffort.Balanced,
                DisplayText = "Chat ready. Ask a question, request an edit, or pin context from the editor."
            };

            sessions.Insert(0, session);
            if (makeActive)
            {
                currentSession = session;
            }

            RefreshSessionList();
            if (makeActive)
            {
                ApplySessionToUi(session);
            }
        }

        private void RefreshSessionList()
        {
            suppressSessionSelectionChanged = true;
            try
            {
                SessionsListBox.ItemsSource = sessions.Select(BuildSessionLabel).ToList();
                SessionsListBox.SelectedIndex = currentSession == null ? -1 : sessions.IndexOf(currentSession);
            }
            finally
            {
                suppressSessionSelectionChanged = false;
            }
        }

        private string BuildSessionLabel(ChatSession session)
        {
            var suffix = session.PinnedContexts.Count > 0 ? $" [{session.PinnedContexts.Count}]" : string.Empty;
            return $"{session.Title}{suffix}";
        }

        private void ApplySessionToUi(ChatSession session)
        {
            EnsureCurrentSession();
            suppressSessionOptionEvents = true;
            try
            {
                PromptTextBox.Text = session?.DraftPrompt ?? string.Empty;
                RequestModeComboBox.SelectedItem = ConvertRequestModeToText(session?.RequestMode ?? SessionRequestMode.Auto);
                ReasoningComboBox.SelectedItem = ConvertReasoningToText(session?.ReasoningEffort ?? ReasoningEffort.Balanced);
                RefreshPinnedContextList();
                SetResponseText(string.IsNullOrWhiteSpace(session?.DisplayText)
                    ? "Chat ready. Ask a question, request an edit, or pin context from the editor."
                    : session.DisplayText,
                    persistToSession: false);
            }
            finally
            {
                suppressSessionOptionEvents = false;
            }
        }

        private void SaveCurrentSessionUiState()
        {
            if (currentSession == null)
            {
                return;
            }

            currentSession.DraftPrompt = PromptTextBox.Text ?? string.Empty;
            currentSession.RequestMode = GetSelectedRequestMode();
            currentSession.ReasoningEffort = GetSelectedReasoningEffort();
        }

        private void RefreshPinnedContextList()
        {
            var items = currentSession == null
                ? new List<string>()
                : currentSession.PinnedContexts.Select(item => item.DisplayLabel).ToList();
            PinnedContextListBox.ItemsSource = items;
        }

        private void AddOrReplacePinnedContext(CodeChingu.Services.PinnedContextEntry entry)
        {
            EnsureCurrentSession();
            // Always add new pinned context - no replacement logic
            currentSession.PinnedContexts.Add(entry);

            RefreshPinnedContextList();
            RefreshCurrentSessionDisplay();
        }

        private async Task<bool> AddSelectionContextAsync()
        {
            EnsureCurrentSession();
            var context = await editorContextService.CaptureContextAsync();
            if (context == null || !context.HasSelection || string.IsNullOrWhiteSpace(context.SelectedText))
            {
                MessageBox.Show("Select some code in the editor first.", "Selection Required", MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }

            AddOrReplacePinnedContext(new CodeChingu.Services.PinnedContextEntry
            {
                Kind = "selection",
                FilePath = context.FilePath,
                Label = $"Selection in {context.FileName}",
                Language = context.Language,
                Content = context.SelectedText,
                SelectionStartLine = context.SelectionStartLine,
                SelectionEndLine = context.SelectionEndLine
            });
            return true;
        }

        private async Task<bool> AddFileContextAsync()
        {
            EnsureCurrentSession();
            var context = await editorContextService.CaptureContextAsync();
            if (context == null || string.IsNullOrWhiteSpace(context.FullText))
            {
                MessageBox.Show("Open a file in the editor first.", "File Required", MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }

            AddOrReplacePinnedContext(new CodeChingu.Services.PinnedContextEntry
            {
                Kind = "file",
                FilePath = context.FilePath,
                Label = $"File: {context.FileName}",
                Language = context.Language,
                Content = context.FullText
            });
            return true;
        }

        private void AppendConversationTurn(string userPrompt, string assistantText)
        {
            EnsureCurrentSession();
            if (!string.IsNullOrWhiteSpace(userPrompt))
            {
                currentSession.Messages.Add(new ChatMessage
                {
                    Role = "user",
                    Content = userPrompt.Trim()
                });
            }

            currentSession.Messages.Add(new ChatMessage
            {
                Role = "assistant",
                Content = string.IsNullOrWhiteSpace(assistantText) ? "No response content." : assistantText.Trim()
            });

            if (currentSession.Messages.Count <= 2 && currentSession.Title.StartsWith("Chat ", StringComparison.OrdinalIgnoreCase))
            {
                currentSession.Title = CreateSessionTitleFromPrompt(userPrompt);
            }

            RefreshSessionList();
            RefreshCurrentSessionDisplay();
            ScheduleSave();
        }

        private void AppendAssistantOnlyMessage(string assistantText)
        {
            EnsureCurrentSession();
            currentSession.Messages.Add(new ChatMessage
            {
                Role = "assistant",
                Content = assistantText
            });
            RefreshCurrentSessionDisplay();
        }

        private void RefreshCurrentSessionDisplay()
        {
            EnsureCurrentSession();
            currentSession.DisplayText = BuildSessionTranscript(currentSession);
            SetResponseText(currentSession.DisplayText);
        }

        private string BuildSessionTranscript(ChatSession session)
        {
            if (session == null)
            {
                return "CodeChingu ready.";
            }

            var builder = new StringBuilder();
            builder.AppendLine($"Session: {session.Title}");
            builder.AppendLine($"Mode: {ConvertRequestModeToText(session.RequestMode)} | Reasoning: {ConvertReasoningToText(session.ReasoningEffort)}");

            if (session.PinnedContexts.Count > 0)
            {
                builder.AppendLine($"Pinned context: {session.PinnedContexts.Count} item(s)");
                foreach (var item in session.PinnedContexts.Take(4))
                {
                    builder.AppendLine($"- {item.DisplayLabel}");
                }
            }

            if (session.Messages.Count == 0)
            {
                builder.AppendLine();
                builder.Append("Chat ready. Ask a question, request an edit, or pin context from the editor.");
                return builder.ToString().TrimEnd();
            }

            builder.AppendLine();
            foreach (var message in session.Messages)
            {
                var role = string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "Assistant" : "You";
                builder.AppendLine(role + ":");
                builder.AppendLine(TruncateForSessionDisplay(message.Content, 8000));
                builder.AppendLine();
            }

            return builder.ToString().TrimEnd();
        }

        private void SetResponseText(string text, bool persistToSession = true)
        {
            ResponseTextBox.Text = text ?? string.Empty;
            ResponseScrollViewer.ScrollToEnd();
            if (persistToSession && currentSession != null)
            {
                currentSession.DisplayText = ResponseTextBox.Text;
            }
        }

        private ActionRequestOptions BuildActionRequestOptions()
        {
            EnsureCurrentSession();
            return new ActionRequestOptions
            {
                ConversationHistory = currentSession.Messages.ToArray(),
                AdditionalContext = BuildPinnedContextPrompt(currentSession),
                ReasoningEffort = currentSession.ReasoningEffort,
                Mode = (Actions.RequestMode)ConvertTextToRequestMode(RequestModeComboBox.SelectedItem as string ?? RequestModeComboBox.Text),
                PinnedContexts = currentSession.PinnedContexts
            };
        }

        private string BuildPinnedContextPrompt(ChatSession session)
        {
            if (session == null || session.PinnedContexts.Count == 0)
            {
                return string.Empty;
            }

            var builder = new StringBuilder();
            var count = 0;
            foreach (var item in session.PinnedContexts)
            {
                if (count >= 4)
                {
                    break;
                }

                builder.AppendLine($"Context: {item.Label}");
                if (!string.IsNullOrWhiteSpace(item.FilePath))
                {
                    builder.AppendLine($"Path: {item.FilePath}");
                }

                builder.AppendLine($"```{item.Language}");
                builder.AppendLine(TruncateForSessionDisplay(item.Content, 4000));
                builder.AppendLine("```");
                count++;
            }

            return builder.ToString().TrimEnd();
        }

        private static string CreateSessionTitleFromPrompt(string prompt)
        {
            if (string.IsNullOrWhiteSpace(prompt))
            {
                return "New Chat";
            }

            var compact = Regex.Replace(prompt.Trim(), "\\s+", " ");
            return compact.Length <= 30 ? compact : compact.Substring(0, 30) + "...";
        }

        private static string TruncateForSessionDisplay(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
            {
                return text ?? string.Empty;
            }

            return text.Substring(0, maxLength) + "\n... (truncated)";
        }

        private SessionRequestMode ResolveRequestMode(SessionRequestMode selectedMode, string prompt, EditorContext context)
        {
            if (selectedMode != SessionRequestMode.Auto)
            {
                return selectedMode;
            }

            // Check for explain-related keywords in the prompt first
            if (!string.IsNullOrWhiteSpace(prompt) && IsExplainRequest(prompt))
            {
                return SessionRequestMode.Explain;
            }

            // If an explicit modification is requested, or if there is a selection (defaulting to Edit for selected blocks without explicit questions)
            if (context != null && (context.HasSelection || IsModificationRequest(prompt)))
            {
                return SessionRequestMode.Edit;
            }

            return SessionRequestMode.Ask;
        }

        private static bool IsExplainRequest(string prompt)
        {
            if (string.IsNullOrWhiteSpace(prompt))
            {
                return false;
            }

            var lowerPrompt = prompt.ToLowerInvariant();
            return lowerPrompt.Contains("설명") ||
                   lowerPrompt.Contains("분석") ||
                   lowerPrompt.Contains("뭐하는") ||
                   lowerPrompt.Contains("알려줘") ||
                   lowerPrompt.Contains("explain") ||
                   lowerPrompt.Contains("what is") ||
                   lowerPrompt.Contains("how to") ||
                   lowerPrompt.Contains("what does");
        }

        private SessionRequestMode GetSelectedRequestMode()
        {
            return ConvertTextToRequestMode(RequestModeComboBox.SelectedItem as string ?? RequestModeComboBox.Text);
        }

        private ReasoningEffort GetSelectedReasoningEffort()
        {
            return ConvertTextToReasoning(ReasoningComboBox.SelectedItem as string ?? ReasoningComboBox.Text);
        }

        private static string ConvertRequestModeToText(SessionRequestMode requestMode)
        {
            switch (requestMode)
            {
                case SessionRequestMode.Ask:
                    return "Ask";
                case SessionRequestMode.Edit:
                    return "Edit";
                case SessionRequestMode.Review:
                    return "Review";
                case SessionRequestMode.Explain:
                    return "Explain";
                default:
                    return "Auto";
            }
        }

        private static SessionRequestMode ConvertTextToRequestMode(string text)
        {
            if (string.Equals(text, "Ask", StringComparison.OrdinalIgnoreCase))
            {
                return SessionRequestMode.Ask;
            }

            if (string.Equals(text, "Edit", StringComparison.OrdinalIgnoreCase))
            {
                return SessionRequestMode.Edit;
            }

            if (string.Equals(text, "Review", StringComparison.OrdinalIgnoreCase))
            {
                return SessionRequestMode.Review;
            }

            if (string.Equals(text, "Explain", StringComparison.OrdinalIgnoreCase))
            {
                return SessionRequestMode.Explain;
            }

            return SessionRequestMode.Auto;
        }

        private static string ConvertReasoningToText(ReasoningEffort reasoningEffort)
        {
            switch (reasoningEffort)
            {
                case ReasoningEffort.Fast:
                    return "Fast";
                case ReasoningEffort.Deep:
                    return "Deep";
                default:
                    return "Balanced";
            }
        }

        private static ReasoningEffort ConvertTextToReasoning(string text)
        {
            if (string.Equals(text, "Fast", StringComparison.OrdinalIgnoreCase))
            {
                return ReasoningEffort.Fast;
            }

            if (string.Equals(text, "Deep", StringComparison.OrdinalIgnoreCase))
            {
                return ReasoningEffort.Deep;
            }

            return ReasoningEffort.Balanced;
        }

        private sealed class ChatSession
        {
            public string Title { get; set; }
            public string DraftPrompt { get; set; } = string.Empty;
            public SessionRequestMode RequestMode { get; set; }
            public ReasoningEffort ReasoningEffort { get; set; }
            public List<ChatMessage> Messages { get; } = new List<ChatMessage>();
            public List<CodeChingu.Services.PinnedContextEntry> PinnedContexts { get; } = new List<CodeChingu.Services.PinnedContextEntry>();
            public string DisplayText { get; set; } = string.Empty;
        }


        private enum SessionRequestMode
        {
            Auto,
            Ask,
            Edit,
            Review,
            Explain
        }
    }
}
