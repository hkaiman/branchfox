using System.Windows.Media;

namespace BranchFox.Models;

public sealed class BranchInfo
{
    public string Name { get; init; } = "";
    public bool IsCurrent { get; init; }
    public string? TipSha { get; init; }
}

public sealed class CommitNode
{
    public string Sha { get; init; } = "";
    public string ShortSha => Sha.Length >= 7 ? Sha[..7] : Sha;
    public string Summary { get; init; } = "";
    public string AuthorName { get; init; } = "";
    public DateTimeOffset When { get; init; }
    public string WhenText => When.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string RefsText { get; init; } = "";

    public int Lane { get; init; }
    public int[] LanesBefore { get; init; } = Array.Empty<int>();
    public int[] LanesAfter { get; init; } = Array.Empty<int>();
    public int[] ParentLanes { get; init; } = Array.Empty<int>();
}

public sealed class FileChange
{
    public string Path { get; init; } = "";
    public string OldPath { get; init; } = "";
    public string DisplayPath => string.IsNullOrEmpty(OldPath) ? Path : $"{OldPath} → {Path}";
    public string StatusLetter { get; init; } = "M";
    public string StatusName { get; init; } = "Modified";
    public bool IsStaged { get; init; }
    public bool IsUntracked { get; init; }
    public Brush StatusBrush { get; init; } = Brushes.Gray;
}

public sealed class DiffLine
{
    public string Text { get; init; } = "";
    public string Kind { get; init; } = "ctx";
}
