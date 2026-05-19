using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.TextManager.Interop;

namespace CodeChingu.Editor
{
    /// <summary>
    /// Service for applying text changes to the editor.
    /// Prefers DTE/TextSelection for reliable selection replacement, with IVsTextView as a fallback.
    /// </summary>
    public class EditorIntegrationService : IEditorIntegrationService
    {
        private readonly IAsyncServiceProvider serviceProvider;
        private string currentResponse = string.Empty;

        public EditorIntegrationService(IAsyncServiceProvider serviceProvider)
        {
            this.serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        }

        public string GetCurrentResponse() => currentResponse;

        public void SetCurrentResponse(string text) => currentResponse = text ?? string.Empty;

        public async Task<bool> ReplaceSelectionAsync(string text)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            try
            {
                var textSelection = await GetActiveTextSelectionAsync();
                if (textSelection != null)
                {
                    if (textSelection.IsEmpty)
                    {
                        return await InsertAtCaretAsync(text);
                    }

                    textSelection.Insert(text, (int)vsInsertFlags.vsInsertFlagsContainNewText);
                    return true;
                }

                return await ReplaceSelectionWithTextViewAsync(text);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error replacing selection: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> InsertAtCaretAsync(string text)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            try
            {
                var textSelection = await GetActiveTextSelectionAsync();
                if (textSelection != null)
                {
                    textSelection.Insert(text, (int)vsInsertFlags.vsInsertFlagsContainNewText);
                    return true;
                }

                return await InsertAtCaretWithTextViewAsync(text);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error inserting at caret: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> ReplaceRangeAsync(string filePath, int startOffset, int length, string text)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            try
            {
                var textDocument = await GetTextDocumentForFileAsync(filePath);
                if (textDocument == null)
                {
                    return false;
                }

                var editPoint = textDocument.StartPoint.CreateEditPoint();
                var safeOffset = Math.Max(1, startOffset);
                editPoint.MoveToAbsoluteOffset(safeOffset);

                if (length > 0)
                {
                    editPoint.Delete(length);
                }

                editPoint.Insert(text ?? string.Empty);
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error replacing range: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> ReplaceDocumentTextAsync(string filePath, string text)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            try
            {
                var textDocument = await GetTextDocumentForFileAsync(filePath);
                if (textDocument == null)
                {
                    return false;
                }

                var startPoint = textDocument.StartPoint.CreateEditPoint();
                startPoint.Delete(textDocument.EndPoint);
                startPoint.Insert(text ?? string.Empty);
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error replacing document text: {ex.Message}");
                return false;
            }
        }

        public async Task<string> ReadFileTextAsync(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return string.Empty;
            }

            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            try
            {
                var dte = await GetDteAsync();
                if (dte != null)
                {
                    foreach (Document openDocument in dte.Documents)
                    {
                        if (string.Equals(openDocument.FullName, filePath, StringComparison.OrdinalIgnoreCase))
                        {
                            var textDoc = openDocument.Object("TextDocument") as TextDocument;
                            if (textDoc != null)
                            {
                                var ep = textDoc.StartPoint.CreateEditPoint();
                                return ep.GetText(textDoc.EndPoint);
                            }
                        }
                    }
                }
            }
            catch
            {
            }

            try
            {
                return System.IO.File.ReadAllText(filePath);
            }
            catch
            {
                return string.Empty;
            }
        }

        private async Task<DTE2> GetDteAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            return await serviceProvider.GetServiceAsync(typeof(DTE)) as DTE2;
        }

        private async Task<TextDocument> GetTextDocumentForFileAsync(string filePath)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            var dte = await GetDteAsync();
            if (dte == null)
            {
                return null;
            }

            Document document = null;
            foreach (Document openDocument in dte.Documents)
            {
                if (string.Equals(openDocument.FullName, filePath, StringComparison.OrdinalIgnoreCase))
                {
                    document = openDocument;
                    break;
                }
            }

            if (document == null && !string.IsNullOrWhiteSpace(filePath))
            {
                try
                {
                    var openedWindow = dte.ItemOperations?.OpenFile(filePath);
                    document = openedWindow?.Document ?? dte.ActiveDocument;
                }
                catch
                {
                    document = null;
                }
            }

            if (document == null)
            {
                return null;
            }

            try
            {
                return document.Object("TextDocument") as TextDocument;
            }
            catch
            {
                return null;
            }
        }

        private async Task<TextSelection> GetActiveTextSelectionAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            var dte = await GetDteAsync();
            var activeDocument = dte?.ActiveDocument;
            if (activeDocument == null)
            {
                return null;
            }

            try
            {
                return activeDocument.Selection as TextSelection;
            }
            catch
            {
                return null;
            }
        }

        private async Task<bool> ReplaceSelectionWithTextViewAsync(string text)
        {
            var textManager = await serviceProvider.GetServiceAsync(typeof(SVsTextManager)) as IVsTextManager;
            if (textManager == null)
                return false;

            textManager.GetActiveView(1, null, out IVsTextView textView);
            if (textView == null)
                return false;

            textView.GetSelection(out int startLine, out int startCol, out int endLine, out int endCol);
            if (startLine == endLine && startCol == endCol)
            {
                return await InsertAtCaretWithTextViewAsync(text);
            }

            textView.GetBuffer(out IVsTextLines textLines);
            if (textLines == null)
                return false;

            IntPtr textPtr = Marshal.StringToCoTaskMemUni(text);
            try
            {
                TextSpan[] changedSpan = new TextSpan[1];
                return textLines.ReplaceLines(
                    startLine, startCol,
                    endLine, endCol,
                    textPtr, text.Length,
                    changedSpan) == 0;
            }
            finally
            {
                Marshal.FreeCoTaskMem(textPtr);
            }
        }

        private async Task<bool> InsertAtCaretWithTextViewAsync(string text)
        {
            var textManager = await serviceProvider.GetServiceAsync(typeof(SVsTextManager)) as IVsTextManager;
            if (textManager == null)
                return false;

            textManager.GetActiveView(1, null, out IVsTextView textView);
            if (textView == null)
                return false;

            textView.GetCaretPos(out int line, out int col);
            textView.GetBuffer(out IVsTextLines textLines);
            if (textLines == null)
                return false;

            IntPtr textPtr = Marshal.StringToCoTaskMemUni(text);
            try
            {
                TextSpan[] changedSpan = new TextSpan[1];
                return textLines.ReplaceLines(
                    line, col,
                    line, col,
                    textPtr, text.Length,
                    changedSpan) == 0;
            }
            finally
            {
                Marshal.FreeCoTaskMem(textPtr);
            }
        }
    }
}
