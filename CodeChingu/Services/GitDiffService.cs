using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CodeChingu.Services
{
    public sealed class GitDiffService : IGitDiffService
    {
        public Task<GitDiffContext> CaptureWorkingTreeDiffAsync(EditorContext editorContext, CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                var repositoryRoot = FindRepositoryRoot(editorContext);
                if (string.IsNullOrWhiteSpace(repositoryRoot))
                {
                    return new GitDiffContext
                    {
                        ErrorMessage = "No git repository was found for the current file or workspace."
                    };
                }

                var staged = RunGitCommand(repositoryRoot, "diff --cached --no-ext-diff --unified=3 --relative");
                var unstaged = RunGitCommand(repositoryRoot, "diff --no-ext-diff --unified=3 --relative");

                if (staged.HasError)
                {
                    return new GitDiffContext
                    {
                        RepositoryRoot = repositoryRoot,
                        ErrorMessage = staged.ErrorMessage
                    };
                }

                if (unstaged.HasError)
                {
                    return new GitDiffContext
                    {
                        RepositoryRoot = repositoryRoot,
                        ErrorMessage = unstaged.ErrorMessage
                    };
                }

                var builder = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(staged.Output))
                {
                    builder.AppendLine("Staged changes:");
                    builder.AppendLine(staged.Output.Trim());
                    builder.AppendLine();
                }

                if (!string.IsNullOrWhiteSpace(unstaged.Output))
                {
                    builder.AppendLine("Unstaged changes:");
                    builder.AppendLine(unstaged.Output.Trim());
                }

                return new GitDiffContext
                {
                    RepositoryRoot = repositoryRoot,
                    DiffText = builder.ToString().Trim()
                };
            }, cancellationToken);
        }

        private static string FindRepositoryRoot(EditorContext editorContext)
        {
            var startDirectory = !string.IsNullOrWhiteSpace(editorContext?.FilePath)
                ? Path.GetDirectoryName(editorContext.FilePath)
                : Environment.CurrentDirectory;

            if (string.IsNullOrWhiteSpace(startDirectory) || !Directory.Exists(startDirectory))
            {
                return null;
            }

            var current = new DirectoryInfo(startDirectory);
            while (current != null)
            {
                if (Directory.Exists(Path.Combine(current.FullName, ".git")))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }

            return null;
        }

        private static GitCommandResult RunGitCommand(string workingDirectory, string arguments)
        {
            try
            {
                using (var process = new Process())
                {
                    process.StartInfo = new ProcessStartInfo
                    {
                        FileName = "git",
                        Arguments = arguments,
                        WorkingDirectory = workingDirectory,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };

                    process.Start();
                    var output = process.StandardOutput.ReadToEnd();
                    var error = process.StandardError.ReadToEnd();
                    process.WaitForExit();

                    if (process.ExitCode != 0)
                    {
                        return new GitCommandResult
                        {
                            HasError = true,
                            ErrorMessage = string.IsNullOrWhiteSpace(error)
                                ? $"git exited with code {process.ExitCode}."
                                : error.Trim()
                        };
                    }

                    return new GitCommandResult
                    {
                        Output = output
                    };
                }
            }
            catch (Exception ex)
            {
                return new GitCommandResult
                {
                    HasError = true,
                    ErrorMessage = $"Failed to run git: {ex.Message}"
                };
            }
        }

        private sealed class GitCommandResult
        {
            public string Output { get; set; }
            public bool HasError { get; set; }
            public string ErrorMessage { get; set; }
        }
    }
}
