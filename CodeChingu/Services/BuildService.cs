using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CodeChingu.Services
{
    public class BuildDiagnostic
    {
        public string FilePath { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public string Severity { get; set; } // "error" or "warning"
        public string Code { get; set; }
        public string Message { get; set; }
    }

    public class BuildResult
    {
        public bool Success { get; set; }
        public List<BuildDiagnostic> Diagnostics { get; set; } = new List<BuildDiagnostic>();
        public string RawOutput { get; set; }
        public string ErrorMessage { get; set; }
    }

    public static class BuildService
    {
        private const string MsBuildPath =
            @"C:\Program Files (x86)\Microsoft Visual Studio\2019\Professional\MSBuild\Current\Bin\MSBuild.exe";

        private static readonly Regex DiagnosticRegex = new Regex(
            @"^(.+)\((\d+),(\d+)\)\s*:\s*(error|warning)\s+(\w+)\s*:\s*(.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static async Task<BuildResult> RunAsync(string solutionPath, string configuration = "Debug", CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(solutionPath) || !File.Exists(solutionPath))
            {
                return new BuildResult { ErrorMessage = $"Solution not found: {solutionPath}" };
            }

            var msBuild = FindMsBuildExe();
            if (msBuild == null)
            {
                return new BuildResult { ErrorMessage = "MSBuild.exe not found. Ensure Visual Studio 2019 is installed." };
            }

            var args = $"\"{solutionPath}\" -p:Configuration={configuration} -p:Platform=x64 -m -nologo -v:minimal";
            var outputBuilder = new StringBuilder();

            try
            {
                var psi = new ProcessStartInfo(msBuild, args)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                using var process = new Process { StartInfo = psi };
                process.OutputDataReceived += (s, e) => { if (e.Data != null) outputBuilder.AppendLine(e.Data); };
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) outputBuilder.AppendLine(e.Data); };

                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                await Task.Run(() =>
                {
                    while (!process.HasExited)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        process.WaitForExit(200);
                    }
                }, cancellationToken);

                if (!process.HasExited)
                {
                    process.Kill();
                }

                var rawOutput = outputBuilder.ToString();
                var diagnostics = ParseDiagnostics(rawOutput);
                return new BuildResult
                {
                    Success = process.ExitCode == 0,
                    Diagnostics = diagnostics,
                    RawOutput = rawOutput
                };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new BuildResult { ErrorMessage = $"Build process failed: {ex.Message}" };
            }
        }

        public static string FindSolutionFile(string workspaceRoot)
        {
            if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
            {
                return null;
            }

            var files = Directory.GetFiles(workspaceRoot, "*.sln", SearchOption.TopDirectoryOnly);
            return files.Length > 0 ? files[0] : null;
        }

        private static List<BuildDiagnostic> ParseDiagnostics(string output)
        {
            var result = new List<BuildDiagnostic>();
            if (string.IsNullOrWhiteSpace(output))
            {
                return result;
            }

            foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var m = DiagnosticRegex.Match(line.Trim());
                if (!m.Success)
                {
                    continue;
                }

                result.Add(new BuildDiagnostic
                {
                    FilePath = m.Groups[1].Value.Trim(),
                    Line = int.TryParse(m.Groups[2].Value, out var ln) ? ln : 0,
                    Column = int.TryParse(m.Groups[3].Value, out var col) ? col : 0,
                    Severity = m.Groups[4].Value.ToLowerInvariant(),
                    Code = m.Groups[5].Value,
                    Message = m.Groups[6].Value.Trim()
                });
            }

            return result;
        }

        private static string FindMsBuildExe()
        {
            if (File.Exists(MsBuildPath))
            {
                return MsBuildPath;
            }

            // Try VS 2022 path as fallback
            var vs2022 = MsBuildPath.Replace("2019", "2022");
            if (File.Exists(vs2022))
            {
                return vs2022;
            }

            return null;
        }
    }
}
