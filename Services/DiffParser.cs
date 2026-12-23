using BranchFox.Models;

namespace BranchFox.Services;

public static class DiffParser
{
    private const int MaxLines = 4000;

    public static List<DiffLine> Parse(string? text)
    {
        var list = new List<DiffLine>();
        if (string.IsNullOrWhiteSpace(text))
            return list;

        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var rawLines = normalized.Split('\n');

        for (var i = 0; i < rawLines.Length && list.Count < MaxLines; i++)
        {
            var raw = rawLines[i];
            if (i == rawLines.Length - 1 && raw.Length == 0)
                continue;

            var kind = "ctx";
            if (raw.StartsWith("diff --git", StringComparison.Ordinal) ||
                raw.StartsWith("index ", StringComparison.Ordinal) ||
                raw.StartsWith("--- ", StringComparison.Ordinal) ||
                raw.StartsWith("+++ ", StringComparison.Ordinal) ||
                raw.StartsWith("new file", StringComparison.Ordinal) ||
                raw.StartsWith("deleted file", StringComparison.Ordinal) ||
                raw.StartsWith("old mode", StringComparison.Ordinal) ||
                raw.StartsWith("new mode", StringComparison.Ordinal) ||
                raw.StartsWith("similarity ", StringComparison.Ordinal) ||
                raw.StartsWith("rename ", StringComparison.Ordinal) ||
                raw.StartsWith("Binary files", StringComparison.Ordinal) ||
                raw.StartsWith("\\", StringComparison.Ordinal))
            {
                kind = "meta";
            }
            else if (raw.StartsWith("@@", StringComparison.Ordinal))
            {
                kind = "hunk";
            }
            else if (raw.StartsWith("+", StringComparison.Ordinal))
            {
                kind = "add";
            }
            else if (raw.StartsWith("-", StringComparison.Ordinal))
            {
                kind = "remove";
            }

            list.Add(new DiffLine { Text = raw.Length == 0 ? " " : raw, Kind = kind });
        }

        if (list.Count >= MaxLines && rawLines.Length > MaxLines)
            list.Add(new DiffLine { Text = $"… diff truncated at {MaxLines} lines …", Kind = "meta" });

        return list;
    }
}
