using System.IO;
using System.Text.Json;
using BranchFox;
using BranchFox.Services;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        var tests = new (string Name, Action Run)[]
        {
            ("Stage / unstage / commit / diff", StageUnstageCommitDiff),
            ("Branches: checkout, rename, merge, delete", BranchesFlow),
            ("Merge conflict: resolve, stage, merge commit", MergeConflictFlow),
            ("Clone / push / fetch against a bare remote", ClonePushFetchFlow),
            ("Hunk and line staging", HunkAndLineStagingFlow),
            ("Diff parser: split rows + hide whitespace", DiffParserFlow),
            ("Diff labels, gutters, word diff, discard hunk", DiscardHunkAndWordDiffFlow),
            ("Bitbucket parse + error mapping", BitbucketFlow),
            ("Tags, stashes, commit details", TagsStashesFlow),
            ("Worktrees: add, list, remove", WorktreesFlow),
            ("Interactive rebase: reorder, fixup, drop", InteractiveRebaseFlow),
            ("Interactive rebase: reword commit message", InteractiveRebaseRewordFlow),
            ("Submodules: add, list, deinit, update", SubmodulesFlow),
            ("Pull requests: host detection + parsing", PullRequestFlow),
            ("Headless XAML: views and dialogs instantiate", HeadlessXamlFlow),
        };

        foreach (var test in tests)
        {
            try
            {
                test.Run();
                _passed++;
                Console.WriteLine($"PASS  {test.Name}");
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine($"FAIL  {test.Name}");
                Console.WriteLine("      " + ex.Message.Replace("\n", "\n      "));
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private static string NewScratchRepo(string name)
    {
        var root = Path.Combine(Path.GetTempPath(), "opencode", ($"bf-test-{name}-{Guid.NewGuid():N}")[..40]);
        Directory.CreateDirectory(root);
        GitRunner.RunAsync(new[] { "init", "-b", "main" }, root).GetAwaiter().GetResult();
        GitRunner.RunAsync(new[] { "config", "user.email", "test@example.com" }, root).GetAwaiter().GetResult();
        GitRunner.RunAsync(new[] { "config", "user.name", "BranchFox Test" }, root).GetAwaiter().GetResult();
        return root;
    }

    private static void Git(string dir, params string[] args) =>
        GitRunner.RunAsync(args, dir).GetAwaiter().GetResult();

    private static void StageUnstageCommitDiff()
    {
        var root = NewScratchRepo("basic");
        using var g = new GitService();
        g.Open(root);
        File.WriteAllText(Path.Combine(root, "a.txt"), "one\n");
        g.Stage("a.txt");
        Assert(g.GetStagedChanges().Count == 1, "file should be staged");
        g.Commit("first commit");
        Assert(g.GetCommits().Count == 1, "expected 1 commit");
        Assert(g.GetStagedChanges().Count == 0, "index should be clean");

        File.WriteAllText(Path.Combine(root, "a.txt"), "two\n");
        var unstaged = g.GetUnstagedChanges();
        Assert(unstaged.Count == 1 && unstaged[0].StatusLetter == "M", "expected modified unstaged file");
        var diff = g.GetUnstagedDiff("a.txt", false);
        Assert(diff.Contains("+two"), "diff should contain new line");
        g.Stage("a.txt");
        Assert(g.GetStagedDiff("a.txt").Contains("+two"), "staged diff should contain new line");
        g.Unstage("a.txt");
        Assert(g.GetStagedChanges().Count == 0, "file should be unstaged");
    }

    private static void BranchesFlow()
    {
        var root = NewScratchRepo("branches");
        using var g = new GitService();
        g.Open(root);
        File.WriteAllText(Path.Combine(root, "a.txt"), "one\n");
        g.Stage("a.txt");
        g.Commit("base");
        g.CreateBranch("feature");
        File.WriteAllText(Path.Combine(root, "b.txt"), "feature\n");
        g.Stage("b.txt");
        g.Commit("feature work");
        g.Checkout("main");
        Assert(g.GetBranches().Single(b => b.IsCurrent).Name == "main", "current branch should be main");
        g.RenameBranch("feature", "feature-2");
        Assert(g.GetBranches().Any(b => b.Name == "feature-2"), "renamed branch should exist");
        Assert(!g.IsBranchMergedIntoHead("feature-2"), "branch should not be merged yet");
        Git(root, "merge", "--no-edit", "feature-2");
        g.RefreshRepository();
        Assert(g.IsBranchMergedIntoHead("feature-2"), "branch should be merged");
        g.DeleteBranch("feature-2", force: false);
        Assert(g.GetBranches().All(b => b.Name != "feature-2"), "deleted branch should be gone");
    }

    private static void MergeConflictFlow()
    {
        var root = NewScratchRepo("conflict");
        using var g = new GitService();
        g.Open(root);
        File.WriteAllText(Path.Combine(root, "a.txt"), "base\n");
        g.Stage("a.txt");
        g.Commit("base");
        g.CreateBranch("feature");
        File.WriteAllText(Path.Combine(root, "a.txt"), "feature\n");
        g.Stage("a.txt");
        g.Commit("feature change");
        g.Checkout("main");
        File.WriteAllText(Path.Combine(root, "a.txt"), "main\n");
        g.Stage("a.txt");
        g.Commit("main change");

        var conflictRaised = false;
        try { Git(root, "merge", "--no-edit", "feature"); }
        catch (GitOperationException) { conflictRaised = true; }
        Assert(conflictRaised, "merge should conflict");
        g.RefreshRepository();
        Assert(g.GetOperationState() == BranchFox.Models.RepoOperation.Merge, "operation should be Merge");
        Assert(g.GetUnstagedChanges().Any(c => c.StatusLetter == "U"), "conflicted file should be U");

        var versions = g.GetConflictVersions("a.txt");
        Assert(versions.Ours?.Contains("main") == true, "ours version should contain main branch content");
        Assert(versions.Theirs?.Contains("feature") == true, "theirs version should contain feature branch content");
        g.WriteResolvedConflict("a.txt", "resolved\n");
        g.Commit("Merge feature");
        g.RefreshRepository();
        Assert(g.GetOperationState() == BranchFox.Models.RepoOperation.None, "operation should be complete");
        var head = g.GetCommitDetails(g.GetBranches().Single(b => b.IsCurrent).TipSha!);
        Assert(head.ParentShas.Length == 2, "merge commit should have 2 parents");
    }

    private static void ClonePushFetchFlow()
    {
        var remote = Path.Combine(Path.GetTempPath(), "opencode", $"bf-remote-{Guid.NewGuid():N}.git");
        Directory.CreateDirectory(remote);
        Git(remote, "init", "--bare", "-b", "main");

        var work = NewScratchRepo("push");
        using (var g = new GitService())
        {
            g.Open(work);
            File.WriteAllText(Path.Combine(work, "a.txt"), "content\n");
            g.Stage("a.txt");
            g.Commit("initial");
            g.AddOrUpdateRemote("origin", remote);
            var push = g.GetPushInfo();
            NetworkService.PushAsync(work, push.Remote, push.Branch, push.SetUpstream, null, default).GetAwaiter().GetResult();
            g.RefreshRepository();
            Assert(g.GetSyncStatus().HasUpstream, "branch should track origin/main");
            Assert(g.GetRemoteBranches().Any(b => b.FriendlyName == "origin/main"), "remote branch should be listed");
        }

        var clone = Path.Combine(Path.GetTempPath(), "opencode", ($"bf-clone-{Guid.NewGuid():N}")[..40]);
        NetworkService.CloneAsync(remote, clone, null, default).GetAwaiter().GetResult();
        using (var g = new GitService())
        {
            g.Open(clone);
            Assert(g.GetCommits().Count == 1, "clone should contain 1 commit");
            NetworkService.FetchAsync(clone, null, default).GetAwaiter().GetResult();
            g.RefreshRepository();
            Assert(g.GetRemoteBranches().Any(b => b.FriendlyName == "origin/main"), "fetch should keep remote branch");
        }
    }

    private static void HunkAndLineStagingFlow()
    {
        var root = NewScratchRepo("staging");
        using var g = new GitService();
        g.Open(root);
        var file = Path.Combine(root, "notes.txt");
        File.WriteAllText(file, "top\nline1\nline2\nline3\nline4\nbottom\n");
        g.Stage("notes.txt");
        g.Commit("add notes");

        File.WriteAllText(file, "TOP\nline1\nline2\nline3\nline4\nBOTTOM\n");
        g.StageHunk("notes.txt", 0);
        var staged = g.GetStagedDiff("notes.txt");
        Assert(staged.Contains("+TOP") && staged.Contains("+BOTTOM"), "both changes should be staged");
        Assert(!g.GetUnstagedDiff("notes.txt", false).Contains("+TOP"), "unstaged diff should no longer show TOP");
        g.UnstageHunk("notes.txt", 0);
        Assert(g.GetStagedChanges().Count == 0, "hunk should be unstaged");

        g.DiscardChange("notes.txt", false);
        File.WriteAllText(file, "top\nline1\nline2 changed\nline3\nadded line\nline4\nbottom\n");
        var parsed = DiffParser.Parse(g.GetUnstagedDiff("notes.txt", false), DiffActionMode.StageUnstaged);
        var added = parsed.First(l => l.Kind == "add" && l.Text == "+added line");
        g.StageLine("notes.txt", added.HunkIndex, added.BodyIndex);
        staged = g.GetStagedDiff("notes.txt");
        Assert(staged.Contains("+added line") && !staged.Contains("+line2 changed"), "only added line should be staged");

        parsed = DiffParser.Parse(g.GetUnstagedDiff("notes.txt", false), DiffActionMode.StageUnstaged);
        var replaced = parsed.First(l => l.Kind == "add" && l.Text == "+line2 changed");
        g.StageLine("notes.txt", replaced.HunkIndex, replaced.BodyIndex);
        staged = g.GetStagedDiff("notes.txt");
        Assert(staged.Contains("+line2 changed") && staged.Contains("-line2"), "replacement should stage both sides");
        Assert(g.GetUnstagedChanges().Count == 0, "working tree should now match index");
    }

    private static void DiffParserFlow()
    {
        var patch = "diff --git a/x b/x\n--- a/x\n+++ b/x\n@@ -1,2 +1,2 @@\n-a b\n+ab\n same\n";
        var lines = DiffParser.Parse(patch, DiffActionMode.StageUnstaged);
        var hunk = lines.First(l => l.Kind == "hunk");
        Assert(hunk.CanStageHunk && hunk.HunkActionLabel == "Stage hunk", "hunk header should be actionable");
        var hidden = DiffParser.HideWhitespaceOnlyChanges(lines);
        Assert(hidden.All(l => l.Kind != "remove" && l.Kind != "add"), "whitespace-only change should collapse to context");

        Assert(DiffParser.IsLfsPointerPatch("diff --git a/big.bin b/big.bin\n+version https://git-lfs.github.com/spec/v1\n+oid sha256:abc\n+size 123\n"), "LFS pointer patch should be detected");
        Assert(!DiffParser.IsLfsPointerPatch("diff --git a/x b/x\n+hello\n"), "normal patch should not be flagged as LFS");

        var split = DiffParser.ToSplitRows(DiffParser.Parse("diff --git a/x b/x\n@@ -1 +1 @@\n-old\n+new\n ctx\n"));
        var changeRow = split.First(r => !r.IsFull && r.LeftKind == "remove");
        Assert(changeRow.RightKind == "add" && changeRow.LeftText == "-old" && changeRow.RightText == "+new", "split row should pair removed/added lines");
    }

    private static void DiscardHunkAndWordDiffFlow()
    {
        var root = NewScratchRepo("discardhunk");
        using var g = new GitService();
        g.Open(root);
        var file = Path.Combine(root, "big.txt");
        var lines = Enumerable.Range(1, 20).Select(i => $"line{i}").ToList();
        File.WriteAllLines(file, lines);
        g.Stage("big.txt");
        g.Commit("base");

        lines[0] = "CHANGED1";
        lines[19] = "CHANGED20";
        File.WriteAllLines(file, lines);

        var patch = g.GetUnstagedDiff("big.txt", false);
        var parsed = DiffParser.Parse(patch, DiffActionMode.StageUnstaged);
        Assert(parsed.Count(l => l.Kind == "hunk") == 2, "expected two hunks");
        Assert(parsed.Where(l => l.Kind == "hunk").All(l => l.Text.StartsWith("Line", StringComparison.Ordinal)), "hunk labels should show ranges");
        Assert(parsed.Any(l => l.Kind == "remove" && l.OldLine == 1 && l.NewLine == null && l.GutterText.Contains(" 1")), "remove line should carry old line number");
        Assert(parsed.Any(l => l.Kind == "add" && l.NewLine == 1 && l.OldLine == null), "add line should carry new line number");

        g.DiscardHunk("big.txt", 0);
        var content = File.ReadAllLines(file);
        Assert(content[0] == "line1" && content[19] == "CHANGED20", "only the first hunk should be discarded");
        Assert(g.GetUnstagedChanges().Any(c => c.Path == "big.txt"), "second hunk should still be modified");

        var wordPatch = "diff --git a/x b/x\n--- a/x\n+++ b/x\n@@ -1 +1 @@\n-color = red\n+color = blue\n";
        var wordLines = DiffParser.Parse(wordPatch);
        var removed = wordLines.First(l => l.Kind == "remove");
        var added = wordLines.First(l => l.Kind == "add");
        Assert(removed.Segments.Any(s => s.Emphasis && s.Text.Contains("red")), "removed line should emphasize changed word");
        Assert(added.Segments.Any(s => s.Emphasis && s.Text.Contains("blue")), "added line should emphasize changed word");

        var split = DiffParser.ToSplitRows(DiffParser.Parse("diff --git a/x b/x\n@@ -3,2 +3,2 @@\n keep\n-old\n+new\n", DiffActionMode.StageUnstaged));
        var changeRow = split.Last(r => !r.IsFull && r.LeftKind == "remove");
        Assert(changeRow.LeftLine == "4" && changeRow.RightLine == "4", "split rows should show line numbers");
    }

    private static void BitbucketFlow()
    {
        var json = """
        {
          "name": "Demo",
          "slug": "demo",
          "full_name": "team/demo",
          "description": "demo repo",
          "is_private": true,
          "updated_on": "2026-12-20T10:15:00+00:00",
          "links": { "clone": [ { "name": "https", "href": "https://bitbucket.org/team/demo.git" } ] }
        }
        """;
        using var doc = JsonDocument.Parse(json);
        var repo = BitbucketService.ParseRepository(doc.RootElement, "team");
        Assert(repo.FullName == "team/demo" && repo.IsPrivate && repo.CloneUrl == "https://bitbucket.org/team/demo.git", "repo parse failed");

        Assert(BitbucketService.MapError(System.Net.HttpStatusCode.Unauthorized, "team").Contains("authentication", StringComparison.OrdinalIgnoreCase), "401 mapping");
        Assert(BitbucketService.MapError(System.Net.HttpStatusCode.Forbidden, "team").Contains("read:repository:bitbucket"), "403 mapping");
        Assert(BitbucketService.MapError(System.Net.HttpStatusCode.NotFound, "team").Contains("team"), "404 mapping");

        var caught = false;
        try { BitbucketService.ListRepositoriesAsync("team", " ", null, default).GetAwaiter().GetResult(); }
        catch (HostingException) { caught = true; }
        Assert(caught, "empty token should throw HostingException");

        var ghJson = """
        { "name": "demo", "full_name": "octo/demo", "description": "gh", "private": false, "updated_at": "2026-12-21T08:00:00Z",
          "clone_url": "https://github.com/octo/demo.git", "html_url": "https://github.com/octo/demo" }
        """;
        using (var ghDoc = JsonDocument.Parse(ghJson))
        {
            var gh = GitHubService.ParseRepository(ghDoc.RootElement);
            Assert(gh.Provider == "GitHub" && gh.FullName == "octo/demo" && !gh.IsPrivate && gh.CloneUrl.EndsWith("demo.git"), "GitHub parse failed");
        }

        var glJson = """
        { "name": "demo", "path": "demo", "path_with_namespace": "group/demo", "description": "gl", "visibility": "private",
          "last_activity_at": "2026-12-21T08:00:00Z", "http_url_to_repo": "https://gitlab.com/group/demo.git", "web_url": "https://gitlab.com/group/demo" }
        """;
        using (var glDoc = JsonDocument.Parse(glJson))
        {
            var gl = GitLabService.ParseRepository(glDoc.RootElement);
            Assert(gl.Provider == "GitLab" && gl.FullName == "group/demo" && gl.IsPrivate && gl.CloneUrl.Contains("gitlab.com/group/demo.git"), "GitLab parse failed");
        }
        Assert(GitHubService.MapError(System.Net.HttpStatusCode.Unauthorized).Contains("authentication", StringComparison.OrdinalIgnoreCase), "GitHub 401 mapping");
        Assert(GitLabService.MapError(System.Net.HttpStatusCode.Forbidden).Contains("scope", StringComparison.OrdinalIgnoreCase), "GitLab 403 mapping");
    }

    private static void TagsStashesFlow()
    {
        var root = NewScratchRepo("tags");
        using var g = new GitService();
        g.Open(root);
        File.WriteAllText(Path.Combine(root, "a.txt"), "one\n");
        g.Stage("a.txt");
        g.Commit("base");
        var headSha = g.GetBranches().Single(b => b.IsCurrent).TipSha!;
        g.CreateTag("v1", headSha);
        Assert(g.GetTags().Any(t => t.Name == "v1"), "tag should exist");
        g.DeleteTag("v1");
        Assert(g.GetTags().Count == 0, "tag should be deleted");

        File.WriteAllText(Path.Combine(root, "a.txt"), "stashed\n");
        Git(root, "stash", "push", "-u");
        g.RefreshRepository();
        var stashes = g.GetStashes();
        Assert(stashes.Count == 1 && stashes[0].Ref == "stash@{0}", "stash should be listed");
        Assert(g.GetStashDiff(stashes[0].Ref).Contains("+stashed"), "stash diff should show changes");
        Git(root, "stash", "apply", stashes[0].Ref);
        g.RefreshRepository();
        Assert(g.GetUnstagedChanges().Any(c => c.Path == "a.txt"), "stash apply should restore changes");
    }

    private static void WorktreesFlow()
    {
        var root = NewScratchRepo("worktrees");
        using var g = new GitService();
        g.Open(root);
        File.WriteAllText(Path.Combine(root, "a.txt"), "one\n");
        g.Stage("a.txt");
        g.Commit("base");

        var mainWorktree = Path.Combine(Path.GetTempPath(), "opencode", ($"bf-wt-{Guid.NewGuid():N}")[..36]);
        g.AddWorktree(mainWorktree, "wt-work", createNewBranch: true);
        var worktrees = g.GetWorktrees();
        Assert(worktrees.Count == 2, "expected main + added worktree");
        Assert(worktrees.Any(w => w.Branch == "wt-work" && string.Equals(Path.GetFullPath(w.Path), Path.GetFullPath(mainWorktree), StringComparison.OrdinalIgnoreCase)), $"added worktree should be listed (got: {string.Join(" | ", worktrees.Select(w => w.Path))})");

        g.RemoveWorktree(mainWorktree, force: false);
        Assert(g.GetWorktrees().Count == 1, "worktree should be removed");
    }

    private static void InteractiveRebaseFlow()
    {
        var root = NewScratchRepo("rebase");
        using var g = new GitService();
        g.Open(root);

        File.WriteAllText(Path.Combine(root, "a.txt"), "a\n");
        g.Stage("a.txt");
        g.Commit("A");
        var shaA = g.GetBranches().Single(b => b.IsCurrent).TipSha!;

        File.WriteAllText(Path.Combine(root, "b.txt"), "b\n");
        g.Stage("b.txt");
        g.Commit("B");

        File.WriteAllText(Path.Combine(root, "c.txt"), "c\n");
        g.Stage("c.txt");
        g.Commit("C");

        File.WriteAllText(Path.Combine(root, "d.txt"), "d\n");
        g.Stage("d.txt");
        g.Commit("D");

        var range = g.GetCommitsForInteractiveRebase(shaA);
        Assert(range.Count == 3 && range[0].Summary == "B" && range[1].Summary == "C" && range[2].Summary == "D", "range should be oldest-first B,C,D");

        var plan = new List<BranchFox.Models.RebaseTodoItem>
        {
            new() { Action = "pick", Sha = range[2].Sha, Summary = "D" },
            new() { Action = "fixup", Sha = range[0].Sha, Summary = "B" },
            new() { Action = "drop", Sha = range[1].Sha, Summary = "C" },
        };
        g.StartInteractiveRebase(shaA, plan);

        var log = g.GetCommits();
        Assert(log.Count == 2, $"expected 2 commits after rebase, got {log.Count}");
        Assert(log[0].Summary == "D", $"expected D on top, got {log[0].Summary}");
        Assert(File.Exists(Path.Combine(root, "b.txt")) && File.Exists(Path.Combine(root, "d.txt")), "B and D changes should be kept");
        Assert(!File.Exists(Path.Combine(root, "c.txt")), "C should be dropped");
        Assert(g.GetOperationState() == BranchFox.Models.RepoOperation.None, "rebase should be complete");
    }

    private static void InteractiveRebaseRewordFlow()
    {
        var root = NewScratchRepo("reword");
        using var g = new GitService();
        g.Open(root);
        File.WriteAllText(Path.Combine(root, "a.txt"), "a\n");
        g.Stage("a.txt");
        g.Commit("A");
        var shaA = g.GetBranches().Single(b => b.IsCurrent).TipSha!;

        File.WriteAllText(Path.Combine(root, "b.txt"), "b\n");
        g.Stage("b.txt");
        g.Commit("B old message");

        File.WriteAllText(Path.Combine(root, "c.txt"), "c\n");
        g.Stage("c.txt");
        g.Commit("C");

        var range = g.GetCommitsForInteractiveRebase(shaA);
        Assert(range.Count == 2 && range[0].Summary == "B old message" && range[0].FullMessage.Contains("B old message"), "range should contain B then C with full message");

        var plan = new List<BranchFox.Models.RebaseTodoItem>
        {
            new() { Action = "reword", Sha = range[0].Sha, Summary = "B old message", NewMessage = "B reworded\n\nbody line" },
            new() { Action = "pick", Sha = range[1].Sha, Summary = "C" },
        };
        g.StartInteractiveRebase(shaA, plan);

        var log = g.GetCommits();
        Assert(log.Count == 3, "commit count should remain 3");
        Assert(log[1].Summary == "B reworded", $"reworded summary expected, got '{log[1].Summary}'");
        var details = g.GetCommitDetails(log[1].Sha);
        Assert(details.FullMessage.Contains("B reworded") && details.FullMessage.Contains("body line"), "reworded body should be stored");
    }

    private static void SubmodulesFlow()
    {
        var child = NewScratchRepo("subchild");
        File.WriteAllText(Path.Combine(child, "lib.txt"), "lib\n");
        Git(child, "add", ".");
        Git(child, "commit", "-m", "child base");

        var root = NewScratchRepo("parent");
        using var g = new GitService();
        g.Open(root);
        File.WriteAllText(Path.Combine(root, "a.txt"), "a\n");
        g.Stage("a.txt");
        g.Commit("base");
        Git(root, "config", "protocol.file.allow", "always");
        Git(root, "-c", "protocol.file.allow=always", "submodule", "add", child.Replace('\\', '/'), "libs/child");
        Git(root, "commit", "-m", "add submodule");
        g.RefreshRepository();

        var modules = g.GetSubmodules();
        Assert(modules.Count == 1, $"expected 1 submodule, got {modules.Count}");
        Assert(modules[0].Path == "libs/child" && modules[0].StatusCode == " " && modules[0].StatusText == "In sync", "submodule should be in sync");
        Assert(modules[0].Url.Length > 0, "submodule URL should be parsed from .gitmodules");

        Git(root, "submodule", "deinit", "-f", "--", "libs/child");
        g.RefreshRepository();
        modules = g.GetSubmodules();
        Assert(modules.Count == 1 && modules[0].StatusCode == "-" && modules[0].StatusText == "Not initialized", "submodule should be uninitialized after deinit");

        g.UpdateSubmodule("libs/child");
        modules = g.GetSubmodules();
        Assert(modules.Count == 1 && modules[0].StatusCode == " ", "submodule should be initialized again after update");
    }

    private static void PullRequestFlow()
    {
        var gh = PullRequestService.ParseRemoteHost("https://github.com/octo/demo.git");
        Assert(gh != null && gh.Provider == "github" && gh.Owner == "octo" && gh.Repo == "demo" && gh.FullName == "octo/demo", "github https parse");
        var ghSsh = PullRequestService.ParseRemoteHost("git@github.com:octo/demo.git");
        Assert(ghSsh?.Provider == "github" && ghSsh.Owner == "octo" && ghSsh.Repo == "demo", "github ssh parse");
        var gl = PullRequestService.ParseRemoteHost("https://gitlab.com/group/sub/demo.git");
        Assert(gl != null && gl.Provider == "gitlab" && gl.Owner == "group/sub" && gl.Repo == "demo", "gitlab nested group parse");
        var bb = PullRequestService.ParseRemoteHost("git@bitbucket.org:team/proj.git");
        Assert(bb?.Provider == "bitbucket" && bb.Owner == "team" && bb.Repo == "proj", "bitbucket ssh parse");
        Assert(PullRequestService.ParseRemoteHost("https://example.com/a/b.git") == null, "unknown host returns null");
        Assert(PullRequestService.ParseRemoteHost("C:\\local\\repo") == null, "local path returns null");

        var ghJson = """{"number":42,"title":"Fix UI","user":{"login":"alice"},"head":{"ref":"feature"},"base":{"ref":"main"},"updated_at":"2026-12-20T10:00:00Z","html_url":"https://github.com/octo/demo/pull/42","draft":true}""";
        using (var doc = JsonDocument.Parse(ghJson))
        {
            var pr = PullRequestService.ParseGitHub(doc.RootElement);
            Assert(pr.Number == "#42" && pr.Title == "Fix UI" && pr.Author == "alice" && pr.SourceBranch == "feature" && pr.TargetBranch == "main" && pr.IsDraft && pr.WebUrl.Contains("/pull/42"), "github pr parse");
        }

        var glJson = """{"iid":7,"title":"Add API","author":{"name":"Bob"},"source_branch":"feat","target_branch":"main","updated_at":"2026-12-20T10:00:00Z","web_url":"https://gitlab.com/g/p/-/merge_requests/7","draft":false}""";
        using (var doc = JsonDocument.Parse(glJson))
        {
            var mr = PullRequestService.ParseGitLab(doc.RootElement);
            Assert(mr.Number == "!7" && mr.Author == "Bob" && mr.SourceBranch == "feat" && mr.TargetBranch == "main", "gitlab mr parse");
        }

        var bbJson = """{"id":9,"title":"Patch","author":{"user":{"display_name":"Carol"}},"source":{"branch":{"name":"src"}},"destination":{"branch":{"name":"dst"}},"updated_on":"2026-12-20T10:00:00Z","links":{"html":{"href":"https://bitbucket.org/t/p/pull-requests/9"}},"draft":true}""";
        using (var doc = JsonDocument.Parse(bbJson))
        {
            var pr = PullRequestService.ParseBitbucket(doc.RootElement);
            Assert(pr.Number == "#9" && pr.Author == "Carol" && pr.SourceBranch == "src" && pr.TargetBranch == "dst" && pr.IsDraft && pr.WebUrl.Contains("pull-requests/9"), "bitbucket pr parse");
        }

        Assert(PullRequestService.MapError("GitHub", System.Net.HttpStatusCode.Unauthorized).Contains("authentication", StringComparison.OrdinalIgnoreCase), "pr 401 mapping");
    }

    private static void HeadlessXamlFlow()
    {
        var app = new App();
        app.InitializeComponent();
        _ = new RepoView();
        _ = new MainWindow();
        _ = new SettingsDialog();
        _ = new FileHistoryDialog("a.txt", new List<BranchFox.Models.FileHistoryEntry>(), _ => "");
        _ = new BlameDialog("a.txt", new List<BranchFox.Models.BlameLine>());
        _ = new CloneDialog("C:\\temp");
        _ = new WorktreesDialog("C:\\temp", new GitService());
        _ = new SubmodulesDialog("C:\\temp", new GitService());
        _ = new PullRequestsDialog(new BranchFox.Models.RemoteHostInfo { Provider = "github", Host = "github.com", Owner = "octo", Repo = "demo" }, "");
        _ = new ConflictResolverDialog(new BranchFox.Models.ConflictVersions { Path = "a.txt", Ours = "ours\n", Theirs = "theirs\n" });
        _ = new RecentReposDialog();
        _ = new InteractiveRebaseDialog("abc1234", new List<BranchFox.Models.RebaseCommitInfo>
        {
            new() { Sha = "1111111111", Summary = "one" },
            new() { Sha = "2222222222", Summary = "two" },
        });

        var block = new System.Windows.Controls.TextBlock();
        BranchFox.Controls.InlineBinder.SetSegments(block, new List<BranchFox.Models.DiffSegment>
        {
            new() { Text = "same" },
            new() { Text = "diff", Emphasis = true },
        });
        Assert(block.Inlines.Count == 2 && block.Inlines.LastInline is System.Windows.Documents.Run { FontWeight: var weight } && weight == System.Windows.FontWeights.SemiBold, "InlineBinder should build emphasis runs");
    }
}
