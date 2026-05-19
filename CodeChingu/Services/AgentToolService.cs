using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CodeChingu.Actions;
using CodeChingu.Providers;

namespace CodeChingu.Services
{
    public class AgentToolService
    {
        private const int MaxIterations = 8;
        private const int MaxFileReadBytes = 32 * 1024; // 32 KB

        private static readonly Regex ToolCallRegex = new Regex(
            @"<tool_call>(\w+)\(([^)]*)\)</tool_call>",
            RegexOptions.Compiled);

        private readonly ICodebaseContextService codebaseContextService;
        private readonly string workspaceRoot;

        public AgentToolService(ICodebaseContextService codebaseContextService, string workspaceRoot)
        {
            this.codebaseContextService = codebaseContextService;
            this.workspaceRoot = workspaceRoot ?? string.Empty;
        }

        public async Task<string> RunAgentLoopAsync(
            IProvider provider,
            List<ChatMessage> messages,
            float temperature,
            int? maxTokens,
            Action<string> onProgress,
            CancellationToken cancellationToken)
        {
            var history = new List<ChatMessage>(messages);
            var finalContent = string.Empty;

            for (var iteration = 0; iteration < MaxIterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                onProgress?.Invoke($"[Agent iteration {iteration + 1}/{MaxIterations}] Thinking...\n");

                var response = await provider.SendChatCompletionAsync(history, temperature, maxTokens, ReasoningEffort.Balanced, cancellationToken);
                if (!response.Success)
                {
                    finalContent += $"\nError: {response.ErrorMessage}";
                    break;
                }

                var content = response.Content ?? string.Empty;
                finalContent = content;
                onProgress?.Invoke(content + "\n");

                var toolCalls = ParseToolCalls(content);
                if (toolCalls.Count == 0)
                {
                    break;
                }

                history.Add(new ChatMessage { Role = "assistant", Content = content });

                var toolResultBuilder = new StringBuilder();
                foreach (var (toolName, toolArgs) in toolCalls)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var result = await ExecuteToolAsync(toolName, toolArgs, cancellationToken);
                    toolResultBuilder.AppendLine($"Tool result for {toolName}({toolArgs}):");
                    toolResultBuilder.AppendLine(result);
                    toolResultBuilder.AppendLine();
                    onProgress?.Invoke($"[Tool: {toolName}({toolArgs})]\n{result}\n");
                }

                history.Add(new ChatMessage { Role = "user", Content = toolResultBuilder.ToString().TrimEnd() });
            }

            return finalContent;
        }

        private List<(string name, string args)> ParseToolCalls(string content)
        {
            var result = new List<(string, string)>();
            if (string.IsNullOrWhiteSpace(content))
            {
                return result;
            }

            foreach (Match m in ToolCallRegex.Matches(content))
            {
                result.Add((m.Groups[1].Value, m.Groups[2].Value.Trim()));
            }

            return result;
        }

        private async Task<string> ExecuteToolAsync(string toolName, string args, CancellationToken cancellationToken)
        {
            switch (toolName.ToLowerInvariant())
            {
                case "read_file":
                    return ReadFile(args);

                case "list_files":
                    return ListFiles(args);

                case "search_code":
                    return await SearchCodeAsync(args, cancellationToken);

                default:
                    return $"Unknown tool: {toolName}";
            }
        }

        private string ReadFile(string relativeOrAbsolutePath)
        {
            try
            {
                var resolved = ResolveAndValidatePath(relativeOrAbsolutePath.Trim('"', '\'', ' '));
                if (resolved == null)
                {
                    return "Access denied: path is outside workspace root or invalid.";
                }

                if (!File.Exists(resolved))
                {
                    return $"File not found: {relativeOrAbsolutePath}";
                }

                var info = new FileInfo(resolved);
                if (info.Length > MaxFileReadBytes)
                {
                    using var fs = new FileStream(resolved, FileMode.Open, FileAccess.Read);
                    var buffer = new byte[MaxFileReadBytes];
                    var read = fs.Read(buffer, 0, buffer.Length);
                    return Encoding.UTF8.GetString(buffer, 0, read) + "\n... (truncated to 32 KB)";
                }

                return File.ReadAllText(resolved);
            }
            catch (Exception ex)
            {
                return $"Error reading file: {ex.Message}";
            }
        }

        private string ListFiles(string relativeDir)
        {
            try
            {
                var resolved = ResolveAndValidatePath(relativeDir.Trim('"', '\'', ' '));
                if (resolved == null)
                {
                    return "Access denied: path is outside workspace root or invalid.";
                }

                if (!Directory.Exists(resolved))
                {
                    return $"Directory not found: {relativeDir}";
                }

                var sb = new StringBuilder();
                foreach (var file in Directory.EnumerateFiles(resolved, "*", SearchOption.TopDirectoryOnly))
                {
                    sb.AppendLine(Path.GetFileName(file));
                }

                foreach (var dir in Directory.EnumerateDirectories(resolved, "*", SearchOption.TopDirectoryOnly))
                {
                    sb.AppendLine(Path.GetFileName(dir) + "/");
                }

                return sb.Length == 0 ? "(empty)" : sb.ToString().TrimEnd();
            }
            catch (Exception ex)
            {
                return $"Error listing files: {ex.Message}";
            }
        }

        private async Task<string> SearchCodeAsync(string query, CancellationToken cancellationToken)
        {
            try
            {
                var context = await codebaseContextService.BuildContextAsync(null, query, cancellationToken);
                if (context?.Hits == null || context.Hits.Count == 0)
                {
                    return "No matches found.";
                }

                var sb = new StringBuilder();
                foreach (var hit in context.Hits)
                {
                    sb.AppendLine($"File: {hit.RelativePath}");
                    sb.AppendLine($"Reason: {hit.MatchReason}");
                    sb.AppendLine($"Snippet:");
                    sb.AppendLine(hit.Snippet);
                    sb.AppendLine();
                }

                return sb.ToString().TrimEnd();
            }
            catch (Exception ex)
            {
                return $"Search failed: {ex.Message}";
            }
        }

        private string ResolveAndValidatePath(string inputPath)
        {
            if (string.IsNullOrWhiteSpace(inputPath))
            {
                return null;
            }

            string resolved;
            if (Path.IsPathRooted(inputPath))
            {
                resolved = inputPath;
            }
            else
            {
                resolved = string.IsNullOrWhiteSpace(workspaceRoot)
                    ? inputPath
                    : Path.GetFullPath(Path.Combine(workspaceRoot, inputPath));
            }

            // Prevent path traversal outside workspace root
            if (!string.IsNullOrWhiteSpace(workspaceRoot))
            {
                var root = Path.GetFullPath(workspaceRoot);
                var resolvedFull = Path.GetFullPath(resolved);
                if (!resolvedFull.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
            }

            return resolved;
        }

        public static string BuildAgentSystemPrompt()
        {
            return
                "You are an autonomous coding assistant. You can call tools to read files and search code.\n" +
                "Available tools (use exactly this format in your response):\n" +
                "  <tool_call>read_file(relative/path/to/file.cs)</tool_call>\n" +
                "  <tool_call>search_code(search query terms)</tool_call>\n" +
                "  <tool_call>list_files(relative/directory/path)</tool_call>\n" +
                "Use tools when you need more information. When you have enough information, provide your final answer without any <tool_call> tags.";
        }
    }
}
