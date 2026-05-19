using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;

namespace CodeChingu.Services
{
    public sealed class CodebaseContextService : ICodebaseContextService
    {
        private static readonly HashSet<string> ExcludedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".git",
            ".vs",
            ".idea",
            ".vscode",
            "bin",
            "obj",
            "packages",
            "node_modules"
        };

        private static readonly HashSet<string> SearchableExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cs",
            ".xaml",
            ".csproj",
            ".props",
            ".targets",
            ".config",
            ".json",
            ".xml",
            ".yml",
            ".yaml",
            ".md",
            ".txt",
            ".js",
            ".jsx",
            ".ts",
            ".tsx",
            ".css",
            ".scss",
            ".html",
            ".htm",
            ".sql",
            ".cpp",
            ".c",
            ".h",
            ".hpp",
            ".py",
            ".java",
            ".kt",
            ".go",
            ".rs",
            ".vb",
            ".fs"
        };

        private const int MaxFilesToInspect = 250;
        private const int MaxHits = 4;
        private const int MaxTerms = 8;
        private const int MaxFileSizeBytes = 180 * 1024;
        private const int MaxSnippetLength = 900;
        private readonly IAsyncServiceProvider serviceProvider;

        public CodebaseContextService(IAsyncServiceProvider serviceProvider)
        {
            this.serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        }

        private const float Bm25K1 = 1.5f;
        private const float Bm25B = 0.75f;
        private const float PathMatchBonus = 5.0f;

        public async Task<CodebaseContext> BuildContextAsync(EditorContext editorContext, string prompt, CancellationToken cancellationToken = default)
        {
            var context = new CodebaseContext();
            var workspaceRoot = await GetWorkspaceRootAsync(editorContext);
            context.WorkspaceRoot = workspaceRoot;

            var searchTerms = ExtractSearchTerms(prompt, editorContext)
                .Take(MaxTerms)
                .ToArray();
            context.SearchTerms = searchTerms;

            if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot) || searchTerms.Length == 0)
            {
                return context;
            }

            // Pass 1: collect per-file stats for BM25
            var fileStatsList = new List<FileStats>();
            var docFrequency = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            long totalWordCount = 0;

            foreach (var filePath in EnumerateCandidateFiles(workspaceRoot, editorContext?.FilePath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                context.FilesInspected++;

                var stats = CollectFileStats(filePath, searchTerms, workspaceRoot);
                if (stats.HasValue)
                {
                    fileStatsList.Add(stats.Value);
                    totalWordCount += stats.Value.WordCount;
                    foreach (var term in searchTerms)
                    {
                        if (stats.Value.TermFreqs.ContainsKey(term))
                        {
                            docFrequency.TryGetValue(term, out var existing);
                            docFrequency[term] = existing + 1;
                        }
                    }
                }

                if (context.FilesInspected >= MaxFilesToInspect)
                {
                    break;
                }
            }

            // Pass 2: compute BM25 scores and build hits for top results
            var docCount = fileStatsList.Count;
            if (docCount == 0)
            {
                return context;
            }

            var avgdl = (double)totalWordCount / docCount;
            var scoredFiles = new List<(FileStats stats, double score)>();

            foreach (var stats in fileStatsList)
            {
                var score = ComputeBm25Score(stats, searchTerms, docFrequency, docCount, avgdl, workspaceRoot);
                if (score > 0.0)
                {
                    scoredFiles.Add((stats, score));
                }
            }

            var topFiles = scoredFiles
                .OrderByDescending(pair => pair.score)
                .ThenBy(pair => pair.stats.RelativePath, StringComparer.OrdinalIgnoreCase)
                .Take(MaxHits)
                .ToArray();

            var hits = new List<CodeSearchHit>();
            foreach (var (stats, score) in topFiles)
            {
                try
                {
                    var content = File.ReadAllText(stats.FilePath);
                    var reasons = searchTerms
                        .Where(t => stats.TermFreqs.ContainsKey(t))
                        .Select(t => $"content:{t}")
                        .ToList();
                    if (searchTerms.Any(t => stats.RelativePath.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        reasons.Insert(0, "path-match");
                    }

                    hits.Add(new CodeSearchHit
                    {
                        FilePath = stats.FilePath,
                        RelativePath = stats.RelativePath,
                        Language = GetLanguageFromFileName(stats.FilePath),
                        Snippet = ExtractSnippet(content, searchTerms),
                        MatchReason = string.Join(", ", reasons.Distinct().Take(3)),
                        Score = (int)(score * 100)
                    });
                }
                catch
                {
                }
            }

            context.Hits = hits.ToArray();
            return context;
        }

        private struct FileStats
        {
            public string FilePath;
            public string RelativePath;
            public int WordCount;
            public Dictionary<string, int> TermFreqs;
        }

        private static FileStats? CollectFileStats(string filePath, IReadOnlyList<string> searchTerms)
        {
            try
            {
                var info = new FileInfo(filePath);
                if (!info.Exists || info.Length > MaxFileSizeBytes)
                {
                    return null;
                }

                var content = File.ReadAllText(filePath);
                if (string.IsNullOrWhiteSpace(content))
                {
                    return null;
                }

                var wordCount = CountWords(content);
                var termFreqs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var term in searchTerms)
                {
                    if (string.IsNullOrWhiteSpace(term))
                    {
                        continue;
                    }

                    var count = CountOccurrences(content, term);
                    if (count > 0)
                    {
                        termFreqs[term] = count;
                    }
                }

                return new FileStats
                {
                    FilePath = filePath,
                    RelativePath = filePath,  // will be overwritten below
                    WordCount = Math.Max(1, wordCount),
                    TermFreqs = termFreqs
                };
            }
            catch
            {
                return null;
            }
        }

        private static FileStats? CollectFileStats(string filePath, IReadOnlyList<string> searchTerms, string workspaceRoot)
        {
            var result = CollectFileStats(filePath, searchTerms);
            if (!result.HasValue)
            {
                return null;
            }

            var stats = result.Value;
            stats.RelativePath = MakeRelativePath(workspaceRoot, filePath);
            return stats;
        }

        private double ComputeBm25Score(
            FileStats stats,
            IReadOnlyList<string> searchTerms,
            Dictionary<string, int> docFrequency,
            int docCount,
            double avgdl,
            string workspaceRoot)
        {
            var score = 0.0;
            var dl = stats.WordCount;

            foreach (var term in searchTerms)
            {
                if (string.IsNullOrWhiteSpace(term) || !stats.TermFreqs.TryGetValue(term, out var tf))
                {
                    continue;
                }

                docFrequency.TryGetValue(term, out var df);
                var idf = Math.Log(((docCount - df + 0.5) / (df + 0.5)) + 1.0);
                var numerator = tf * (Bm25K1 + 1.0);
                var denominator = tf + Bm25K1 * (1.0 - Bm25B + Bm25B * dl / avgdl);
                score += idf * (numerator / denominator);
            }

            // Path match bonus
            var relativePath = MakeRelativePath(workspaceRoot, stats.FilePath);
            foreach (var term in searchTerms)
            {
                if (!string.IsNullOrWhiteSpace(term) &&
                    relativePath.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    score += PathMatchBonus;
                    break;
                }
            }

            return score;
        }

        private static int CountWords(string content)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return 0;
            }

            var count = 0;
            var inWord = false;
            foreach (var ch in content)
            {
                if (char.IsLetterOrDigit(ch) || ch == '_')
                {
                    if (!inWord)
                    {
                        count++;
                        inWord = true;
                    }
                }
                else
                {
                    inWord = false;
                }
            }

            return count;
        }

        private async Task<string> GetWorkspaceRootAsync(EditorContext editorContext)
        {
            var solutionRoot = await GetSolutionRootAsync();
            if (!string.IsNullOrWhiteSpace(solutionRoot) && Directory.Exists(solutionRoot))
            {
                return solutionRoot;
            }

            var startDirectory = GetStartDirectory(editorContext);
            return FindNearestWorkspaceRoot(startDirectory);
        }

        private async Task<string> GetSolutionRootAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            try
            {
                var dte = await serviceProvider.GetServiceAsync(typeof(DTE)) as DTE2;
                var solutionPath = dte?.Solution?.FullName;
                if (string.IsNullOrWhiteSpace(solutionPath))
                {
                    return null;
                }

                return Path.GetDirectoryName(solutionPath);
            }
            catch
            {
                return null;
            }
        }

        private static string GetStartDirectory(EditorContext editorContext)
        {
            if (!string.IsNullOrWhiteSpace(editorContext?.FilePath))
            {
                return Path.GetDirectoryName(editorContext.FilePath);
            }

            return Environment.CurrentDirectory;
        }

        private static string FindNearestWorkspaceRoot(string startDirectory)
        {
            if (string.IsNullOrWhiteSpace(startDirectory) || !Directory.Exists(startDirectory))
            {
                return null;
            }

            var current = new DirectoryInfo(startDirectory);
            while (current != null)
            {
                try
                {
                    if (current.EnumerateFiles("*.sln").Any() ||
                        current.EnumerateFiles("*.csproj").Any() ||
                        current.EnumerateDirectories(".git").Any())
                    {
                        return current.FullName;
                    }
                }
                catch
                {
                }

                current = current.Parent;
            }

            return startDirectory;
        }

        private static IEnumerable<string> ExtractSearchTerms(string prompt, EditorContext editorContext)
        {
            var orderedTerms = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddTerm(string value)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    return;
                }

                var term = value.Trim();
                if (term.Length < 2)
                {
                    return;
                }

                if (StopWords.Contains(term))
                {
                    return;
                }

                if (seen.Add(term))
                {
                    orderedTerms.Add(term);
                }
            }

            foreach (var token in Tokenize(prompt))
            {
                AddTerm(token);
            }

            foreach (var alias in ExpandAliases(prompt))
            {
                AddTerm(alias);
            }

            foreach (var identifier in ExtractIdentifiers(editorContext?.SelectedText).Take(3))
            {
                AddTerm(identifier);
            }

            var fileStem = Path.GetFileNameWithoutExtension(editorContext?.FileName ?? string.Empty);
            AddTerm(fileStem);

            return orderedTerms;
        }

        private static IEnumerable<string> Tokenize(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                yield break;
            }

            foreach (Match match in Regex.Matches(value, @"[\p{L}\p{Nd}_]+"))
            {
                var token = match.Value.Trim();
                if (token.Length >= 3 || token.Any(char.IsUpper))
                {
                    yield return token;
                }
            }
        }

        private static IEnumerable<string> ExpandAliases(string prompt)
        {
            var text = prompt ?? string.Empty;

            if (ContainsAny(text, "\uAC80\uC0C9", "\uCC3E", "search", "find"))
            {
                yield return "search";
                yield return "find";
                yield return "context";
            }

            if (ContainsAny(text, "\uC218\uC815", "\uD3B8\uC9D1", "\uBCC0\uACBD", "modify", "edit", "patch", "replace", "rewrite"))
            {
                yield return "modify";
                yield return "edit";
                yield return "replace";
                yield return "patch";
            }

            if (ContainsAny(text, "\uC120\uD0DD", "selection"))
            {
                yield return "selection";
            }

            if (ContainsAny(text, "\uC801\uC6A9", "apply"))
            {
                yield return "apply";
            }

            if (ContainsAny(text, "\uD504\uB85C\uC81D\uD2B8", "\uC6CC\uD06C\uC2A4\uD398\uC774\uC2A4", "codebase", "workspace", "solution"))
            {
                yield return "workspace";
                yield return "solution";
            }
        }

        private static bool ContainsAny(string text, params string[] values)
        {
            return values.Any(value => text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static IEnumerable<string> ExtractIdentifiers(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                yield break;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match match in Regex.Matches(code, @"[A-Za-z_][A-Za-z0-9_]{2,}"))
            {
                if (seen.Add(match.Value))
                {
                    yield return match.Value;
                }
            }
        }

        private static IEnumerable<string> EnumerateCandidateFiles(string workspaceRoot, string activeFilePath)
        {
            var pending = new Stack<string>();
            pending.Push(workspaceRoot);

            while (pending.Count > 0)
            {
                var current = pending.Pop();
                IEnumerable<string> files;
                IEnumerable<string> directories;

                try
                {
                    files = Directory.EnumerateFiles(current);
                }
                catch
                {
                    continue;
                }

                foreach (var filePath in files)
                {
                    if (string.Equals(filePath, activeFilePath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (IsSearchableFile(filePath))
                    {
                        yield return filePath;
                    }
                }

                try
                {
                    directories = Directory.EnumerateDirectories(current);
                }
                catch
                {
                    continue;
                }

                foreach (var directory in directories)
                {
                    if (!ExcludedDirectories.Contains(Path.GetFileName(directory)))
                    {
                        pending.Push(directory);
                    }
                }
            }
        }

        private static bool IsSearchableFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return false;
            }

            return SearchableExtensions.Contains(Path.GetExtension(filePath));
        }

        private static int CountOccurrences(string content, string term)
        {
            if (string.IsNullOrWhiteSpace(content) || string.IsNullOrWhiteSpace(term))
            {
                return 0;
            }

            var count = 0;
            var startIndex = 0;
            while (startIndex < content.Length)
            {
                var index = content.IndexOf(term, startIndex, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                {
                    break;
                }

                count++;
                startIndex = index + term.Length;
            }

            return count;
        }

        private static string ExtractSnippet(string content, IReadOnlyList<string> searchTerms)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return string.Empty;
            }

            var normalized = content.Replace("\r\n", "\n");
            var anchorIndex = -1;
            foreach (var term in searchTerms)
            {
                anchorIndex = normalized.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                if (anchorIndex >= 0)
                {
                    break;
                }
            }

            if (anchorIndex < 0)
            {
                anchorIndex = 0;
            }

            var snippetStart = Math.Max(0, normalized.LastIndexOf('\n', Math.Max(0, anchorIndex - 240)));
            var snippetEnd = normalized.IndexOf('\n', Math.Min(normalized.Length - 1, anchorIndex + MaxSnippetLength));
            if (snippetEnd < 0)
            {
                snippetEnd = normalized.Length;
            }

            var snippet = normalized.Substring(snippetStart, Math.Min(snippetEnd - snippetStart, MaxSnippetLength)).Trim();
            if (snippet.Length >= MaxSnippetLength)
            {
                snippet += "\n...";
            }

            return snippet;
        }

        private static string MakeRelativePath(string rootPath, string filePath)
        {
            if (string.IsNullOrWhiteSpace(rootPath) || string.IsNullOrWhiteSpace(filePath))
            {
                return filePath ?? string.Empty;
            }

            if (!rootPath.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            {
                rootPath += Path.DirectorySeparatorChar;
            }

            return Uri.UnescapeDataString(new Uri(rootPath).MakeRelativeUri(new Uri(filePath)).ToString())
                .Replace('/', Path.DirectorySeparatorChar);
        }

        private static string GetLanguageFromFileName(string filePath)
        {
            switch (Path.GetExtension(filePath)?.ToLowerInvariant())
            {
                case ".cs":
                    return "csharp";
                case ".xaml":
                    return "xml";
                case ".json":
                    return "json";
                case ".xml":
                case ".csproj":
                case ".props":
                case ".targets":
                    return "xml";
                case ".js":
                case ".jsx":
                    return "javascript";
                case ".ts":
                case ".tsx":
                    return "typescript";
                case ".css":
                case ".scss":
                    return "css";
                case ".html":
                case ".htm":
                    return "html";
                case ".sql":
                    return "sql";
                case ".cpp":
                case ".hpp":
                    return "cpp";
                case ".c":
                case ".h":
                    return "c";
                case ".py":
                    return "python";
                case ".java":
                    return "java";
                case ".kt":
                    return "kotlin";
                case ".go":
                    return "go";
                case ".rs":
                    return "rust";
                case ".md":
                    return "markdown";
                default:
                    return "text";
            }
        }

        private static readonly HashSet<string> StopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the",
            "and",
            "for",
            "with",
            "this",
            "that",
            "from",
            "into",
            "please",
            "make",
            "more",
            "like",
            "codex",
            "vscode",
            "vs",
            "extension",
            "code",
            "\uD574\uC918",
            "\uD574\uC8FC\uC138\uC694",
            "\uBD80\uBD84",
            "\uB354",
            "\uCC98\uB7FC",
            "\uAC15\uD654",
            "\uAC15\uD654\uD574\uC918"
        };
    }
}
