using System.Text;
using System.Text.RegularExpressions;

namespace BranchFox.Services;

public sealed class ParsedFilePatch
{
    public List<string> HeaderLines { get; } = new();
    public List<string> HunkLines { get; } = new();
}

public static class PatchBuilder
{
    private static readonly Regex HunkHeader = new(
        @"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@(.*)$",
        RegexOptions.Compiled);

    public static List<ParsedFilePatch> Parse(string patchText)
    {
        var result = new List<ParsedFilePatch>();
        ParsedFilePatch? current = null;
        var inHunk = false;

        var normalized = patchText.Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (var line in normalized.Split('\n'))
        {
            if (line.Length == 0)
                continue;

            if (line.StartsWith("diff --git", StringComparison.Ordinal))
            {
                current = new ParsedFilePatch();
                result.Add(current);
                current.HeaderLines.Add(line);
                inHunk = false;
                continue;
            }

            if (current == null)
                continue;

            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                current.HunkLines.Add(line);
                inHunk = true;
                continue;
            }

            if (inHunk)
                current.HunkLines.Add(line);
            else
                current.HeaderLines.Add(line);
        }

        return result.Where(p => p.HunkLines.Count > 0).ToList();
    }

    public static string BuildHunkPatch(ParsedFilePatch file, int hunkIndex)
    {
        var hunks = SplitHunks(file.HunkLines);
        if (hunkIndex < 0 || hunkIndex >= hunks.Count)
            throw new InvalidOperationException("The selected hunk no longer exists. Refresh the file diff and try again.");

        return Compose(file.HeaderLines, hunks[hunkIndex]);
    }

    public static string BuildLinePatch(ParsedFilePatch file, int hunkIndex, IReadOnlySet<int> selectedBodyIndices)
    {
        var hunks = SplitHunks(file.HunkLines);
        if (hunkIndex < 0 || hunkIndex >= hunks.Count)
            throw new InvalidOperationException("The selected hunk no longer exists. Refresh the file diff and try again.");

        var hunk = hunks[hunkIndex];
        var header = hunk[0];
        var match = HunkHeader.Match(header);
        if (!match.Success)
            throw new InvalidOperationException("Could not parse the hunk header.");

        var oldStart = int.Parse(match.Groups[1].Value);
        var trailing = match.Groups[5].Value;

        var lines = new List<string>();
        var oldCount = 0;
        var newCount = 0;
        var changed = 0;
        var bodyIndex = -1;

        for (var i = 1; i < hunk.Count; i++)
        {
            var raw = hunk[i];
            if (raw.Length > 0 && raw[0] == '\\')
            {
                lines.Add(raw);
                continue;
            }

            bodyIndex++;
            if (raw.Length == 0)
            {
                lines.Add(" ");
                oldCount++;
                newCount++;
                continue;
            }

            var prefix = raw[0];
            var content = raw[1..];
            var selected = selectedBodyIndices.Contains(bodyIndex);

            switch (prefix)
            {
                case '+':
                    if (selected)
                    {
                        lines.Add(raw);
                        newCount++;
                        changed++;
                    }
                    break;
                case '-':
                    if (selected)
                    {
                        lines.Add(raw);
                        oldCount++;
                        changed++;
                    }
                    else
                    {
                        lines.Add(" " + content);
                        oldCount++;
                        newCount++;
                    }
                    break;
                case ' ':
                    lines.Add(raw);
                    oldCount++;
                    newCount++;
                    break;
                default:
                    lines.Add(raw);
                    break;
            }
        }

        if (changed == 0)
            throw new InvalidOperationException("Select at least one changed line to stage.");

        var newHeader = $"@@ -{oldStart},{oldCount} +{oldStart},{newCount} @@{trailing}";
        var rebuilt = new List<string> { newHeader };
        rebuilt.AddRange(lines);
        return Compose(file.HeaderLines, rebuilt);
    }

    public static HashSet<int> ExpandSelection(ParsedFilePatch file, int hunkIndex, int bodyIndex)
    {
        var selected = new HashSet<int> { bodyIndex };
        var hunks = SplitHunks(file.HunkLines);
        if (hunkIndex < 0 || hunkIndex >= hunks.Count)
            return selected;

        var hunk = hunks[hunkIndex];
        var entries = new List<(int Index, char Kind)>();
        var index = -1;
        for (var i = 1; i < hunk.Count; i++)
        {
            var raw = hunk[i];
            if (raw.Length > 0 && raw[0] == '\\')
                continue;
            index++;
            var kind = raw.Length > 0 ? raw[0] : ' ';
            entries.Add((index, kind));
        }

        var target = entries.FindIndex(e => e.Index == bodyIndex);
        if (target < 0)
            return selected;

        var kind0 = entries[target].Kind;
        if (kind0 != '-' && kind0 != '+')
            return selected;

        var start = target;
        while (start > 0 && entries[start - 1].Kind is '-' or '+')
            start--;
        var end = target;
        while (end + 1 < entries.Count && entries[end + 1].Kind is '-' or '+')
            end++;

        var block = entries.GetRange(start, end - start + 1);
        if (block.Count(e => e.Kind == '-') == 1 && block.Count(e => e.Kind == '+') == 1)
        {
            foreach (var entry in block)
                selected.Add(entry.Index);
        }

        return selected;
    }

    private static List<List<string>> SplitHunks(List<string> hunkLines)
    {
        var hunks = new List<List<string>>();
        List<string>? current = null;
        foreach (var line in hunkLines)
        {
            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                current = new List<string> { line };
                hunks.Add(current);
            }
            else if (current != null)
            {
                current.Add(line);
            }
        }
        return hunks;
    }

    private static string Compose(List<string> headerLines, List<string> hunkLines)
    {
        var sb = new StringBuilder();
        foreach (var line in headerLines)
            sb.Append(line).Append('\n');
        foreach (var line in hunkLines)
            sb.Append(line).Append('\n');
        return sb.ToString();
    }
}
