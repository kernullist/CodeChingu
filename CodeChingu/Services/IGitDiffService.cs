using System.Threading;
using System.Threading.Tasks;

namespace CodeChingu.Services
{
    public sealed class GitDiffContext
    {
        public string RepositoryRoot { get; set; }
        public string DiffText { get; set; }
        public string ErrorMessage { get; set; }

        public bool HasDiff => !string.IsNullOrWhiteSpace(DiffText);
        public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    }

    public interface IGitDiffService
    {
        Task<GitDiffContext> CaptureWorkingTreeDiffAsync(EditorContext editorContext, CancellationToken cancellationToken = default);
    }
}
