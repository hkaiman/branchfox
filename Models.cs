using System.Windows.Media;

namespace BranchFox.Models;

public sealed class BranchInfo
{
    public string Name { get; init; } = "";
    public bool IsCurrent { get; init; }
    public bool IsTracking { get; init; }
    public string? TipSha { get; init; }
    public int Ahead { get; init; }
    public int Behind { get; init; }
    public string SyncText
    {
        get
        {
            var parts = new List<string>();
            if (Ahead > 0) parts.Add($"↑{Ahead}");
            if (Behind > 0) parts.Add($"↓{Behind}");
            return string.Join(" ", parts);
        }
    }
}

public sealed class BranchListItem
{
    public bool IsGroup { get; init; }
    public string GroupName { get; init; } = "";
    public int GroupCount { get; init; }
    public bool IsExpanded { get; init; }
    public bool HasCurrentChild { get; init; }
    public string Glyph => IsExpanded ? "▾" : "▸";
    public string CountText => $"({GroupCount})";
    public string Name { get; init; } = "";
    public string FullName { get; init; } = "";
    public bool IsChild { get; init; }
    public BranchInfo? Branch { get; init; }
    public bool IsCurrent => Branch?.IsCurrent ?? false;
    public string SyncText => Branch?.SyncText ?? "";
}

public enum RepoOperation
{
    None,
    Merge,
    Rebase,
    CherryPick,
    Revert,
}

public sealed class CommitNode
{
    public string Sha { get; init; } = "";
    public string ShortSha => Sha.Length >= 7 ? Sha[..7] : Sha;
    public string Summary { get; init; } = "";
    public string AuthorName { get; init; } = "";
    public DateTimeOffset When { get; init; }
    public string WhenText => When.ToLocalTime().ToString("d MMM yyyy HH:mm");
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
    public Brush StatusFg { get; init; } = Brushes.Gray;
    public Brush StatusBg { get; init; } = Brushes.Transparent;
}

public sealed class DiffSegment
{
    public string Text { get; init; } = "";
    public bool Emphasis { get; init; }
}

public sealed class DiffLine
{
    public string Text { get; init; } = "";
    public string Kind { get; init; } = "ctx";
    public int HunkIndex { get; init; } = -1;
    public int BodyIndex { get; init; } = -1;
    public bool CanStageHunk { get; init; }
    public string HunkActionLabel { get; init; } = "";
    public int? OldLine { get; init; }
    public int? NewLine { get; init; }
    public List<DiffSegment> Segments { get; set; } = new();
    public string GutterText => OldLine.HasValue || NewLine.HasValue
        ? $"{(OldLine?.ToString() ?? ""),4} {(NewLine?.ToString() ?? ""),4}"
        : "";
}

public sealed class SplitRow
{
    public bool IsFull { get; init; }
    public string FullText { get; init; } = "";
    public string FullKind { get; init; } = "hunk";
    public string LeftText { get; init; } = "";
    public string RightText { get; init; } = "";
    public string LeftKind { get; init; } = "ctx";
    public string RightKind { get; init; } = "ctx";
    public string LeftLine { get; init; } = "";
    public string RightLine { get; init; } = "";
    public List<DiffSegment> LeftSegments { get; init; } = new();
    public List<DiffSegment> RightSegments { get; init; } = new();
}

public sealed class FileHistoryEntry
{
    public string Sha { get; init; } = "";
    public string ShortSha => Sha.Length >= 7 ? Sha[..7] : Sha;
    public string AuthorName { get; init; } = "";
    public string WhenText { get; init; } = "";
    public string Summary { get; init; } = "";
}

public sealed class BlameLine
{
    public string Text { get; init; } = "";
}

public sealed class RemoteInfo
{
    public string Name { get; init; } = "";
    public string Url { get; init; } = "";
}

public sealed class RemoteBranchInfo
{
    public string FriendlyName { get; init; } = "";
    public string RemoteName { get; init; } = "";
    public string ShortName { get; init; } = "";
    public string TipSha { get; init; } = "";
}

public sealed class SyncStatus
{
    public bool HasUpstream { get; init; }
    public int Ahead { get; init; }
    public int Behind { get; init; }
}

public sealed class PushInfo
{
    public string Branch { get; init; } = "";
    public string? Remote { get; init; }
    public bool SetUpstream { get; init; }
}

public sealed class HostingRepo
{
    public string Provider { get; init; } = "";
    public string Name { get; init; } = "";
    public string Slug { get; init; } = "";
    public string FullName { get; init; } = "";
    public string Description { get; init; } = "";
    public string CloneUrl { get; init; } = "";
    public string WebUrl { get; init; } = "";
    public bool IsPrivate { get; init; }
    public DateTimeOffset UpdatedOn { get; init; }
    public string VisibilityText => IsPrivate ? "Private" : "Public";
    public string UpdatedText => UpdatedOn == DateTimeOffset.MinValue ? "" : UpdatedOn.ToLocalTime().ToString("d MMM yyyy");
}

public sealed class WorktreeInfo
{
    public string Path { get; init; } = "";
    public string Head { get; init; } = "";
    public string Branch { get; init; } = "";
    public bool IsBare { get; init; }
    public bool IsDetached { get; init; }
    public string DisplayBranch => IsBare ? "(bare)" : IsDetached || Branch.Length == 0 ? "(detached)" : Branch;
}

public sealed class ConflictVersions
{
    public string Path { get; init; } = "";
    public string? Base { get; init; }
    public string? Ours { get; init; }
    public string? Theirs { get; init; }
}

public sealed class RebaseCommitInfo
{
    public string Sha { get; init; } = "";
    public string ShortSha => Sha.Length >= 7 ? Sha[..7] : Sha;
    public string Summary { get; init; } = "";
    public string FullMessage { get; init; } = "";
    public string AuthorName { get; init; } = "";
}

public sealed class RebaseTodoItem
{
    public string Action { get; init; } = "pick";
    public string Sha { get; init; } = "";
    public string Summary { get; init; } = "";
    public string? NewMessage { get; init; }
}

public sealed class SubmoduleInfo
{
    public string Path { get; init; } = "";
    public string Sha { get; init; } = "";
    public string ShortSha => Sha.Length >= 7 ? Sha[..7] : Sha;
    public string StatusCode { get; init; } = " ";
    public string StatusText { get; init; } = "In sync";
    public string Url { get; init; } = "";
}

public sealed class RemoteHostInfo
{
    public string Provider { get; init; } = "";
    public string Host { get; init; } = "";
    public string Owner { get; init; } = "";
    public string Repo { get; init; } = "";
    public string FullName => $"{Owner}/{Repo}";
    public string ProviderName => Provider switch
    {
        "github" => "GitHub",
        "gitlab" => "GitLab",
        _ => "Bitbucket Cloud",
    };
}

public sealed class PullRequestInfo
{
    public string Provider { get; init; } = "";
    public string Number { get; init; } = "";
    public string Title { get; init; } = "";
    public string Author { get; init; } = "";
    public string SourceBranch { get; init; } = "";
    public string TargetBranch { get; init; } = "";
    public DateTimeOffset UpdatedOn { get; init; }
    public string WebUrl { get; init; } = "";
    public bool IsDraft { get; init; }
    public string UpdatedText => UpdatedOn == DateTimeOffset.MinValue ? "" : UpdatedOn.ToLocalTime().ToString("d MMM yyyy");
    public string Subtitle => $"{Number} · {Author} · {SourceBranch} → {TargetBranch}";
}

public sealed class StashInfo
{
    public string Ref { get; init; } = "";
    public string Message { get; init; } = "";
    public string Display => $"{Ref}  {Message}";
}

public sealed class TagInfo
{
    public string Name { get; init; } = "";
    public string Sha { get; init; } = "";
    public string ShortSha => Sha.Length >= 7 ? Sha[..7] : Sha;
}

public sealed class HeadState
{
    public bool HasHead { get; init; }
    public bool IsPushed { get; init; }
    public bool CanUndo { get; init; }
    public bool HasParent { get; init; }
    public string HeadMessage { get; init; } = "";
    public string HeadShortSha { get; init; } = "";
}

public sealed class CommitDetails
{
    public string Sha { get; init; } = "";
    public string ShortSha { get; init; } = "";
    public string FullMessage { get; init; } = "";
    public string Summary { get; init; } = "";
    public string AuthorName { get; init; } = "";
    public string AuthorEmail { get; init; } = "";
    public string AuthorWhenText { get; init; } = "";
    public string CommitterName { get; init; } = "";
    public string CommitterEmail { get; init; } = "";
    public string CommitterWhenText { get; init; } = "";
    public string[] ParentShas { get; init; } = Array.Empty<string>();
}
