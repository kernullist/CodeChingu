using System.Threading.Tasks;

namespace CodeChingu.Services
{
    /// <summary>
    /// Represents context captured from the editor (active document, selection, metadata).
    /// </summary>
    public class EditorContext
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public string Language { get; set; }
        public string FullText { get; set; }
        public string SelectedText { get; set; }
        // 1-based absolute character offset within the document.
        public int SelectionStart { get; set; }
        public int SelectionLength { get; set; }
        // 1-based line numbers (0 if no selection)
        public int SelectionStartLine { get; set; }
        public int SelectionEndLine { get; set; }
        public bool HasSelection => !string.IsNullOrEmpty(SelectedText) && SelectionLength > 0;
    }

    /// <summary>
    /// Service for capturing editor context (active document, selection, metadata).
    /// </summary>
    public interface IEditorContextService
    {
        /// <summary>
        /// Captures the current editor context asynchronously.
        /// </summary>
        /// <returns>EditorContext with document/selection information.</returns>
        Task<EditorContext> CaptureContextAsync();

        /// <summary>
        /// Gets the current active document text.
        /// </summary>
        /// <returns>Full text of the active document, or null if no document is open.</returns>
        Task<string> GetActiveDocumentTextAsync();

        /// <summary>
        /// Gets the currently selected text.
        /// </summary>
        /// <returns>Selected text, or empty string if no selection.</returns>
        Task<string> GetSelectedTextAsync();

        /// <summary>
        /// Gets metadata about the active document (path, language, etc.).
        /// </summary>
        /// <returns>Document metadata.</returns>
        Task<(string filePath, string fileName, string language)> GetDocumentMetadataAsync();
    }

    /// <summary>
    /// Represents a pinned context entry (selection or file) for AI context.
    /// </summary>
    public class PinnedContextEntry
    {
        public string Kind { get; set; }
        public string FilePath { get; set; }
        public string Label { get; set; }
        public string Language { get; set; }
        public string Content { get; set; }
        public int? SelectionStartLine { get; set; }
        public int? SelectionEndLine { get; set; }

        public string DisplayLabel => string.IsNullOrWhiteSpace(FilePath)
            ? Label
            : SelectionStartLine.HasValue && SelectionEndLine.HasValue && SelectionStartLine != SelectionEndLine
                ? $"{Label} ({System.IO.Path.GetFileName(FilePath)}:{SelectionStartLine}-{SelectionEndLine})"
                : SelectionStartLine.HasValue
                    ? $"{Label} ({System.IO.Path.GetFileName(FilePath)}:{SelectionStartLine})"
                    : $"{Label} ({System.IO.Path.GetFileName(FilePath)})";
    }
}
