using BranchFox.Models;

namespace BranchFox.Services;

public enum DiffActionMode
{
    None,
    StageUnstaged,
    UnstageStaged,
}

public static class DiffParser
{
    private const int MaxLines = 4000;

    public static List<DiffLine> Parse(string? text, DiffActionMode mode = DiffActionMode.None)
    {
        var list = new List<DiffLine>();
        if (string.IsNullOrWhiteSpace(text))
            return list;

        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var rawLines = normalized.Split('\n');

        var hunkIndex = -1;
        var bodyIndex = -1;
        var inHunk = false;

        for (var i = 0; i < rawLines.Length && list.Count < MaxLines; i++)
        {
            var raw = rawLines[i];
            if (i == rawLines.Length - 1 && raw.Length == 0)
                continue;

            var kind = "ctx";
            var hunkHeader = false;
            var meta = false;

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
                meta = true;
            }
            else if (raw.StartsWith("@@", StringComparison.Ordinal))
            {
                kind = "hunk";
                hunkHeader = true;
                hunkIndex++;
                bodyIndex = -1;
                inHunk = true;
            }
            else if (raw.StartsWith("+", StringComparison.Ordinal))
            {
                kind = "add";
            }
            else if (raw.StartsWith("-", StringComparison.Ordinal))
            {
                kind = "remove";
            }

            var line = new DiffLine
            {
                Text = raw.Length == 0 ? " " : raw,
                Kind = kind,
            };

            if (hunkHeader)
            {
                line = new DiffLine
                {
                    Text = line.Text,
                    Kind = kind,
                    HunkIndex = hunkIndex,
                    BodyIndex = -1,
                    CanStageHunk = mode != DiffActionMode.None,
                    HunkActionLabel = mode == DiffActionMode.UnstageStaged ? "Unstage hunk" : "Stage hunk",
                };
            }
            else if (!meta && inHunk)
            {
                bodyIndex++;
                line = new DiffLine
                {
                    Text = line.Text,
                    Kind = kind,
                    HunkIndex = hunkIndex,
                    BodyIndex = bodyIndex,
                };
            }

            list.Add(line);
        }

        if (list.Count >= MaxLines && rawLines.Length > MaxLines)
            list.Add(new DiffLine { Text = $"… diff truncated at {MaxLines} lines …", Kind = "meta" });

        return list;
    }

    public static List<SplitRow> ToSplitRows(IReadOnlyList<DiffLine> lines)
    {
        var rows = new List<SplitRow>(lines.Count);
        var i = 0;
        while (i < lines.Count)
        {
            var line = lines[i];
            if (line.Kind is "hunk" or "meta")
            {
                rows.Add(new SplitRow { IsFull = true, FullText = line.Text, FullKind = line.Kind });
                i++;
                continue;
            }

            if (line.Kind == "ctx")
            {
                rows.Add(new SplitRow
                {
                    LeftText = line.Text,
                    RightText = line.Text,
                    LeftKind = "ctx",
                    RightKind = "ctx",
                });
                i++;
                continue;
            }

            var removed = new List<string>();
            var added = new List<string>();
            while (i < lines.Count && lines[i].Kind == "remove")
            {
                removed.Add(lines[i].Text);
                i++;
            }
            while (i < lines.Count && lines[i].Kind == "add")
            {
                added.Add(lines[i].Text);
                i++;
            }

            if (removed.Count == 0 && added.Count == 0)
            {
                rows.Add(new SplitRow { IsFull = true, FullText = line.Text, FullKind = line.Kind });
                i++;
                continue;
            }

            var count = Math.Max(removed.Count, added.Count);
            for (var r = 0; r < count; r++)
            {
                var hasLeft = r < removed.Count;
                var hasRight = r < added.Count;
                rows.Add(new SplitRow
                {
                    LeftText = hasLeft ? removed[r] : "",
                    RightText = hasRight ? added[r] : "",
                    LeftKind = hasLeft ? "remove" : "empty",
                    RightKind = hasRight ? "add" : "empty",
                });
            }
        }
        return rows;
    }

    public static List<DiffLine> HideWhitespaceOnlyChanges(IReadOnlyList<DiffLine> lines)
    {
        var result = new List<DiffLine>(lines.Count);
        var i = 0;
        while (i < lines.Count)
        {
            if (lines[i].Kind is "hunk" or "meta")
            {
                result.Add(lines[i]);
                i++;
                continue;
            }

            if (lines[i].Kind == "ctx")
            {
                result.Add(lines[i]);
                i++;
                continue;
            }

            var block = new List<DiffLine>();
            while (i < lines.Count && lines[i].Kind is "remove" or "add")
            {
                block.Add(lines[i]);
                i++;
            }

            var removed = block.Where(l => l.Kind == "remove").ToList();
            var added = block.Where(l => l.Kind == "add").ToList();
            if (removed.Count > 0 && removed.Count == added.Count &&
                removed.Select(l => StripWhitespace(l.Text[1..])).SequenceEqual(added.Select(l => StripWhitespace(l.Text[1..]))))
            {
                result.AddRange(added.Select(l => new DiffLine { Text = l.Text, Kind = "ctx" }));
            }
            else
            {
                result.AddRange(block);
            }
        }
        return result;
    }

    private static string StripWhitespace(string value) =>
        new string(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
}
