namespace BranchFox.Services;

public static class NetworkService
{
    public static Task<string> CloneAsync(string url, string targetDir, IProgress<string>? progress, CancellationToken ct) =>
        GitRunner.RunAsync(
            new[] { "clone", "--progress", "--", url, targetDir },
            workingDirectory: null,
            onLine: line => progress?.Report(line),
            cancellationToken: ct);

    public static Task<string> FetchAsync(string repoPath, IProgress<string>? progress, CancellationToken ct) =>
        GitRunner.RunAsync(
            new[] { "fetch", "--all", "--prune", "--progress" },
            repoPath,
            line => progress?.Report(line),
            ct);

    public static Task<string> PullAsync(string repoPath, IProgress<string>? progress, CancellationToken ct) =>
        GitRunner.RunAsync(
            new[] { "pull", "--ff-only", "--progress" },
            repoPath,
            line => progress?.Report(line),
            ct);

    public static Task<string> PushAsync(string repoPath, string? remote, string? branch, bool setUpstream, IProgress<string>? progress, CancellationToken ct)
    {
        var args = new List<string> { "push", "--progress" };
        if (setUpstream)
            args.Add("--set-upstream");
        if (!string.IsNullOrEmpty(remote))
            args.Add(remote);
        if (!string.IsNullOrEmpty(branch))
            args.Add(branch);

        return GitRunner.RunAsync(args, repoPath, line => progress?.Report(line), ct);
    }
}
