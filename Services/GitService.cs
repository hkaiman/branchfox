using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;
using BranchFox.Models;
using LibGit2Sharp;

namespace BranchFox.Services;

public sealed class GitService : IDisposable
{
    private Repository? _repo;
    private static readonly Dictionary<string, Brush> BrushCache = new();

    public string? RepoPath { get; private set; }
    public bool IsOpen => _repo != null;

    public void Open(string path)
    {
        var discovered = Repository.Discover(path);
        if (string.IsNullOrWhiteSpace(discovered))
            throw new InvalidOperationException("That folder is not inside a Git repository.");

        var repo = new Repository(discovered);
        _repo?.Dispose();
        _repo = repo;
        RepoPath = repo.Info.WorkingDirectory?.TrimEnd('\\', '/') ?? repo.Info.Path;
    }

    private Repository RequireRepo() => _repo ?? throw new InvalidOperationException("No repository is open.");

    public void RefreshRepository()
    {
        var path = RepoPath;
        if (string.IsNullOrEmpty(path))
            return;
        _repo?.Dispose();
        _repo = null;
        Open(path);
    }

    public List<RemoteInfo> GetRemotes()
    {
        var repo = RequireRepo();
        return repo.Network.Remotes
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => new RemoteInfo { Name = r.Name, Url = r.Url })
            .ToList();
    }

    public List<RemoteBranchInfo> GetRemoteBranches()
    {
        var repo = RequireRepo();
        var remotes = repo.Network.Remotes.ToList();
        var result = new List<RemoteBranchInfo>();

        foreach (var branch in repo.Branches.Where(b => b.IsRemote))
        {
            if (branch.FriendlyName.EndsWith("/HEAD", StringComparison.Ordinal))
                continue;

            var remote = remotes.FirstOrDefault(r =>
                branch.FriendlyName.StartsWith(r.Name + "/", StringComparison.Ordinal));
            var shortName = remote != null ? branch.FriendlyName[(remote.Name.Length + 1)..] : branch.FriendlyName;

            result.Add(new RemoteBranchInfo
            {
                FriendlyName = branch.FriendlyName,
                RemoteName = remote?.Name ?? "",
                ShortName = shortName,
                TipSha = branch.Tip?.Sha ?? "",
            });
        }

        return result
            .OrderBy(b => b.RemoteName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(b => b.ShortName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public SyncStatus GetSyncStatus()
    {
        var repo = RequireRepo();
        var head = repo.Head;
        if (repo.Info.IsHeadUnborn || head.Tip == null || !head.IsTracking)
            return new SyncStatus();

        try
        {
            var details = head.TrackingDetails;
            return new SyncStatus
            {
                HasUpstream = true,
                Ahead = details.AheadBy ?? 0,
                Behind = details.BehindBy ?? 0,
            };
        }
        catch
        {
            return new SyncStatus();
        }
    }

    public PushInfo GetPushInfo()
    {
        var repo = RequireRepo();
        if (repo.Info.IsHeadUnborn || repo.Head.Tip == null)
            throw new InvalidOperationException("Nothing to push yet: there are no commits on this branch.");
        if (repo.Info.IsHeadDetached)
            throw new InvalidOperationException("Detached HEAD: checkout a branch before pushing.");

        var head = repo.Head;
        if (head.IsTracking)
            return new PushInfo { Branch = head.FriendlyName, Remote = null, SetUpstream = false };

        var remote = repo.Network.Remotes["origin"]?.Name
            ?? repo.Network.Remotes.FirstOrDefault()?.Name
            ?? throw new InvalidOperationException("No remote configured. Add a remote first.");

        return new PushInfo { Branch = head.FriendlyName, Remote = remote, SetUpstream = true };
    }

    public bool AddOrUpdateRemote(string name, string url)
    {
        var repo = RequireRepo();
        name = name.Trim();
        url = url.Trim();
        if (name.Length == 0)
            throw new InvalidOperationException("Remote name is required.");
        if (url.Length == 0)
            throw new InvalidOperationException("Remote URL is required.");

        var existing = repo.Network.Remotes[name];
        if (existing == null)
        {
            repo.Network.Remotes.Add(name, url);
            return true;
        }

        if (!string.Equals(existing.Url, url, StringComparison.Ordinal))
            repo.Network.Remotes.Update(name, updater => updater.Url = url);

        return false;
    }

    public void CheckoutRemoteBranch(RemoteBranchInfo info)
    {
        var repo = RequireRepo();
        var local = repo.Branches[info.ShortName];
        if (local == null)
        {
            var remoteBranch = repo.Branches[info.FriendlyName];
            if (remoteBranch == null || !remoteBranch.IsRemote)
                throw new InvalidOperationException($"Remote branch '{info.FriendlyName}' was not found.");

            local = repo.CreateBranch(info.ShortName, remoteBranch.Tip);
            repo.Branches.Update(local, b => b.TrackedBranch = remoteBranch.CanonicalName);
        }

        if (!local.IsCurrentRepositoryHead)
            Commands.Checkout(repo, local);
    }

    public List<BranchInfo> GetBranches()
    {
        var repo = RequireRepo();
        return repo.Branches
            .Where(b => !b.IsRemote)
            .OrderByDescending(b => b.IsCurrentRepositoryHead)
            .ThenBy(b => b.FriendlyName, StringComparer.OrdinalIgnoreCase)
            .Select(b =>
            {
                var ahead = 0;
                var behind = 0;
                if (b.IsTracking)
                {
                    try
                    {
                        var details = b.TrackingDetails;
                        ahead = details.AheadBy ?? 0;
                        behind = details.BehindBy ?? 0;
                    }
                    catch
                    {
                    }
                }
                return new BranchInfo
                {
                    Name = b.FriendlyName,
                    IsCurrent = b.IsCurrentRepositoryHead,
                    IsTracking = b.IsTracking,
                    TipSha = b.Tip?.Sha,
                    Ahead = ahead,
                    Behind = behind,
                };
            })
            .ToList();
    }

    public List<CommitNode> GetCommits(int max = 400)
    {
        var repo = RequireRepo();
        if (repo.Info.IsHeadUnborn && !repo.Refs.Any())
            return new List<CommitNode>();

        var commits = repo.Commits.QueryBy(new CommitFilter
        {
            IncludeReachableFrom = repo.Refs,
            SortBy = CommitSortStrategies.Topological | CommitSortStrategies.Time,
        }).Take(max).ToList();

        var refLabels = BuildRefLabels(repo);
        var active = new List<string?>();
        var result = new List<CommitNode>(commits.Count);

        foreach (var c in commits)
        {
            var before = Enumerable.Range(0, active.Count).Where(i => active[i] != null).ToArray();

            var lane = active.IndexOf(c.Sha);
            if (lane < 0)
            {
                lane = active.IndexOf(null);
                if (lane < 0)
                {
                    active.Add(null);
                    lane = active.Count - 1;
                }
            }
            active[lane] = null;

            var parentShas = c.Parents.Select(p => p.Sha).ToArray();
            var parentLanes = new List<int>();
            for (var pi = 0; pi < parentShas.Length; pi++)
            {
                var parentSha = parentShas[pi];
                var existing = active.IndexOf(parentSha);
                if (existing >= 0)
                {
                    parentLanes.Add(existing);
                }
                else if (pi == 0 && active[lane] == null)
                {
                    active[lane] = parentSha;
                    parentLanes.Add(lane);
                }
                else
                {
                    var free = active.IndexOf(null);
                    if (free < 0)
                    {
                        active.Add(parentSha);
                        free = active.Count - 1;
                    }
                    else
                    {
                        active[free] = parentSha;
                    }
                    parentLanes.Add(free);
                }
            }

            while (active.Count > 0 && active[^1] == null)
                active.RemoveAt(active.Count - 1);

            var after = Enumerable.Range(0, active.Count).Where(i => active[i] != null).ToArray();

            refLabels.TryGetValue(c.Sha, out var labels);

            result.Add(new CommitNode
            {
                Sha = c.Sha,
                Summary = c.MessageShort,
                AuthorName = c.Author.Name,
                When = c.Author.When,
                RefsText = labels is { Count: > 0 } ? string.Join(" · ", labels) + "  " : "",
                Lane = lane,
                LanesBefore = before,
                LanesAfter = after,
                ParentLanes = parentLanes.Distinct().ToArray(),
            });
        }

        return result;
    }

    private static Dictionary<string, List<string>> BuildRefLabels(Repository repo)
    {
        var map = new Dictionary<string, List<string>>();

        void Add(string? sha, string label)
        {
            if (string.IsNullOrEmpty(sha)) return;
            if (!map.TryGetValue(sha, out var list))
                map[sha] = list = new List<string>();
            if (!list.Contains(label))
                list.Add(label);
        }

        var head = repo.Head;
        if (!repo.Info.IsHeadUnborn && head.Tip != null)
            Add(head.Tip.Sha, repo.Info.IsHeadDetached ? "HEAD (detached)" : "HEAD → " + head.FriendlyName);

        foreach (var r in repo.Refs)
        {
            string? label;
            var isLocalHead = false;
            if (r.CanonicalName.StartsWith("refs/heads/", StringComparison.Ordinal))
            {
                label = r.CanonicalName["refs/heads/".Length..];
                isLocalHead = true;
            }
            else if (r.CanonicalName.StartsWith("refs/remotes/", StringComparison.Ordinal))
            {
                label = r.CanonicalName["refs/remotes/".Length..];
            }
            else if (r.CanonicalName.StartsWith("refs/tags/", StringComparison.Ordinal))
            {
                label = r.CanonicalName["refs/tags/".Length..];
            }
            else
            {
                continue;
            }

            if (label.EndsWith("/HEAD", StringComparison.Ordinal))
                continue;
            if (isLocalHead && !repo.Info.IsHeadDetached && string.Equals(label, head.FriendlyName, StringComparison.Ordinal))
                continue;

            Commit? commit = null;
            try
            {
                var obj = repo.Lookup(r.TargetIdentifier);
                commit = obj as Commit ?? obj?.Peel<Commit>();
            }
            catch
            {
            }

            if (commit != null)
                Add(commit.Sha, label);
        }

        return map;
    }

    private static RepositoryStatus RetrieveStatus(Repository repo) =>
        repo.RetrieveStatus(new StatusOptions
        {
            IncludeUntracked = true,
            RecurseUntrackedDirs = true,
            IncludeIgnored = false,
            DetectRenamesInIndex = true,
            DetectRenamesInWorkDir = true,
        });

    public List<FileChange> GetStagedChanges() => BuildChanges(RetrieveStatus(RequireRepo()), true);

    public List<FileChange> GetUnstagedChanges() => BuildChanges(RetrieveStatus(RequireRepo()), false);

    private static List<FileChange> BuildChanges(RepositoryStatus status, bool staged)
    {
        var result = new List<FileChange>();
        foreach (var e in status)
        {
            var s = e.State;
            string? letter = null;
            var name = "";

            if (staged)
            {
                if (s.HasFlag(FileStatus.NewInIndex)) { letter = "A"; name = "Added"; }
                else if (s.HasFlag(FileStatus.ModifiedInIndex)) { letter = "M"; name = "Modified"; }
                else if (s.HasFlag(FileStatus.DeletedFromIndex)) { letter = "D"; name = "Deleted"; }
                else if (s.HasFlag(FileStatus.RenamedInIndex)) { letter = "R"; name = "Renamed"; }
                else if (s.HasFlag(FileStatus.TypeChangeInIndex)) { letter = "T"; name = "Type changed"; }

                if (letter == null) continue;
                var (fg, bg) = PaletteFor(letter);

                result.Add(new FileChange
                {
                    Path = e.FilePath,
                    OldPath = e.HeadToIndexRenameDetails?.OldFilePath ?? "",
                    StatusLetter = letter,
                    StatusName = name,
                    IsStaged = true,
                    StatusFg = fg,
                    StatusBg = bg,
                });
            }
            else
            {
                if (s.HasFlag(FileStatus.Conflicted)) { letter = "U"; name = "Conflict"; }
                else if (s.HasFlag(FileStatus.NewInWorkdir)) { letter = "?"; name = "Untracked"; }
                else if (s.HasFlag(FileStatus.ModifiedInWorkdir)) { letter = "M"; name = "Modified"; }
                else if (s.HasFlag(FileStatus.DeletedFromWorkdir)) { letter = "D"; name = "Deleted"; }
                else if (s.HasFlag(FileStatus.RenamedInWorkdir)) { letter = "R"; name = "Renamed"; }
                else if (s.HasFlag(FileStatus.TypeChangeInWorkdir)) { letter = "T"; name = "Type changed"; }

                if (letter == null) continue;
                var (fg, bg) = PaletteFor(letter);

                result.Add(new FileChange
                {
                    Path = e.FilePath,
                    OldPath = e.IndexToWorkDirRenameDetails?.OldFilePath ?? "",
                    StatusLetter = letter,
                    StatusName = name,
                    IsStaged = false,
                    IsUntracked = letter == "?",
                    StatusFg = fg,
                    StatusBg = bg,
                });
            }
        }

        return result.OrderBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static Brush CachedBrush(string hex)
    {
        if (BrushCache.TryGetValue(hex, out var cached))
            return cached;

        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        BrushCache[hex] = brush;
        return brush;
    }

    private static (Brush Fg, Brush Bg) PaletteFor(string letter) => letter switch
    {
        "A" => (CachedBrush("#3FB950"), CachedBrush("#12301F")),
        "M" => (CachedBrush("#D29922"), CachedBrush("#34280F")),
        "D" => (CachedBrush("#F85149"), CachedBrush("#3A1618")),
        "R" => (CachedBrush("#BC8CFF"), CachedBrush("#291D3C")),
        "?" => (CachedBrush("#58A6FF"), CachedBrush("#152A47")),
        "U" => (CachedBrush("#F778BA"), CachedBrush("#3A1B2D")),
        _ => (CachedBrush("#8B949E"), CachedBrush("#202733")),
    };

    public void Stage(string path) => Commands.Stage(RequireRepo(), path);

    public void Unstage(string path) => Commands.Unstage(RequireRepo(), path);

    public void StageAll()
    {
        var repo = RequireRepo();
        foreach (var change in GetUnstagedChanges())
        {
            try { Commands.Stage(repo, change.Path); }
            catch { }
        }
    }

    public void UnstageAll()
    {
        var repo = RequireRepo();
        foreach (var change in GetStagedChanges())
        {
            try { Commands.Unstage(repo, change.Path); }
            catch { }
        }
    }

    private static Signature BuildSignature(Repository repo)
    {
        Signature? sig = null;
        try { sig = repo.Config.BuildSignature(DateTimeOffset.Now); }
        catch { }
        return sig ?? new Signature("BranchFox", "branchfox@localhost", DateTimeOffset.Now);
    }

    public void Commit(string message)
    {
        var repo = RequireRepo();
        if (string.IsNullOrWhiteSpace(message))
            throw new InvalidOperationException("Commit message is required.");

        if (repo.Info.CurrentOperation == CurrentOperation.Merge || SettingsStore.Current.SignCommits)
        {
            var args = new List<string> { "commit" };
            if (SettingsStore.Current.SignCommits)
                args.Add("-S");
            args.Add("-m");
            args.Add(message.Trim());
            GitRunner.RunAsync(args, RepoPath).GetAwaiter().GetResult();
            return;
        }

        var sig = BuildSignature(repo);
        repo.Commit(message.Trim(), sig, sig);
    }

    public RepoOperation GetOperationState()
    {
        var repo = RequireRepo();
        return repo.Info.CurrentOperation switch
        {
            CurrentOperation.Merge => RepoOperation.Merge,
            CurrentOperation.Rebase => RepoOperation.Rebase,
            CurrentOperation.RebaseMerge => RepoOperation.Rebase,
            CurrentOperation.RebaseInteractive => RepoOperation.Rebase,
            CurrentOperation.CherryPick => RepoOperation.CherryPick,
            CurrentOperation.CherryPickSequence => RepoOperation.CherryPick,
            CurrentOperation.Revert => RepoOperation.Revert,
            CurrentOperation.RevertSequence => RepoOperation.Revert,
            _ => RepoOperation.None,
        };
    }

    public void RenameBranch(string oldName, string newName)
    {
        var repo = RequireRepo();
        newName = newName.Trim();
        if (newName.Length == 0)
            throw new InvalidOperationException("Branch name is required.");
        var branch = repo.Branches[oldName]
            ?? throw new InvalidOperationException($"Branch '{oldName}' was not found.");
        if (!string.Equals(oldName, newName, StringComparison.Ordinal) && repo.Branches[newName] != null)
            throw new InvalidOperationException($"Branch '{newName}' already exists.");

        try
        {
            repo.Branches.Rename(branch, newName);
        }
        catch (LibGit2SharpException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
    }

    public bool IsBranchMergedIntoHead(string branchName)
    {
        var repo = RequireRepo();
        var branch = repo.Branches[branchName]
            ?? throw new InvalidOperationException($"Branch '{branchName}' was not found.");
        if (branch.Tip == null || repo.Head.Tip == null)
            return true;
        return repo.ObjectDatabase.FindMergeBase(repo.Head.Tip, branch.Tip)?.Sha == branch.Tip.Sha;
    }

    public void DeleteBranch(string name, bool force)
    {
        var repo = RequireRepo();
        var branch = repo.Branches[name]
            ?? throw new InvalidOperationException($"Branch '{name}' was not found.");
        if (branch.IsCurrentRepositoryHead)
            throw new InvalidOperationException("Cannot delete the checked-out branch.");

        if (force)
        {
            GitRunner.RunAsync(new[] { "branch", "-D", name }, RepoPath).GetAwaiter().GetResult();
            return;
        }

        try
        {
            repo.Branches.Remove(branch);
        }
        catch (LibGit2SharpException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
    }

    public void AmendCommit(string message)
    {
        var repo = RequireRepo();
        if (repo.Info.IsHeadUnborn || repo.Head.Tip == null)
            throw new InvalidOperationException("There is no commit to amend.");
        if (string.IsNullOrWhiteSpace(message))
            throw new InvalidOperationException("Commit message is required.");

        if (SettingsStore.Current.SignCommits)
        {
            GitRunner.RunAsync(new[] { "commit", "--amend", "-S", "-m", message.Trim() }, RepoPath).GetAwaiter().GetResult();
            return;
        }

        var sig = BuildSignature(repo);
        repo.Commit(message.Trim(), sig, sig, new CommitOptions { AmendPreviousCommit = true });
    }

    public HeadState GetHeadState()
    {
        var repo = RequireRepo();
        if (repo.Info.IsHeadUnborn || repo.Head.Tip == null)
            return new HeadState();

        var head = repo.Head.Tip;
        var pushed = false;
        foreach (var branch in repo.Branches.Where(b => b.IsRemote && b.Tip != null))
        {
            try
            {
                if (repo.ObjectDatabase.FindMergeBase(head, branch.Tip)?.Sha == head.Sha)
                {
                    pushed = true;
                    break;
                }
            }
            catch
            {
            }
        }

        var parent = head.Parents.FirstOrDefault();
        return new HeadState
        {
            HasHead = true,
            IsPushed = pushed,
            HasParent = parent != null,
            CanUndo = !pushed && parent != null,
            HeadMessage = head.Message ?? "",
            HeadShortSha = head.Sha.Length >= 7 ? head.Sha[..7] : head.Sha,
        };
    }

    public string UndoLastCommit()
    {
        var repo = RequireRepo();
        var state = GetHeadState();
        if (!state.HasHead || repo.Head.Tip == null)
            throw new InvalidOperationException("There is no commit to undo.");
        if (state.IsPushed)
            throw new InvalidOperationException("The latest commit is already on a remote branch, so it cannot be undone.");
        if (!state.HasParent)
            throw new InvalidOperationException("Cannot undo the initial commit.");

        var head = repo.Head.Tip;
        var message = head.Message ?? "";
        repo.Reset(ResetMode.Soft, head.Parents.First());
        return message;
    }

    public void DiscardChange(string path, bool isUntracked)
    {
        var repo = RequireRepo();
        if (isUntracked)
        {
            if (RepoPath != null)
            {
                var full = Path.Combine(RepoPath, path);
                if (File.Exists(full))
                    File.Delete(full);
            }
            return;
        }

        if (repo.Info.IsHeadUnborn)
            throw new InvalidOperationException("Cannot discard changes before the first commit.");

        GitRunner.RunAsync(new[] { "checkout", "--", path }, RepoPath).GetAwaiter().GetResult();
    }

    public List<StashInfo> GetStashes()
    {
        var repo = RequireRepo();
        var result = new List<StashInfo>();
        var index = 0;
        foreach (var stash in repo.Stashes)
        {
            var reference = string.IsNullOrEmpty(stash.FriendlyName) ? $"stash@{{{index}}}" : stash.FriendlyName;
            result.Add(new StashInfo { Ref = reference, Message = stash.Message ?? "" });
            index++;
        }
        return result;
    }

    public string GetStashDiff(string stashRef)
    {
        RequireRepo();
        var output = GitRunner.RunAsync(new[] { "stash", "show", "-p", "--include-untracked", stashRef }, RepoPath)
            .GetAwaiter()
            .GetResult();
        return string.IsNullOrWhiteSpace(output) ? "(no changes)" : output;
    }

    public List<TagInfo> GetTags()
    {
        var repo = RequireRepo();
        return repo.Tags
            .Select(t => new TagInfo
            {
                Name = t.FriendlyName,
                Sha = (t.PeeledTarget?.Sha ?? t.Target?.Sha) ?? "",
            })
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void CreateTag(string name, string? sha = null)
    {
        var repo = RequireRepo();
        name = name.Trim();
        if (name.Length == 0)
            throw new InvalidOperationException("Tag name is required.");
        if (repo.Tags[name] != null)
            throw new InvalidOperationException($"Tag '{name}' already exists.");

        Commit? target = null;
        if (!string.IsNullOrEmpty(sha))
            target = repo.Lookup<Commit>(sha);
        target ??= repo.Head.Tip;
        if (target == null)
            throw new InvalidOperationException("There is no commit to tag yet.");

        repo.Tags.Add(name, target);
    }

    public void DeleteTag(string name)
    {
        var repo = RequireRepo();
        if (repo.Tags[name] == null)
            throw new InvalidOperationException($"Tag '{name}' was not found.");
        repo.Tags.Remove(name);
    }

    public CommitDetails GetCommitDetails(string sha)
    {
        var repo = RequireRepo();
        var commit = repo.Lookup<Commit>(sha)
            ?? throw new InvalidOperationException("Commit not found.");

        return new CommitDetails
        {
            Sha = commit.Sha,
            ShortSha = commit.Sha.Length >= 7 ? commit.Sha[..7] : commit.Sha,
            FullMessage = (commit.Message ?? "").TrimEnd(),
            Summary = commit.MessageShort ?? "",
            AuthorName = commit.Author.Name,
            AuthorEmail = commit.Author.Email,
            AuthorWhenText = commit.Author.When.ToLocalTime().ToString("d MMM yyyy HH:mm"),
            CommitterName = commit.Committer.Name,
            CommitterEmail = commit.Committer.Email,
            CommitterWhenText = commit.Committer.When.ToLocalTime().ToString("d MMM yyyy HH:mm"),
            ParentShas = commit.Parents.Select(p => p.Sha).ToArray(),
        };
    }

    public void Checkout(string branchName)
    {
        var repo = RequireRepo();
        var branch = repo.Branches[branchName]
            ?? throw new InvalidOperationException($"Branch '{branchName}' was not found.");
        if (branch.IsCurrentRepositoryHead)
            return;
        Commands.Checkout(repo, branch);
    }

    public void CreateBranch(string name, bool checkout = true)
    {
        var repo = RequireRepo();
        name = name.Trim();
        if (name.Length == 0)
            throw new InvalidOperationException("Branch name is required.");
        if (repo.Branches[name] != null)
            throw new InvalidOperationException($"Branch '{name}' already exists.");
        var tip = repo.Head.Tip
            ?? throw new InvalidOperationException("Cannot create a branch before the first commit.");

        var branch = repo.CreateBranch(name, tip);
        if (checkout)
            Commands.Checkout(repo, branch);
    }

    public List<RebaseCommitInfo> GetCommitsForInteractiveRebase(string baseSha)
    {
        var repo = RequireRepo();
        var head = repo.Head.Tip ?? throw new InvalidOperationException("There are no commits to rebase.");
        var baseCommit = repo.Lookup<Commit>(baseSha) ?? throw new InvalidOperationException("Base commit was not found.");
        if (head.Sha == baseCommit.Sha)
            throw new InvalidOperationException("There are no commits after that commit.");

        var collected = new List<Commit>();
        Commit? current = head;
        while (current != null)
        {
            if (current.Sha == baseCommit.Sha)
                break;
            if (current.Parents.Count() > 1)
                throw new InvalidOperationException("Interactive rebase over merge commits is not supported yet. Pick a commit after the last merge.");
            collected.Add(current);
            current = current.Parents.FirstOrDefault();
        }

        if (current == null)
            throw new InvalidOperationException("The selected commit is not an ancestor of HEAD.");

        collected.Reverse();
        return collected.Select(c => new RebaseCommitInfo
        {
            Sha = c.Sha,
            Summary = c.MessageShort ?? "",
            FullMessage = (c.Message ?? "").TrimEnd(),
            AuthorName = c.Author.Name,
        }).ToList();
    }

    public void StartInteractiveRebase(string baseSha, IReadOnlyList<RebaseTodoItem> items)
    {
        var repo = RequireRepo();
        if (items.Count == 0)
            throw new InvalidOperationException("The rebase plan is empty.");
        if (GetStagedChanges().Count + GetUnstagedChanges().Count > 0)
            throw new InvalidOperationException("Commit or stash your changes before starting an interactive rebase.");

        var dir = Path.Combine(Path.GetTempPath(), $"branchfox-rebase-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var todoFile = Path.Combine(dir, "todo");
        var scriptFile = Path.Combine(dir, "sequence.sh");
        var todo = new StringBuilder();

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Action == "reword")
            {
                var messageFile = Path.Combine(dir, $"message-{i}.txt");
                var message = (item.NewMessage ?? item.Summary).Replace("\r\n", "\n").TrimEnd() + "\n";
                File.WriteAllText(messageFile, message, new UTF8Encoding(false));
                var messagePath = messageFile.Replace('\\', '/');
                todo.Append("pick ").Append(item.Sha).Append('\n');
                todo.Append("exec git commit --amend -F '").Append(messagePath).Append("'\n");
            }
            else
            {
                todo.Append(item.Action).Append(' ').Append(item.Sha).Append('\n');
            }
        }

        var started = false;
        try
        {
            File.WriteAllText(todoFile, todo.ToString(), new UTF8Encoding(false));
            var todoForShell = todoFile.Replace('\\', '/');
            File.WriteAllText(scriptFile, $"#!/bin/sh\ncp -f '{todoForShell}' \"$1\"\n", new UTF8Encoding(false));

            var env = new Dictionary<string, string>
            {
                ["GIT_SEQUENCE_EDITOR"] = scriptFile.Replace('\\', '/'),
            };
            started = true;
            GitRunner.RunAsync(new[] { "rebase", "-i", baseSha }, RepoPath, null, default, env).GetAwaiter().GetResult();
        }
        catch
        {
            var keep = started && (Directory.Exists(Path.Combine(repo.Info.Path, "rebase-merge")) ||
                                   Directory.Exists(Path.Combine(repo.Info.Path, "rebase-apply")));
            if (!keep)
                TryDeleteDirectory(dir);
            throw;
        }

        TryDeleteDirectory(dir);
        RefreshRepository();
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }

    public ConflictVersions GetConflictVersions(string path)
    {
        var repo = RequireRepo();
        var conflict = repo.Index.Conflicts.FirstOrDefault(c =>
            string.Equals(c.Ours?.Path, path, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c.Theirs?.Path, path, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c.Ancestor?.Path, path, StringComparison.OrdinalIgnoreCase));
        if (conflict == null)
            return new ConflictVersions { Path = path };

        string? Read(IndexEntry? entry)
        {
            if (entry == null)
                return null;
            try
            {
                var blob = repo.Lookup<Blob>(entry.Id);
                return blob?.GetContentText();
            }
            catch
            {
                return null;
            }
        }

        return new ConflictVersions
        {
            Path = path,
            Base = Read(conflict.Ancestor),
            Ours = Read(conflict.Ours),
            Theirs = Read(conflict.Theirs),
        };
    }

    public void WriteResolvedConflict(string path, string content)
    {
        var repo = RequireRepo();
        if (RepoPath == null)
            throw new InvalidOperationException("No repository is open.");
        var full = Path.Combine(RepoPath, path);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(full, content, new UTF8Encoding(false));
        Commands.Stage(repo, path);
        RefreshRepository();
    }

    public RemoteHostInfo? GetRemoteHostInfo()
    {
        var repo = RequireRepo();
        var remote = repo.Network.Remotes["origin"] ?? repo.Network.Remotes.FirstOrDefault();
        return remote == null ? null : PullRequestService.ParseRemoteHost(remote.Url);
    }

    public List<SubmoduleInfo> GetSubmodules()
    {
        RequireRepo();
        var output = GitRunner.RunAsync(new[] { "submodule", "status", "--recursive" }, RepoPath).GetAwaiter().GetResult();
        var urls = GetSubmoduleUrls();
        var result = new List<SubmoduleInfo>();

        foreach (var raw in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.TrimEnd();
            if (line.Length < 2)
                continue;

            var status = line[0];
            var rest = line[1..];
            var space = rest.IndexOf(' ');
            if (space <= 0)
                continue;

            var sha = rest[..space];
            var remainder = rest[(space + 1)..];
            var parenthesis = remainder.IndexOf(" (", StringComparison.Ordinal);
            var path = parenthesis >= 0 ? remainder[..parenthesis] : remainder;
            path = path.Trim();
            if (path.Length == 0)
                continue;

            var (statusText, code) = status switch
            {
                '-' => ("Not initialized", "-"),
                '+' => ("Different commit", "+"),
                'U' => ("Conflict", "U"),
                _ => ("In sync", " "),
            };
            urls.TryGetValue(path, out var url);

            result.Add(new SubmoduleInfo
            {
                Path = path,
                Sha = sha,
                StatusCode = code,
                StatusText = statusText,
                Url = url ?? "",
            });
        }

        return result;
    }

    private Dictionary<string, string> GetSubmoduleUrls()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var output = GitRunner.RunAsync(new[] { "config", "-f", ".gitmodules", "--get-regexp", "^submodule\\..*\\.(path|url)$" }, RepoPath)
                .GetAwaiter()
                .GetResult();
            var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var urls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.Trim();
                var firstSpace = line.IndexOf(' ');
                if (firstSpace <= 0)
                    continue;
                var key = line[..firstSpace];
                var value = line[(firstSpace + 1)..].Trim();

                if (key.StartsWith("submodule.", StringComparison.OrdinalIgnoreCase) && key.EndsWith(".path", StringComparison.OrdinalIgnoreCase))
                {
                    var name = key["submodule.".Length..^".path".Length];
                    paths[name] = value.TrimEnd('/');
                }
                else if (key.StartsWith("submodule.", StringComparison.OrdinalIgnoreCase) && key.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                {
                    var name = key["submodule.".Length..^".url".Length];
                    urls[name] = value;
                }
            }

            foreach (var pair in paths)
            {
                if (urls.TryGetValue(pair.Key, out var url))
                    map[pair.Value] = url;
            }
        }
        catch
        {
        }
        return map;
    }

    public void UpdateSubmodule(string? path)
    {
        RequireRepo();
        var args = path == null
            ? new[] { "submodule", "update", "--init", "--recursive" }
            : new[] { "submodule", "update", "--init", "--", path };
        GitRunner.RunAsync(args, RepoPath).GetAwaiter().GetResult();
        RefreshRepository();
    }

    public List<WorktreeInfo> GetWorktrees()
    {
        RequireRepo();
        var output = GitRunner.RunAsync(new[] { "worktree", "list", "--porcelain" }, RepoPath).GetAwaiter().GetResult();
        var result = new List<WorktreeInfo>();
        string? path = null;
        var head = "";
        var branch = "";
        var bare = false;
        var detached = false;

        void Flush()
        {
            if (path != null)
            {
                result.Add(new WorktreeInfo { Path = path, Head = head, Branch = branch, IsBare = bare, IsDetached = detached });
            }
            path = null;
            head = "";
            branch = "";
            bare = false;
            detached = false;
        }

        foreach (var raw in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("worktree ", StringComparison.Ordinal))
            {
                Flush();
                path = line["worktree ".Length..];
            }
            else if (line.StartsWith("HEAD ", StringComparison.Ordinal))
            {
                head = line["HEAD ".Length..];
            }
            else if (line.StartsWith("branch ", StringComparison.Ordinal))
            {
                var reference = line["branch ".Length..];
                branch = reference.StartsWith("refs/heads/", StringComparison.Ordinal) ? reference["refs/heads/".Length..] : reference;
            }
            else if (line == "bare")
            {
                bare = true;
            }
            else if (line == "detached")
            {
                detached = true;
            }
        }
        Flush();
        return result;
    }

    public void AddWorktree(string path, string branch, bool createNewBranch)
    {
        RequireRepo();
        path = path.Trim();
        branch = branch.Trim();
        if (path.Length == 0)
            throw new InvalidOperationException("Worktree folder path is required.");
        if (branch.Length == 0)
            throw new InvalidOperationException("Branch name is required.");

        var args = new List<string> { "worktree", "add" };
        if (createNewBranch)
        {
            args.Add("-b");
            args.Add(branch);
            args.Add(path);
        }
        else
        {
            args.Add(path);
            args.Add(branch);
        }
        GitRunner.RunAsync(args, RepoPath).GetAwaiter().GetResult();
    }

    public void RemoveWorktree(string path, bool force)
    {
        RequireRepo();
        var args = new List<string> { "worktree", "remove" };
        if (force)
            args.Add("--force");
        args.Add(path);
        GitRunner.RunAsync(args, RepoPath).GetAwaiter().GetResult();
    }

    public HashSet<string> GetCommitsTouchingPath(string path)
    {
        RequireRepo();
        var output = GitRunner.RunAsync(
                new[] { "log", "--format=%H", "-n", "5000", "--", path },
                RepoPath)
            .GetAwaiter()
            .GetResult();

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0)
                set.Add(trimmed);
        }
        return set;
    }

    public List<FileHistoryEntry> GetFileHistory(string path, int max = 200)
    {
        RequireRepo();
        var output = GitRunner.RunAsync(
                new[] { "log", $"-n{max}", "--format=%H%x1f%an%x1f%aI%x1f%s", "--", path },
                RepoPath)
            .GetAwaiter()
            .GetResult();

        var result = new List<FileHistoryEntry>();
        foreach (var raw in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = raw.Split('\u001f');
            if (parts.Length < 4)
                continue;

            var dateText = parts[2];
            if (DateTimeOffset.TryParse(parts[2], CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
                dateText = when.ToLocalTime().ToString("d MMM yyyy HH:mm");

            result.Add(new FileHistoryEntry
            {
                Sha = parts[0],
                AuthorName = parts[1],
                WhenText = dateText,
                Summary = parts[3],
            });
        }
        return result;
    }

    public string GetFileCommitDiff(string sha, string path)
    {
        RequireRepo();
        var output = GitRunner.RunAsync(
                new[] { "show", "--format=", "--no-color", "--patch", sha, "--", path },
                RepoPath)
            .GetAwaiter()
            .GetResult();
        return string.IsNullOrWhiteSpace(output) ? "(no changes for this path)" : output;
    }

    public List<BlameLine> GetBlame(string path)
    {
        var repo = RequireRepo();
        if (RepoPath == null)
            throw new InvalidOperationException("No repository is open.");

        var full = Path.Combine(RepoPath, path);
        if (!File.Exists(full))
            throw new InvalidOperationException("File does not exist in the working tree.");

        var textLines = File.ReadAllLines(full);
        var blame = repo.Blame(path, new BlameOptions());
        var result = new List<BlameLine>();

        foreach (var hunk in blame)
        {
            var commit = hunk.FinalCommit;
            var sha = commit.Sha.Length >= 7 ? commit.Sha[..7] : commit.Sha;
            var author = commit.Author.Name ?? "";
            if (author.Length > 14)
                author = author[..14];
            var when = commit.Author.When.ToLocalTime().ToString("d MMM yy");

            for (var i = 0; i < hunk.LineCount; i++)
            {
                var zeroBased = hunk.FinalStartLineNumber + i;
                var lineText = zeroBased >= 0 && zeroBased < textLines.Length ? textLines[zeroBased] : "";
                result.Add(new BlameLine { Text = $"{sha}  {author,-14}  {when}  {zeroBased + 1,4} │ {lineText}" });
            }
        }

        return result;
    }

    public (byte[]? Old, byte[]? New) GetImageVersions(string path, bool staged, bool untracked)
    {
        var repo = RequireRepo();
        byte[]? oldBytes = null;
        byte[]? newBytes = null;

        try
        {
            if (!untracked)
            {
                var oldTree = repo.Head.Tip?.Tree;
                if (oldTree?[path]?.Target is Blob oldBlob)
                    oldBytes = ReadBlob(oldBlob);
            }

            if (staged)
            {
                var entry = repo.Index[path];
                if (entry != null)
                {
                    var blob = repo.Lookup<Blob>(entry.Id);
                    if (blob != null)
                        newBytes = ReadBlob(blob);
                }
            }
            else if (RepoPath != null)
            {
                var full = Path.Combine(RepoPath, path);
                if (File.Exists(full))
                    newBytes = File.ReadAllBytes(full);
            }
        }
        catch
        {
        }

        return (oldBytes, newBytes);
    }

    private static byte[] ReadBlob(Blob blob)
    {
        using var stream = blob.GetContentStream();
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private string? GetPatchTextForFile(string path, bool staged)
    {
        var repo = RequireRepo();
        Patch patch;
        if (staged)
            patch = repo.Diff.Compare<Patch>(repo.Head.Tip?.Tree, DiffTargets.Index);
        else
            patch = repo.Diff.Compare<Patch>(new[] { path });

        var entry = patch.FirstOrDefault(e => e.Path == path || e.OldPath == path);
        return entry?.Patch;
    }

    private ParsedFilePatch SelectPatch(string path, bool staged)
    {
        var text = GetPatchTextForFile(path, staged)
            ?? throw new InvalidOperationException("No diff is available for this file.");
        return PatchBuilder.Parse(text).FirstOrDefault()
            ?? throw new InvalidOperationException("This file cannot be staged by hunk (binary or mode-only change).");
    }

    private void ApplyCachedPatch(string patchText, bool reverse)
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"branchfox-{Guid.NewGuid():N}.patch");
        try
        {
            File.WriteAllText(tmp, patchText, new UTF8Encoding(false));
            var args = new List<string> { "apply", "--cached", "--whitespace=nowarn" };
            if (reverse)
                args.Add("--reverse");
            args.Add(tmp);
            GitRunner.RunAsync(args, RepoPath).GetAwaiter().GetResult();
        }
        finally
        {
            try
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }
            catch
            {
            }
        }
    }

    public void StageHunk(string path, int hunkIndex)
    {
        var file = SelectPatch(path, staged: false);
        ApplyCachedPatch(PatchBuilder.BuildHunkPatch(file, hunkIndex), reverse: false);
        RefreshRepository();
    }

    public void UnstageHunk(string path, int hunkIndex)
    {
        var file = SelectPatch(path, staged: true);
        ApplyCachedPatch(PatchBuilder.BuildHunkPatch(file, hunkIndex), reverse: true);
        RefreshRepository();
    }

    public void StageLine(string path, int hunkIndex, int bodyIndex) =>
        StageLines(path, hunkIndex, new[] { bodyIndex });

    public void StageLines(string path, int hunkIndex, IEnumerable<int> bodyIndices)
    {
        var file = SelectPatch(path, staged: false);
        var selection = new HashSet<int>();
        foreach (var bodyIndex in bodyIndices)
            selection.UnionWith(PatchBuilder.ExpandSelection(file, hunkIndex, bodyIndex));
        ApplyCachedPatch(PatchBuilder.BuildLinePatch(file, hunkIndex, selection), reverse: false);
        RefreshRepository();
    }

    public void DiscardHunk(string path, int hunkIndex)
    {
        var file = SelectPatch(path, staged: false);
        var patchText = PatchBuilder.BuildHunkPatch(file, hunkIndex);
        var tmp = Path.Combine(Path.GetTempPath(), $"branchfox-{Guid.NewGuid():N}.patch");
        try
        {
            File.WriteAllText(tmp, patchText, new UTF8Encoding(false));
            GitRunner.RunAsync(new[] { "apply", "--reverse", "--whitespace=nowarn", tmp }, RepoPath).GetAwaiter().GetResult();
        }
        finally
        {
            try
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }
            catch
            {
            }
        }
        RefreshRepository();
    }

    public string GetCommitDiff(string sha)
    {
        var repo = RequireRepo();
        var commit = repo.Lookup<Commit>(sha)
            ?? throw new InvalidOperationException("Commit not found.");
        var parentTree = commit.Parents.FirstOrDefault()?.Tree;

        var patch = repo.Diff.Compare<Patch>(parentTree, commit.Tree);
        var sb = new StringBuilder();
        foreach (var entry in patch)
            sb.Append(entry.Patch);

        return sb.Length == 0 ? "(no changes)" : sb.ToString();
    }

    public string GetStagedDiff(string path)
    {
        var repo = RequireRepo();
        var oldTree = repo.Head.Tip?.Tree;
        var patch = repo.Diff.Compare<Patch>(oldTree, DiffTargets.Index);
        var entry = patch.FirstOrDefault(e => e.Path == path || e.OldPath == path);
        return entry?.Patch ?? "(no diff available)";
    }

    public string GetUnstagedDiff(string path, bool untracked)
    {
        var repo = RequireRepo();
        string? text = null;
        try
        {
            var patch = repo.Diff.Compare<Patch>(new[] { path });
            var entry = patch.FirstOrDefault(e => e.Path == path || e.OldPath == path);
            text = entry?.Patch;
        }
        catch
        {
        }

        if (!string.IsNullOrEmpty(text))
            return text;

        if (untracked && RepoPath != null)
        {
            var full = System.IO.Path.Combine(RepoPath, path);
            if (File.Exists(full))
            {
                var lines = File.ReadAllLines(full);
                var sb = new StringBuilder();
                sb.AppendLine($"diff --git a/{path} b/{path}");
                sb.AppendLine("new file mode 100644");
                sb.AppendLine("--- /dev/null");
                sb.AppendLine($"+++ b/{path}");
                sb.AppendLine($"@@ -0,0 +1,{lines.Length} @@");
                foreach (var line in lines.Take(2000))
                    sb.Append('+').AppendLine(line);
                return sb.ToString();
            }
        }

        return "(no diff available)";
    }

    public void Dispose()
    {
        _repo?.Dispose();
        _repo = null;
    }
}
