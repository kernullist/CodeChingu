using System.Threading.Tasks;

namespace CodeChingu.Editor
{
    /// <summary>
    /// Service for applying text changes to the editor.
    /// </summary>
    public interface IEditorIntegrationService
    {
        /// <summary>
        /// Replaces the current selection with the provided text.
        /// </summary>
        Task<bool> ReplaceSelectionAsync(string text);

        /// <summary>
        /// Inserts text at the current caret position.
        /// </summary>
        Task<bool> InsertAtCaretAsync(string text);

        /// <summary>
        /// Replaces a specific range in a document using an absolute character offset snapshot.
        /// </summary>
        Task<bool> ReplaceRangeAsync(string filePath, int startOffset, int length, string text);

        /// <summary>
        /// Replaces the entire contents of a document.
        /// </summary>
        Task<bool> ReplaceDocumentTextAsync(string filePath, string text);

        /// <summary>
        /// Gets the current response text from the tool window.
        /// </summary>
        string GetCurrentResponse();

        /// <summary>
        /// Sets the current response text.
        /// </summary>
        void SetCurrentResponse(string text);

        /// <summary>
        /// Reads the text of a file, preferring the open editor buffer over disk.
        /// </summary>
        Task<string> ReadFileTextAsync(string filePath);
    }
}
