using Microsoft.VisualStudio.Shell;
using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CodeChingu
{
    [Guid("3a7d8e1c-5c4a-4b8f-9a7d-1b5c4a4b8f9a")]
    public class ToolWindow : ToolWindowPane
    {
        public ToolWindowControl AssistantControl => this.Content as ToolWindowControl;

        public ToolWindow() : base(null)
        {
            this.Caption = "CodeChingu";

            try
            {
                this.Content = CreateAssistantContent();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to initialize AI Assistant tool window content during construction: {ex}");
                this.Content = CreateErrorContent(ex);
            }
        }

        public void InitializeContent(IAsyncServiceProvider serviceProvider)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (serviceProvider == null)
            {
                throw new ArgumentNullException(nameof(serviceProvider));
            }

            // Content must exist before frame creation, so construction-time initialization is primary.
            // If construction fell back to an error view, keep that content instead of throwing here.
        }

        private static ToolWindowControl CreateAssistantContent()
        {
            var serviceProvider = TryGetGlobalAsyncServiceProvider();
            if (serviceProvider == null)
            {
                throw new InvalidOperationException("Could not acquire the Visual Studio async service provider.");
            }

            return new ToolWindowControl(serviceProvider);
        }

        private static IAsyncServiceProvider TryGetGlobalAsyncServiceProvider()
        {
            return Microsoft.VisualStudio.Shell.AsyncServiceProvider.GlobalProvider;
        }

        private static UIElement CreateErrorContent(Exception ex)
        {
            return new ScrollViewer
            {
                Content = new TextBlock
                {
                    Margin = new Thickness(12),
                    Foreground = Brushes.DarkRed,
                    TextWrapping = TextWrapping.Wrap,
                    Text = $"AI Assistant UI could not be loaded.{Environment.NewLine}{Environment.NewLine}{ex.Message}"
                }
            };
        }
    }
}
