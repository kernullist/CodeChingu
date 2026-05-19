using System;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.TextManager.Interop;

namespace CodeChingu.Services
{
    /// <summary>
    /// Implementation of IEditorContextService for capturing editor context.
    /// Prefers DTE/TextDocument APIs for reliable selection and document text capture,
    /// with IVsTextView as a fallback when DTE is unavailable.
    /// </summary>
    public class EditorContextService : IEditorContextService
    {
        private readonly IAsyncServiceProvider serviceProvider;

        public EditorContextService(IAsyncServiceProvider serviceProvider)
        {
            this.serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        }

        public async Task<EditorContext> CaptureContextAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            var context = new EditorContext();
            var (filePath, fileName, language) = await GetDocumentMetadataAsync();
            context.FilePath = filePath;
            context.FileName = fileName;
            context.Language = language;
            context.FullText = await GetActiveDocumentTextAsync();
            var (selectedText, selectionStart, selectionLength) = await GetSelectionSnapshotAsync();
            context.SelectedText = selectedText;
            context.SelectionStart = selectionStart;
            context.SelectionLength = selectionLength;
            
            // Calculate line numbers from character offset
            if (!string.IsNullOrEmpty(selectedText) && selectionLength > 0)
            {
                var lines = context.FullText.Split('\n');
                int startLine = 1;
                int endLine = 1;
                int currentPos = 0;
                
                for (int i = 0; i < lines.Length; i++)
                {
                    int lineEndPos = currentPos + lines[i].Length + 1; // +1 for \n
                    if (startLine == 1 && selectionStart < lineEndPos)
                    {
                        startLine = i + 1; // 1-based line number
                    }
                    if (selectionStart + selectionLength <= lineEndPos)
                    {
                        endLine = i + 1; // 1-based line number
                        break;
                    }
                    currentPos = lineEndPos;
                }
                
                context.SelectionStartLine = startLine;
                context.SelectionEndLine = endLine;
            }
            else
            {
                context.SelectionStartLine = 0;
                context.SelectionEndLine = 0;
            }
            
            return context;
        }

        public async Task<string> GetActiveDocumentTextAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            try
            {
                var textDocument = await GetActiveTextDocumentAsync();
                if (textDocument != null)
                {
                    var startPoint = textDocument.StartPoint.CreateEditPoint();
                    return startPoint.GetText(textDocument.EndPoint);
                }

                return await GetActiveDocumentTextFromTextViewAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error getting active document text: {ex.Message}");
                return null;
            }
        }

        public async Task<string> GetSelectedTextAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            try
            {
                var snapshot = await GetSelectionSnapshotAsync();
                return snapshot.selectedText;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error getting selected text: {ex.Message}");
                return string.Empty;
            }
        }

        public async Task<(string filePath, string fileName, string language)> GetDocumentMetadataAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            try
            {
                var dte = await GetDteAsync();
                var activeDocument = dte?.ActiveDocument;
                if (activeDocument != null)
                {
                    var filePath = string.IsNullOrWhiteSpace(activeDocument.FullName) ? null : activeDocument.FullName;
                    var fileName = !string.IsNullOrWhiteSpace(activeDocument.Name)
                        ? activeDocument.Name
                        : (!string.IsNullOrWhiteSpace(filePath) ? System.IO.Path.GetFileName(filePath) : "Untitled");

                    var language = GetLanguageFromDocument(activeDocument, fileName);
                    return (filePath, fileName, language);
                }

                return (null, "Untitled", "unknown");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error getting document metadata: {ex.Message}");
                return (null, "Untitled", "unknown");
            }
        }

        private async Task<DTE2> GetDteAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            return await serviceProvider.GetServiceAsync(typeof(DTE)) as DTE2;
        }

        private async Task<TextDocument> GetActiveTextDocumentAsync()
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
                return activeDocument.Object("TextDocument") as TextDocument;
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

        private async Task<(string selectedText, int selectionStart, int selectionLength)> GetSelectionSnapshotAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            var textSelection = await GetActiveTextSelectionAsync();
            if (textSelection != null)
            {
                try
                {
                    var startOffset = textSelection.TopPoint.AbsoluteCharOffset;
                    var endOffset = textSelection.BottomPoint.AbsoluteCharOffset;
                    var selectedText = textSelection.Text ?? string.Empty;
                    var selectionLength = Math.Max(0, endOffset - startOffset);

                    if (!string.IsNullOrEmpty(selectedText) && selectionLength == 0)
                    {
                        selectionLength = selectedText.Length;
                    }

                    if (selectionLength > 0)
                    {
                        return (selectedText, startOffset, selectionLength);
                    }
                }
                catch
                {
                }
            }

            var selectedTextFromView = await GetSelectedTextFromTextViewAsync();
            return (selectedTextFromView, 0, selectedTextFromView?.Length ?? 0);
        }

        private async Task<string> GetActiveDocumentTextFromTextViewAsync()
        {
            var textLines = await GetActiveTextLinesAsync();
            if (textLines == null)
            {
                return null;
            }

            textLines.GetLastLineIndex(out int lastLine, out int lastIndex);
            textLines.GetLineText(0, 0, lastLine, lastIndex, out string fullText);
            return fullText;
        }

        private async Task<string> GetSelectedTextFromTextViewAsync()
        {
            var textView = await GetActiveTextViewAsync();
            if (textView == null)
            {
                return string.Empty;
            }

            textView.GetSelection(out int startLine, out int startCol, out int endLine, out int endCol);
            if (startLine == endLine && startCol == endCol)
            {
                return string.Empty;
            }

            textView.GetBuffer(out IVsTextLines textLines);
            if (textLines == null)
            {
                return string.Empty;
            }

            textLines.GetLineText(startLine, startCol, endLine, endCol, out string selectedText);
            return selectedText ?? string.Empty;
        }

        private async Task<IVsTextView> GetActiveTextViewAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            var textManager = await serviceProvider.GetServiceAsync(typeof(SVsTextManager)) as IVsTextManager;
            if (textManager == null)
            {
                return null;
            }

            textManager.GetActiveView(1, null, out IVsTextView textView);
            return textView;
        }

        private async Task<IVsTextLines> GetActiveTextLinesAsync()
        {
            var textView = await GetActiveTextViewAsync();
            if (textView == null)
            {
                return null;
            }

            textView.GetBuffer(out IVsTextLines textLines);
            return textLines;
        }

        private static string GetLanguageFromDocument(Document activeDocument, string fileName)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            try
            {
                if (!string.IsNullOrWhiteSpace(activeDocument.Language))
                {
                    return activeDocument.Language.ToLowerInvariant();
                }
            }
            catch
            {
            }

            return GetLanguageFromFileName(fileName);
        }

        private static string GetLanguageFromFileName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
                return "unknown";

            string extension = System.IO.Path.GetExtension(fileName).ToLowerInvariant();
            return extension switch
            {
                ".cs" => "csharp",
                ".cpp" => "cpp",
                ".c" => "c",
                ".h" => "c",
                ".hpp" => "cpp",
                ".cshtml" => "razor",
                ".vb" => "vb",
                ".fs" => "fsharp",
                ".json" => "json",
                ".xml" => "xml",
                ".html" => "html",
                ".htm" => "html",
                ".css" => "css",
                ".js" => "javascript",
                ".ts" => "typescript",
                ".py" => "python",
                ".java" => "java",
                ".sql" => "sql",
                ".md" => "markdown",
                ".txt" => "text",
                _ => "unknown"
            };
        }
    }
}
