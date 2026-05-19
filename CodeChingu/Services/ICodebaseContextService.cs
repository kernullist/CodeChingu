using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CodeChingu.Services
{
    public sealed class CodeSearchHit
    {
        public string FilePath { get; set; }
        public string RelativePath { get; set; }
        public string Language { get; set; }
        public string Snippet { get; set; }
        public string MatchReason { get; set; }
        public int Score { get; set; }
    }

    public sealed class CodebaseContext
    {
        public string WorkspaceRoot { get; set; }
        public IReadOnlyList<string> SearchTerms { get; set; } = new string[0];
        public IReadOnlyList<CodeSearchHit> Hits { get; set; } = new CodeSearchHit[0];
        public int FilesInspected { get; set; }
        public bool SearchEnabled { get; set; } = true;

        public bool HasHits => Hits != null && Hits.Count > 0;

        public string BuildPromptSection()
        {
            if (!SearchEnabled)
            {
                return "Workspace search context is disabled for this request.";
            }

            var builder = new StringBuilder();
            builder.AppendLine("Workspace search context:");

            if (!string.IsNullOrWhiteSpace(WorkspaceRoot))
            {
                builder.AppendLine($"Workspace root: {WorkspaceRoot}");
            }

            if (SearchTerms != null && SearchTerms.Count > 0)
            {
                builder.AppendLine($"Search terms: {string.Join(", ", SearchTerms)}");
            }

            builder.AppendLine($"Files inspected: {FilesInspected}");

            if (!HasHits)
            {
                builder.Append("Relevant matches: none");
                return builder.ToString();
            }

            builder.AppendLine("Relevant matches:");
            foreach (var hit in Hits)
            {
                builder.AppendLine($"File: {hit.RelativePath}");
                builder.AppendLine($"Why it matched: {hit.MatchReason}");
                builder.AppendLine($"```{hit.Language}");
                builder.AppendLine(hit.Snippet ?? string.Empty);
                builder.AppendLine("```");
            }

            return builder.ToString().TrimEnd();
        }

        public string GetDisplaySummary()
        {
            if (!SearchEnabled)
            {
                return "Codebase: off";
            }

            if (string.IsNullOrWhiteSpace(WorkspaceRoot))
            {
                return "Codebase: unavailable";
            }

            if (SearchTerms == null || SearchTerms.Count == 0)
            {
                return "Codebase: ready";
            }

            if (!HasHits)
            {
                return $"Codebase: 0 hits ({FilesInspected} files)";
            }

            return $"Codebase: {Hits.Count} hits ({FilesInspected} files)";
        }
    }

    public interface ICodebaseContextService
    {
        Task<CodebaseContext> BuildContextAsync(EditorContext editorContext, string prompt, CancellationToken cancellationToken = default);
    }
}
