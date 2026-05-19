using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeChingu
{
    public partial class ToolWindowControl
    {
        private static string BuildUnifiedDiff(string originalCode, string updatedCode)
        {
            var originalLines = SplitLines(originalCode);
            var updatedLines = SplitLines(updatedCode);
            var diffBuilder = new StringBuilder();

            diffBuilder.AppendLine("--- Original");
            diffBuilder.AppendLine("+++ Updated");
            diffBuilder.AppendLine();

            var lcs = BuildLcsTable(originalLines, updatedLines);
            var originalIndex = 0;
            var updatedIndex = 0;

            while (originalIndex < originalLines.Length && updatedIndex < updatedLines.Length)
            {
                if (string.Equals(originalLines[originalIndex], updatedLines[updatedIndex], StringComparison.Ordinal))
                {
                    diffBuilder.Append("  ").AppendLine(originalLines[originalIndex]);
                    originalIndex++;
                    updatedIndex++;
                }
                else if (lcs[originalIndex + 1, updatedIndex] >= lcs[originalIndex, updatedIndex + 1])
                {
                    diffBuilder.Append("- ").AppendLine(originalLines[originalIndex]);
                    originalIndex++;
                }
                else
                {
                    diffBuilder.Append("+ ").AppendLine(updatedLines[updatedIndex]);
                    updatedIndex++;
                }
            }

            while (originalIndex < originalLines.Length)
            {
                diffBuilder.Append("- ").AppendLine(originalLines[originalIndex]);
                originalIndex++;
            }

            while (updatedIndex < updatedLines.Length)
            {
                diffBuilder.Append("+ ").AppendLine(updatedLines[updatedIndex]);
                updatedIndex++;
            }

            return diffBuilder.ToString().TrimEnd();
        }

        private static bool TryExtractCodeOnly(string content, out string code)
        {
            code = string.Empty;

            if (string.IsNullOrWhiteSpace(content))
            {
                return false;
            }

            var fencedCode = ExtractFirstFencedCodeBlock(content);
            if (!string.IsNullOrWhiteSpace(fencedCode))
            {
                code = fencedCode;
                return true;
            }

            if (IsLikelyPureCode(content))
            {
                code = content.TrimStart('\r', '\n').TrimEnd();
                return true;
            }

            return false;
        }

        private static string GetContextBaseIndentation(Services.EditorContext context)
        {
            if (context == null || string.IsNullOrEmpty(context.FullText) || !context.HasSelection || context.SelectionStartLine < 1)
            {
                return string.Empty;
            }

            var lines = SplitLines(context.FullText);
            int startIndex = context.SelectionStartLine - 1;

            if (startIndex >= 0 && startIndex < lines.Length)
            {
                var line = lines[startIndex];
                if (!string.IsNullOrWhiteSpace(line))
                {
                    return new string(line.TakeWhile(c => c == ' ' || c == '\t').ToArray());
                }
            }

            for (int i = startIndex - 1; i >= 0; i--)
            {
                var line = lines[i];
                if (!string.IsNullOrWhiteSpace(line))
                {
                    return new string(line.TakeWhile(c => c == ' ' || c == '\t').ToArray());
                }
            }

            return string.Empty;
        }

        private static string AdjustIndentation(Services.EditorContext context, string updatedCode)
        {
            if (context == null || !context.HasSelection || string.IsNullOrEmpty(updatedCode))
            {
                return updatedCode;
            }

            var originalIndent = GetContextBaseIndentation(context);
            var lines = SplitLines(updatedCode);
            var outNewline = updatedCode.Contains("\r\n") ? "\r\n" : "\n";

            int originalBodyIndent = originalIndent.Length + 4;
            var originalSelLines = SplitLines(context.SelectedText ?? context.FullText);
            if (originalSelLines.Length > 1)
            {
                originalBodyIndent = GetLeadingWhitespaceCount(originalSelLines[1]);
            }

            int headerIndex = -1;
            int firstCodeIndent = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (!string.IsNullOrWhiteSpace(line))
                {
                    headerIndex = i;
                    firstCodeIndent = GetLeadingWhitespaceCount(line);
                    break;
                }
            }

            int bodyMinIndent = int.MaxValue;
            for (int i = headerIndex + 1; i < lines.Length; i++)
            {
                var line = lines[i];
                if (!string.IsNullOrWhiteSpace(line))
                {
                    int leading = GetLeadingWhitespaceCount(line);
                    bodyMinIndent = Math.Min(bodyMinIndent, leading);
                }
            }
            if (bodyMinIndent == int.MaxValue)
            {
                bodyMinIndent = 0;
            }

            bool firstLineUnchanged = false;
            if (context.HasSelection && headerIndex >= 0 && lines.Length > headerIndex)
            {
                var originalSelLines2 = SplitLines(context.SelectedText ?? context.FullText);
                if (originalSelLines2.Length > 0)
                {
                    var originalFirstContent = originalSelLines2[0].TrimStart(' ', '\t');
                    var updatedFirstLine = lines[headerIndex];
                    var updatedFirstContent = updatedFirstLine.TrimStart(' ', '\t');
                    firstLineUnchanged = string.Equals(updatedFirstContent, originalFirstContent, StringComparison.OrdinalIgnoreCase);
                }
            }
            if (firstLineUnchanged)
            {
                bodyMinIndent = Math.Max(0, bodyMinIndent - 4);
            }

            var result = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    result.Append(line);
                    if (i < lines.Length - 1)
                    {
                        result.Append(outNewline);
                    }
                    continue;
                }

                int leadingCount = GetLeadingWhitespaceCount(line);
                string trimmedLine = line.TrimStart(' ', '\t');
                int currentIndent;

                if (i <= headerIndex)
                {
                    int headerRelative = leadingCount - firstCodeIndent;
                    currentIndent = originalIndent.Length + headerRelative;
                    result.Append(new string(' ', currentIndent));
                }
                else
                {
                    string trimmed = trimmedLine.Trim();
                    int bodyRelative = leadingCount - bodyMinIndent;
                    if (trimmed == "{" || trimmed.EndsWith("{") || trimmed == "}" || trimmed.EndsWith("}"))
                    {
                        currentIndent = originalIndent.Length;
                    }
                    else
                    {
                        bodyRelative = Math.Max(0, bodyRelative - 4);
                        currentIndent = originalBodyIndent + bodyRelative;
                    }
                    result.Append(new string(' ', currentIndent));
                }

                result.Append(trimmedLine);
                if (i < lines.Length - 1)
                {
                    result.Append(outNewline);
                }
            }
            return result.ToString();
        }

        private static bool TryResolveUpdatedCode(Services.EditorContext context, string content, out string updatedCode, out string failureMessage)
                {
                    System.Diagnostics.Debug.WriteLine("=== TryResolveUpdatedCode CALLED, content len=" + (content?.Length ?? 0) + ", hasSelection=" + (context?.HasSelection ?? false));
                    updatedCode = string.Empty;
                    failureMessage = string.Empty;

                    var originalCode = context != null && context.HasSelection ? context.SelectedText : context?.FullText;

            if (TryParseSearchReplaceBlocks(content, out var blocks))
            {
                var localBlocks = blocks
                    .Where(b => string.IsNullOrWhiteSpace(b.FilePath))
                    .ToList();

                if (localBlocks.Count > 0)
                {
                    if (TryApplySearchReplaceBlocks(originalCode, localBlocks, out updatedCode, out var editFailure))
                    {
                        System.Diagnostics.Debug.WriteLine("TryApply success, updated len=" + updatedCode.Length);
                        return true;
                    }

                    failureMessage = editFailure;
                    System.Diagnostics.Debug.WriteLine("TryResolve failure: " + failureMessage);
                    return false;
                }
            }

            if (TryExtractCodeOnly(content, out updatedCode))
            {
                System.Diagnostics.Debug.WriteLine("TryResolve: TryExtract success, code len=" + updatedCode.Length);
                updatedCode = AdjustIndentation(context, updatedCode);
                System.Diagnostics.Debug.WriteLine("TryResolve: Adjust returned, code len=" + updatedCode.Length);

                if (context != null && context.HasSelection && !string.IsNullOrEmpty(originalCode))
                {
                    int trailingWhitespaceCount = 0;
                    for (int i = originalCode.Length - 1; i >= 0; i--)
                    {
                        if (char.IsWhiteSpace(originalCode[i]))
                            trailingWhitespaceCount++;
                        else
                            break;
                    }

                    if (trailingWhitespaceCount > 0)
                    {
                        string trailing = originalCode.Substring(originalCode.Length - trailingWhitespaceCount);
                        updatedCode = updatedCode.TrimEnd() + trailing;
                    }
                }

                System.Diagnostics.Debug.WriteLine("TryResolve success path (Extract), updated len=" + updatedCode.Length);
                return true;
            }

            failureMessage =
                "The model returned explanation text together with the edit, so it was not auto-applied.\r\n\r\n"
                + (content ?? string.Empty);
            System.Diagnostics.Debug.WriteLine("TryResolve failure: " + failureMessage);
            return false;
        }

        private static bool TryParseSearchReplaceBlocks(string content, out IReadOnlyList<SearchReplaceBlock> blocks)
        {
            var matches = Regex.Matches(
                content ?? string.Empty,
                "<<<<<<< SEARCH(?:\\s+\\[([^\\]]+)\\])?\\r?\\n([\\s\\S]*?)\\r?\\n=======\\r?\\n([\\s\\S]*?)\\r?\\n>>>>>>> REPLACE",
                RegexOptions.Singleline);

            if (matches.Count == 0)
            {
                blocks = Array.Empty<SearchReplaceBlock>();
                return false;
            }

            var parsedBlocks = new List<SearchReplaceBlock>();
            foreach (Match match in matches)
            {
                var filePath = match.Groups[1].Success ? match.Groups[1].Value.Trim() : null;
                parsedBlocks.Add(new SearchReplaceBlock
                {
                    FilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath,
                    SearchText = match.Groups[2].Value.TrimEnd('\r', '\n'),
                    ReplaceText = match.Groups[3].Value.TrimEnd('\r', '\n')
                });
            }

            blocks = parsedBlocks;
            return parsedBlocks.Count > 0;
        }

        private static string AdjustBlockIndentation(string searchText, string replaceText)
        {
            System.Diagnostics.Debug.WriteLine("=== AdjustBlockIndentation CALLED, search len=" + (searchText?.Length ?? 0) + ", replace len=" + (replaceText?.Length ?? 0));
            if (string.IsNullOrEmpty(searchText) || string.IsNullOrEmpty(replaceText))
                return replaceText;

            var searchLines = SplitLines(searchText);
            var replaceLines = SplitLines(replaceText);
            var outNewline = replaceText.Contains("\r\n") ? "\r\n" : "\n";

            // Variables at method scope
            string originalIndent = "";
            int originalBodyIndent = 0;
            int headerEndIndex = -1;
            int firstCodeIndent = 0;
            int bodyStartIndex = -1;
            int bodyMinIndent = int.MaxValue;
            bool firstLineUnchanged = false;

            // Original from search
            for (int i = 0; i < searchLines.Length; i++)
            {
                var line = searchLines[i];
                if (!string.IsNullOrWhiteSpace(line))
                {
                    originalIndent = new string(line.TakeWhile(c => c == ' ' || c == '\t').ToArray());
                    break;
                }
            }
            originalBodyIndent = originalIndent.Length + 4;
            if (searchLines.Length > 1)
            {
                for (int i = 1; i < searchLines.Length; i++)
                {
                    var line = searchLines[i];
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        originalBodyIndent = GetLeadingWhitespaceCount(line);
                        break;
                    }
                }
            }

            // Header in replace
            for (int i = 0; i < replaceLines.Length; i++)
            {
                var line = replaceLines[i];
                if (!string.IsNullOrWhiteSpace(line))
                {
                    firstCodeIndent = GetLeadingWhitespaceCount(line);
                    var trimmed = line.TrimStart(' ', '\t').Trim();
                    if (trimmed.Contains("{"))
                    {
                        headerEndIndex = i;
                        bodyStartIndex = i + 1;
                        break;
                    }
                    else if (headerEndIndex < 0)
                    {
                        headerEndIndex = i;
                    }
                }
            }
            if (bodyStartIndex < 0) bodyStartIndex = headerEndIndex + 1;

            // Body min
            bodyMinIndent = int.MaxValue;
            for (int i = bodyStartIndex; i < replaceLines.Length; i++)
            {
                var line = replaceLines[i];
                if (!string.IsNullOrWhiteSpace(line))
                {
                    int leading = GetLeadingWhitespaceCount(line);
                    bodyMinIndent = Math.Min(bodyMinIndent, leading);
                }
            }
            if (bodyMinIndent == int.MaxValue) bodyMinIndent = firstCodeIndent;

            // Unchanged check - fix Split with '\n'
            if (headerEndIndex >= 0 && searchLines.Length > 0)
            {
                var originalFirst = searchLines[0].TrimStart(' ', '\t').Trim();
                var updatedHeader = string.Join(outNewline, replaceLines.Take(headerEndIndex + 1)).TrimStart(' ', '\t').Trim();
                firstLineUnchanged = originalFirst.Contains(updatedHeader.Split(new[] { '\n' }, StringSplitOptions.None)[0]);
            }
            if (firstLineUnchanged && bodyMinIndent > originalBodyIndent)
            {
                bodyMinIndent = originalBodyIndent;
            }

            var result = new StringBuilder();
            for (int i = 0; i < replaceLines.Length; i++)
            {
                var line = replaceLines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    result.Append(line + outNewline);
                    continue;
                }

                int leadingCount = GetLeadingWhitespaceCount(line);
                string trimmedLine = line.TrimStart(' ', '\t');

                int currentIndent = 0;
                if (i <= headerEndIndex)
                {
                    currentIndent = originalIndent.Length;
                }
                else
                {
                    string trimmed = trimmedLine.Trim();
                    int bodyRelative = leadingCount - bodyMinIndent;
                    if (trimmed == "{" || trimmed.EndsWith("{") || trimmed == "}" || trimmed.EndsWith("}"))
                    {
                        currentIndent = originalIndent.Length;
                    }
                    else
                    {
                        bodyRelative = Math.Max(0, bodyRelative - 4);
                        currentIndent = originalBodyIndent + bodyRelative;
                    }
                }

                result.Append(new string(' ', currentIndent));
                result.Append(trimmedLine);
                if (i < replaceLines.Length - 1)
                {
                    result.Append(outNewline);
                }
            }
            System.Diagnostics.Debug.WriteLine("AdjustBlockIndentation END, result len=" + result.Length);
            var debugLines = SplitLines(result.ToString());
            for (int d = 0; d < Math.Min(5, debugLines.Length); d++) {
                var dline = debugLines[d];
                int dleading = GetLeadingWhitespaceCount(dline);
                var dtrimmedSource = dline.TrimStart(' ', '\t');
                string dtrimmed = dtrimmedSource.Length <= 50 ? dtrimmedSource : dtrimmedSource.Substring(0, 50);
                System.Diagnostics.Debug.WriteLine("Replace Line " + d + ": '" + dtrimmed + "' leading=" + dleading);
            }
            return result.ToString().TrimEnd();
        }

        private static bool TryApplySearchReplaceBlocks(string originalCode, IReadOnlyList<SearchReplaceBlock> blocks, out string updatedCode, out string failureMessage)
        {
            System.Diagnostics.Debug.WriteLine("=== TryApplySearchReplaceBlocks CALLED, blocks count=" + blocks.Count + ", original len=" + (originalCode?.Length ?? 0));
            updatedCode = string.Empty;
            failureMessage = string.Empty;

            if (blocks == null || blocks.Count == 0)
            {
                failureMessage = "No blocks to apply.";
                System.Diagnostics.Debug.WriteLine("TryApply failure: no blocks");
                return false;
            }

            if (string.IsNullOrEmpty(originalCode) && blocks.Count > 1)
            {
                failureMessage = "Multiple blocks but no original code provided.";
                System.Diagnostics.Debug.WriteLine("TryApply failure: multiple blocks no original");
                return false;
            }

            var working = originalCode ?? string.Empty;

            foreach (var block in blocks)
            {
                if (!string.IsNullOrWhiteSpace(block.FilePath))
                {
                    failureMessage = "Block target file path should be resolved by caller before local apply.";
                    System.Diagnostics.Debug.WriteLine("TryApply failure: unresolved file path in local apply");
                    return false;
                }

                var replaceText = block.ReplaceText ?? string.Empty;
                var searchIndex = working.IndexOf(block.SearchText, StringComparison.Ordinal);
                System.Diagnostics.Debug.WriteLine("TryApply: block search len=" + block.SearchText.Length + ", replace len=" + replaceText.Length + ", searchIndex=" + searchIndex);

                if (searchIndex < 0)
                {
                    var normalizedWorking = NormalizeLineEndings(working);
                    var normalizedSearch = NormalizeLineEndings(block.SearchText);
                    var normalizedIndex = normalizedWorking.IndexOf(normalizedSearch, StringComparison.Ordinal);

                    if (normalizedIndex >= 0)
                    {
                        var normalizedReplace = NormalizeLineEndings(replaceText);
                        normalizedWorking = normalizedWorking.Substring(0, normalizedIndex)
                            + normalizedReplace
                            + normalizedWorking.Substring(normalizedIndex + normalizedSearch.Length);
                        working = RestoreLineEndings(normalizedWorking, working.Contains("\r\n") ? "\r\n" : "\n");
                        continue;
                    }

                    failureMessage = "Search text not found in original code.";
                    System.Diagnostics.Debug.WriteLine("TryApply failure: search not found");
                    return false;
                }

                working = working.Substring(0, searchIndex)
                    + replaceText
                    + working.Substring(searchIndex + block.SearchText.Length);
            }

            updatedCode = working;
            System.Diagnostics.Debug.WriteLine("TryApply success, updated len=" + updatedCode.Length);
            return true;
        }

        private static string[] SplitLines(string text)
        {
            return Regex.Split(text ?? string.Empty, "\r\n|\r|\n");
        }

        private static long[,] BuildLcsTable(string[] a, string[] b)
        {
            var m = a.Length;
            var n = b.Length;
            var lcs = new long[m + 1, n + 1];
            for (int i = 1; i <= m; i++)
            {
                for (int j = 1; j <= n; j++)
                {
                    if (string.Equals(a[i - 1], b[j - 1], StringComparison.Ordinal))
                    {
                        lcs[i, j] = lcs[i - 1, j - 1] + 1;
                    }
                    else
                    {
                        lcs[i, j] = Math.Max(lcs[i - 1, j], lcs[i, j - 1]);
                    }
                }
            }
            return lcs;
        }

        private static string ExtractFirstFencedCodeBlock(string content)
        {
            var match = Regex.Match(content, @"```(?:[a-zA-Z0-9]+)?\s*\r?\n(.*?)\r?\n```", RegexOptions.Singleline);
            return match.Success ? match.Groups[1].Value : string.Empty;
        }

        private static bool IsLikelyPureCode(string content)
        {
            var lines = SplitLines(content);
            var codeLines = 0;
            var commentLines = 0;
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;
                if (trimmed.StartsWith("//") || trimmed.StartsWith("/*") || trimmed.Contains("/*") && trimmed.Contains("*/")) commentLines++;
                else codeLines++;
            }
            return codeLines > commentLines * 2;
        }

        private static int GetLeadingWhitespaceCount(string line)
        {
            int count = 0;
            for (int j = 0; j < line.Length; j++)
            {
                if (line[j] == ' ')
                {
                    count += 1;
                }
                else if (line[j] == '\t')
                {
                    count += 4;
                }
                else
                {
                    break;
                }
            }
            return count;
        }

        private static string NormalizeLineEndings(string content)
        {
            return (content ?? string.Empty)
                .Replace("\r\n", "\n")
                .Replace('\r', '\n');
        }

        private static string RestoreLineEndings(string content, string newline)
        {
            return NormalizeLineEndings(content).Replace("\n", newline);
        }

        public class SearchReplaceBlock
        {
            public string FilePath { get; set; }
            public string SearchText { get; set; }
            public string ReplaceText { get; set; }
        }

        private sealed class EditRequestResult
        {
            public string TranscriptText { get; set; }
            public bool ClearPrompt { get; set; }
        }
    }
}
