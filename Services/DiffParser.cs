using System.Text.RegularExpressions;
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
    private static readonly Regex HunkHeader = new(
        @"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@(.*)$",
        RegexOptions.Compiled);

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
        var oldLine = 0;
        var newLine = 0;

        for (var i = 0; i < rawLines.Length && list.Count < MaxLines; i++)
        {
            var raw = rawLines[i];
            if (i == rawLines.Length - 1 && raw.Length == 0)
                continue;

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
                list.Add(new DiffLine
                {
                    Text = raw.Length == 0 ? " " : raw,
                    Kind = "meta",
                    Segments = new List<DiffSegment> { new() { Text = raw } },
                });
                continue;
            }

            if (raw.StartsWith("@@", StringComparison.Ordinal))
            {
                hunkIndex++;
                bodyIndex = -1;
                inHunk = true;
                var label = BuildHunkLabel(raw);
                var match = HunkHeader.Match(raw);
                if (match.Success)
                {
                    oldLine = int.Parse(match.Groups[1].Value);
                    newLine = int.Parse(match.Groups[3].Value);
                }

                list.Add(new DiffLine
                {
                    Text = label,
                    Kind = "hunk",
                    HunkIndex = hunkIndex,
                    BodyIndex = -1,
                    CanStageHunk = mode != DiffActionMode.None,
                    HunkActionLabel = mode == DiffActionMode.UnstageStaged ? "Unstage hunk" : "Stage hunk",
                    Segments = new List<DiffSegment> { new() { Text = label } },
                });
                continue;
            }

            if (!inHunk)
            {
                list.Add(new DiffLine
                {
                    Text = raw.Length == 0 ? " " : raw,
                    Kind = "ctx",
                    Segments = new List<DiffSegment> { new() { Text = raw } },
                });
                continue;
            }

            bodyIndex++;
            var kind = raw.StartsWith("+", StringComparison.Ordinal) ? "add"
                : raw.StartsWith("-", StringComparison.Ordinal) ? "remove"
                : "ctx";

            int? lineOld = null;
            int? lineNew = null;
            if (kind == "ctx")
            {
                lineOld = oldLine++;
                lineNew = newLine++;
            }
            else if (kind == "add")
            {
                lineNew = newLine++;
            }
            else
            {
                lineOld = oldLine++;
            }

            list.Add(new DiffLine
            {
                Text = raw.Length == 0 ? " " : raw,
                Kind = kind,
                HunkIndex = hunkIndex,
                BodyIndex = bodyIndex,
                OldLine = lineOld,
                NewLine = lineNew,
                Segments = new List<DiffSegment> { new() { Text = raw.Length == 0 ? " " : raw } },
            });
        }

        AssignWordSegments(list);

        if (list.Count >= MaxLines && rawLines.Length > MaxLines)
        {
            var note = $"… diff truncated at {MaxLines} lines — use the CLI or another diff tool for the full patch …";
            list.Add(new DiffLine
            {
                Text = note,
                Kind = "meta",
                Segments = new List<DiffSegment> { new() { Text = note } },
            });
        }

        return list;
    }

    private static string BuildHunkLabel(string rawHeader)
    {
        var match = HunkHeader.Match(rawHeader);
        if (!match.Success)
            return rawHeader;

        var oldStart = int.Parse(match.Groups[1].Value);
        var oldCount = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 1;
        var newStart = int.Parse(match.Groups[3].Value);
        var newCount = match.Groups[4].Success ? int.Parse(match.Groups[4].Value) : 1;
        var context = match.Groups[5].Value.Trim();

        string range;
        if (newCount == 0 && oldCount > 0)
            range = oldCount == 1 ? $"Removed line {oldStart}" : $"Removed lines {oldStart}–{oldStart + oldCount - 1}";
        else if (newCount == 1)
            range = $"Line {newStart}";
        else if (newCount > 1)
            range = $"Lines {newStart}–{newStart + newCount - 1}";
        else if (oldCount > 0)
            range = oldCount == 1 ? $"Removed line {oldStart}" : $"Removed lines {oldStart}–{oldStart + oldCount - 1}";
        else
            range = "Changes";

        return context.Length > 0 ? $"{range}  ·  {context}" : range;
    }

    private static void AssignWordSegments(List<DiffLine> lines)
    {
        var i = 0;
        while (i < lines.Count)
        {
            if (lines[i].Kind is not ("remove" or "add"))
            {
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
            for (var k = 0; k < Math.Max(removed.Count, added.Count); k++)
            {
                var r = k < removed.Count ? removed[k] : null;
                var a = k < added.Count ? added[k] : null;
                if (r != null)
                    r.Segments = BuildSegments(r.Text, a?.Text);
                if (a != null)
                    a.Segments = BuildSegments(a.Text, r?.Text);
            }
        }
    }

    private static List<DiffSegment> BuildSegments(string raw, string? other)
    {
        if (other == null || raw.Length <= 1 || other.Length <= 1)
            return new List<DiffSegment> { new() { Text = raw } };

        var a = raw[1..];
        var b = other[1..];
        var prefix = 0;
        while (prefix < a.Length && prefix < b.Length && a[prefix] == b[prefix])
            prefix++;
        var suffix = 0;
        while (suffix < a.Length - prefix && suffix < b.Length - prefix &&
               a[a.Length - 1 - suffix] == b[b.Length - 1 - suffix])
            suffix++;

        if (prefix == 0 && suffix == 0)
            return new List<DiffSegment> { new() { Text = raw } };

        var segments = new List<DiffSegment>();
        segments.Add(new DiffSegment { Text = raw[..(1 + prefix)] });
        var middleLength = a.Length - prefix - suffix;
        if (middleLength > 0)
            segments.Add(new DiffSegment { Text = a.Substring(prefix, middleLength), Emphasis = true });
        if (suffix > 0)
            segments.Add(new DiffSegment { Text = a[(a.Length - suffix)..] });
        return segments;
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
                    LeftLine = line.OldLine?.ToString() ?? "",
                    RightLine = line.NewLine?.ToString() ?? "",
                    LeftSegments = line.Segments,
                    RightSegments = line.Segments,
                });
                i++;
                continue;
            }

            var removed = new List<DiffLine>();
            var added = new List<DiffLine>();
            while (i < lines.Count && lines[i].Kind == "remove")
            {
                removed.Add(lines[i]);
                i++;
            }
            while (i < lines.Count && lines[i].Kind == "add")
            {
                added.Add(lines[i]);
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
                var left = r < removed.Count ? removed[r] : null;
                var right = r < added.Count ? added[r] : null;
                rows.Add(new SplitRow
                {
                    LeftText = left?.Text ?? "",
                    RightText = right?.Text ?? "",
                    LeftKind = left != null ? "remove" : "empty",
                    RightKind = right != null ? "add" : "empty",
                    LeftLine = left?.OldLine?.ToString() ?? "",
                    RightLine = right?.NewLine?.ToString() ?? "",
                    LeftSegments = left?.Segments ?? new List<DiffSegment>(),
                    RightSegments = right?.Segments ?? new List<DiffSegment>(),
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
            if (lines[i].Kind is "hunk" or "meta" or "ctx")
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
                for (var k = 0; k < added.Count; k++)
                {
                    var text = " " + added[k].Text[1..];
                    result.Add(new DiffLine
                    {
                        Text = text,
                        Kind = "ctx",
                        HunkIndex = added[k].HunkIndex,
                        BodyIndex = added[k].BodyIndex,
                        OldLine = removed[k].OldLine ?? added[k].OldLine,
                        NewLine = added[k].NewLine ?? removed[k].NewLine,
                        Segments = new List<DiffSegment> { new() { Text = text } },
                    });
                }
            }
            else
            {
                result.AddRange(block);
            }
        }
        return result;
    }

    public static bool IsLfsPointerPatch(string? patch) =>
        patch != null && patch.Contains("git-lfs.github.com/spec/v1", StringComparison.Ordinal);

    private static string StripWhitespace(string value) =>
        new string(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
}
