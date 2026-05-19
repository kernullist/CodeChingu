using System;
using System.ComponentModel.Design;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace CodeChingu
{
    internal sealed class Command
    {
        public const int CommandId = 0x0100;
        public const int SettingsCommandId = 0x0101;
        public static readonly Guid CommandSet = new Guid("5a7d8e1c-5c4a-4b8f-9a7d-1b5c4a4b8f9a");

        private readonly CodeChinguPackage package;

        private Command(CodeChinguPackage package, OleMenuCommandService commandService)
        {
            this.package = package ?? throw new ArgumentNullException(nameof(package));
            commandService = commandService ?? throw new ArgumentNullException(nameof(commandService));

            var menuCommandID = new CommandID(CommandSet, CommandId);
            var menuItem = new MenuCommand(this.ExecuteAssistant, menuCommandID);
            commandService.AddCommand(menuItem);

            var settingsMenuCommandID = new CommandID(CommandSet, SettingsCommandId);
            var settingsMenuItem = new MenuCommand(this.ExecuteSettings, settingsMenuCommandID);
            commandService.AddCommand(settingsMenuItem);
        }

        public static Command Instance { get; private set; }

        public static async Task InitializeAsync(CodeChinguPackage package)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);

            OleMenuCommandService commandService = await package.GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
            Instance = new Command(package, commandService);
        }

        private void ExecuteAssistant(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            ThreadHelper.JoinableTaskFactory.Run(async delegate
            {
                await this.package.OpenAssistantOrSettingsAsync();
            });
        }

        private void ExecuteSettings(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            ThreadHelper.JoinableTaskFactory.Run(async delegate
            {
                await this.package.ShowSettingsDialogAsync();
            });
        }
    }
}
