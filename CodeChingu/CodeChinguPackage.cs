using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Task = System.Threading.Tasks.Task;

namespace CodeChingu
{
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [Guid(CodeChinguPackage.PackageGuidString)]
    [ProvideToolWindow(typeof(ToolWindow), Style = VsDockStyle.Tabbed, Window = ToolWindowGuids80.SolutionExplorer)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [ProvideAutoLoad(UIContextGuids80.NoSolution, PackageAutoLoadFlags.BackgroundLoad)]
    [ProvideAutoLoad(UIContextGuids80.SolutionExists, PackageAutoLoadFlags.BackgroundLoad)]
    public sealed class CodeChinguPackage : AsyncPackage
    {
        public const string PackageGuidString = "00dbb52c-eab3-437a-8a51-f73da7cb67bd";
        private readonly Settings.LocalSettingsStore settingsStore = new Settings.LocalSettingsStore();
        private bool isShowingSettingsDialog;

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await Command.InitializeAsync(this);

            if (!settingsStore.HasSavedSettingsFile)
            {
                _ = JoinableTaskFactory.RunAsync(async delegate
                {
                    try
                    {
                        await PromptForSettingsAsync(
                            openAssistantAfterSave: false,
                            description: "Welcome to CodeChingu. Before first use, choose a provider and save your connection settings.");
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Failed to show AI Assistant setup dialog during package initialization: {ex}");
                    }
                });
            }
        }

        internal async Task OpenAssistantOrSettingsAsync()
        {
            if (await HasValidProviderSettingsAsync())
            {
                await ShowAssistantWindowAsync();
                return;
            }

            await PromptForSettingsAsync(
                openAssistantAfterSave: true,
                description: "CodeChingu needs a valid provider and model before it can run.");
        }

        internal async System.Threading.Tasks.Task<bool> ShowSettingsDialogAsync()
        {
            return await PromptForSettingsAsync(
                openAssistantAfterSave: false,
                description: "Update CodeChingu provider settings.");
        }

        internal async System.Threading.Tasks.Task<bool> PromptForSettingsAsync(bool openAssistantAfterSave, string description)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(DisposalToken);

            if (isShowingSettingsDialog)
            {
                return await HasValidProviderSettingsAsync();
            }

            isShowingSettingsDialog = true;

            try
            {
                var dialog = new Settings.SettingsDialog(settingsStore, description);
                var result = dialog.ShowModal();
                var hasValidSettings = result == true && await HasValidProviderSettingsAsync();

                if (hasValidSettings && openAssistantAfterSave)
                {
                    await ShowAssistantWindowAsync();
                }

                return hasValidSettings;
            }
            finally
            {
                isShowingSettingsDialog = false;
            }
        }

        internal async System.Threading.Tasks.Task<bool> HasValidProviderSettingsAsync()
        {
            var settings = await settingsStore.LoadAsync();
            return settings.IsValid;
        }

        internal async Task ShowAssistantWindowAsync()
        {
            await this.JoinableTaskFactory.SwitchToMainThreadAsync(this.DisposalToken);
            var toolWindow = this.FindToolWindow(typeof(ToolWindow), 0, create: true) as ToolWindow;

            if (toolWindow?.Frame == null)
            {
                throw new NotSupportedException("Cannot create tool window");
            }

            toolWindow.InitializeContent(this);

            var windowFrame = (IVsWindowFrame)toolWindow.Frame;
            Microsoft.VisualStudio.ErrorHandler.ThrowOnFailure(windowFrame.Show());
        }
    }
}
