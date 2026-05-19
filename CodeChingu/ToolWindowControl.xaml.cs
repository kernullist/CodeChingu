using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using EnvDTE;
using EnvDTE80;
using CodeChingu.Actions;
using CodeChingu.Editor;
using CodeChingu.Providers;
using CodeChingu.Services;
using Microsoft.VisualStudio.Shell;

#pragma warning disable VSTHRD100
#pragma warning disable VSTHRD200

namespace CodeChingu
{
    /// <summary>
    /// Interaction logic for ToolWindowControl.
    /// </summary>
    public partial class ToolWindowControl : UserControl
    {
        private readonly IAsyncServiceProvider serviceProvider;
        private readonly IEditorContextService editorContextService;
        private readonly ICodebaseContextService codebaseContextService;
        private readonly IGitDiffService gitDiffService;
        private readonly IEditorIntegrationService editorIntegrationService;
        private readonly IActionService actionService;
        private readonly Settings.LocalSettingsStore settingsStore;

        private bool hasLoadedContext;
        private CancellationTokenSource currentRequestCancellationSource;
        private bool isRequestInProgress;
        private readonly DispatcherTimer contextRefreshTimer;
        private DTE2 dte;
        private WindowEvents windowEvents;
        private DocumentEvents documentEvents;
        private CodebaseContext lastCodebaseContext;

        public ToolWindowControl(IAsyncServiceProvider serviceProvider)
        {
            InitializeComponent();

            this.serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            this.editorContextService = new EditorContextService(serviceProvider);
            this.codebaseContextService = new CodebaseContextService(serviceProvider);
            this.gitDiffService = new GitDiffService();
            this.editorIntegrationService = new EditorIntegrationService(serviceProvider);
            this.actionService = new ActionService(serviceProvider);
            this.settingsStore = new Settings.LocalSettingsStore();
            this.contextRefreshTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(800)
            };
            this.contextRefreshTimer.Tick += ContextRefreshTimer_Tick;

            InitializeSessionControls();

            var store = SessionPersistenceService.Load();
            if (store.Sessions?.Count > 0)
            {
                LoadFromStoreDto(store);
            }
            else
            {
                CreateNewSession(makeActive: true);
            }
        }

        private async void ToolWindowControl_Loaded(object sender, RoutedEventArgs e)
        {
            if (hasLoadedContext)
            {
                return;
            }

            hasLoadedContext = true;

            try
            {
                RefreshSessionList();
                ApplySessionToUi(currentSession);
                await RefreshAllContextAsync();
                await InitializeEditorEventSubscriptionsAsync();
                contextRefreshTimer.Start();
            }
            catch (Exception ex)
            {
                SetResponseText($"Failed to initialize CodeChingu view: {ex.Message}");
            }
        }

        private void ToolWindowControl_Unloaded(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            contextRefreshTimer.Stop();

            if (windowEvents != null)
            {
                windowEvents.WindowActivated -= WindowEvents_WindowActivated;
            }

            if (documentEvents != null)
            {
                documentEvents.DocumentOpened -= DocumentEvents_DocumentChanged;
                documentEvents.DocumentSaved -= DocumentEvents_DocumentChanged;
            }
        }

        private async void ContextRefreshTimer_Tick(object sender, EventArgs e)
        {
            if (ShouldDeferContextRefresh())
            {
                return;
            }

            try
            {
                await RefreshAllContextAsync();
            }
            catch
            {
            }
        }

        private async Task InitializeEditorEventSubscriptionsAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            dte = await serviceProvider.GetServiceAsync(typeof(DTE)) as DTE2;
            if (dte == null)
            {
                return;
            }

            windowEvents = dte.Events?.WindowEvents;
            documentEvents = dte.Events?.DocumentEvents;

            if (windowEvents != null)
            {
                windowEvents.WindowActivated -= WindowEvents_WindowActivated;
                windowEvents.WindowActivated += WindowEvents_WindowActivated;
            }

            if (documentEvents != null)
            {
                documentEvents.DocumentOpened -= DocumentEvents_DocumentChanged;
                documentEvents.DocumentOpened += DocumentEvents_DocumentChanged;
                documentEvents.DocumentSaved -= DocumentEvents_DocumentChanged;
                documentEvents.DocumentSaved += DocumentEvents_DocumentChanged;
            }
        }

        private async void WindowEvents_WindowActivated(EnvDTE.Window gotFocus, EnvDTE.Window lostFocus)
        {
            if (ShouldDeferContextRefresh())
            {
                return;
            }

            try
            {
                await RefreshAllContextAsync();
            }
            catch
            {
            }
        }

        private async void DocumentEvents_DocumentChanged(Document document)
        {
            if (ShouldDeferContextRefresh())
            {
                return;
            }

            try
            {
                await RefreshAllContextAsync();
            }
            catch
            {
            }
        }

        private async void SendButton_Click(object sender, RoutedEventArgs e)
        {
            if (isRequestInProgress)
            {
                currentRequestCancellationSource?.Cancel();
                return;
            }

            EnsureCurrentSession();
            var initialPrompt = PromptTextBox.Text;

            try
            {
                if (await TryExecuteSlashCommandAsync(initialPrompt))
                {
                    return;
                }

                if (!await EnsureProviderSettingsReadyAsync())
                {
                    return;
                }

                SaveCurrentSessionUiState();
                var mode = GetSelectedRequestMode();
                var prompt = PromptTextBox.Text;
                if (mode == SessionRequestMode.Review && string.IsNullOrWhiteSpace(prompt))
                {
                    prompt = "Review this code and list concrete findings.";
                }

                if (string.IsNullOrWhiteSpace(prompt))
                {
                    MessageBox.Show("Please enter a prompt.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                currentRequestCancellationSource = new CancellationTokenSource();
                SetRequestState(true);

                await RunActionWithProgress(async () =>
                {
                    var context = await editorContextService.CaptureContextAsync();
                    UpdateContextDisplay(context);
                    await UpdateProviderDisplayAsync();
                    var codebaseContext = await BuildCodebaseContextAsync(context, prompt, currentRequestCancellationSource.Token);
                    var requestOptions = BuildActionRequestOptions();
                    var resolvedMode = ResolveRequestMode(mode, prompt, context);

                    ProviderResponse response;
                    string assistantMessage;
                    bool clearPrompt;

                    switch (resolvedMode)
                    {
                        case SessionRequestMode.Edit:
                            ProgressLabel.Text = "Preparing edit...";
                            if (await actionService.ProviderSupportsStreamingAsync())
                            {
                                response = await StreamToUiAsync(
                                    (tok, ct) => actionService.StreamModifyAsync(context, prompt, codebaseContext, requestOptions, tok, ct),
                                    currentRequestCancellationSource.Token);
                            }
                            else
                            {
                                response = await actionService.ModifyAsync(context, prompt, codebaseContext, requestOptions, currentRequestCancellationSource.Token);
                            }
                            var editResult = await PreviewAndApplyResponseToEditorAsync(context, response);
                            assistantMessage = string.IsNullOrWhiteSpace(response.Content) 
                                ? editResult.TranscriptText 
                                : response.Content.TrimEnd() + "\n\n" + editResult.TranscriptText;
                            clearPrompt = editResult.ClearPrompt;
                            break;

                        case SessionRequestMode.Review:
                            ProgressLabel.Text = "Reviewing...";
                            if (await actionService.ProviderSupportsStreamingAsync())
                            {
                                response = await StreamToUiAsync(
                                    (tok, ct) => actionService.StreamReviewAsync(context, prompt, codebaseContext, requestOptions, tok, ct),
                                    currentRequestCancellationSource.Token);
                            }
                            else
                            {
                                response = await actionService.ReviewAsync(context, prompt, codebaseContext, requestOptions, currentRequestCancellationSource.Token);
                            }
                            assistantMessage = BuildAssistantMessageFromResponse(response);
                            clearPrompt = response.Success;
                            editorIntegrationService.SetCurrentResponse(response.Success ? response.Content : string.Empty);
                            break;

                        case SessionRequestMode.Explain:
                            ProgressLabel.Text = "Explaining...";
                            if (await actionService.ProviderSupportsStreamingAsync())
                            {
                                response = await StreamToUiAsync(
                                    (tok, ct) => actionService.StreamExplainAsync(context, prompt, requestOptions, tok, ct),
                                    currentRequestCancellationSource.Token);
                            }
                            else
                            {
                                response = await actionService.ExplainAsync(context, prompt, requestOptions);
                            }
                            assistantMessage = BuildAssistantMessageFromResponse(response);
                            clearPrompt = response.Success;
                            editorIntegrationService.SetCurrentResponse(response.Success ? response.Content : string.Empty);
                            break;

                        default:
                            ProgressLabel.Text = "Thinking...";
                            if (await actionService.ProviderSupportsStreamingAsync())
                            {
                                response = await StreamToUiAsync(
                                    (tok, ct) => actionService.StreamGenerateAsync(prompt, context, codebaseContext, requestOptions, tok, ct),
                                    currentRequestCancellationSource.Token);
                            }
                            else
                            {
                                response = await actionService.GenerateAsync(prompt, context, codebaseContext, requestOptions, currentRequestCancellationSource.Token);
                            }
                            assistantMessage = BuildAssistantMessageFromResponse(response);
                            clearPrompt = response.Success;
                            editorIntegrationService.SetCurrentResponse(response.Success ? response.Content : string.Empty);
                            break;
                    }

                    AppendConversationTurn(prompt, assistantMessage);
                    if (clearPrompt)
                    {
                        PromptTextBox.Clear();
                        currentSession.DraftPrompt = string.Empty;
                    }
                });
            }
            catch (OperationCanceledException)
            {
                AppendAssistantOnlyMessage("Request canceled.");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error during request: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                currentRequestCancellationSource?.Dispose();
                currentRequestCancellationSource = null;
                SetRequestState(false);
            }
        }

        private void PromptTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (currentSession != null)
            {
                currentSession.DraftPrompt = PromptTextBox.Text;
            }

            if (!PromptTextBox.IsKeyboardFocusWithin || PromptTextBox.SelectionLength <= 0)
            {
                return;
            }

            var selectionEndsAtTail = PromptTextBox.SelectionStart + PromptTextBox.SelectionLength == PromptTextBox.Text.Length;
            if (!selectionEndsAtTail)
            {
                return;
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!PromptTextBox.IsKeyboardFocusWithin)
                {
                    return;
                }

                PromptTextBox.Select(PromptTextBox.Text.Length, 0);
            }), DispatcherPriority.Input);
        }

        private void PromptTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                e.Handled = true;
                SendButton_Click(sender, e);
            }
        }
    }
}
