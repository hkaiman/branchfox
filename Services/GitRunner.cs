using System.Diagnostics;
using System.Text;

namespace BranchFox.Services;

public sealed class GitOperationException : Exception
{
    public GitOperationException(string message) : base(message) { }
}

public static class GitRunner
{
    public static async Task<string> RunAsync(
        IEnumerable<string> args,
        string? workingDirectory = null,
        Action<string>? onLine = null,
        CancellationToken cancellationToken = default,
        IDictionary<string, string>? extraEnvironment = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "git",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory ?? "",
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["LC_ALL"] = "C";
        psi.Environment["GIT_EDITOR"] = "true";
        psi.Environment["GIT_SEQUENCE_EDITOR"] = "true";
        psi.Environment["GIT_MERGE_AUTOEDIT"] = "no";

        var gitConfigs = new List<(string Key, string Value)>();
        var bitbucketToken = HostingConfigStore.TokenFor("bitbucket");
        if (!string.IsNullOrEmpty(bitbucketToken))
        {
            var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes("x-bitbucket-api-token-auth:" + bitbucketToken));
            gitConfigs.Add(("http.https://bitbucket.org/.extraheader", "Authorization: Basic " + basic));
        }
        var githubToken = HostingConfigStore.TokenFor("github");
        if (!string.IsNullOrEmpty(githubToken))
        {
            var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + githubToken));
            gitConfigs.Add(("http.https://github.com/.extraheader", "Authorization: Basic " + basic));
        }
        if (gitConfigs.Count > 0)
        {
            psi.Environment["GIT_CONFIG_COUNT"] = gitConfigs.Count.ToString();
            for (var i = 0; i < gitConfigs.Count; i++)
            {
                psi.Environment[$"GIT_CONFIG_KEY_{i}"] = gitConfigs[i].Key;
                psi.Environment[$"GIT_CONFIG_VALUE_{i}"] = gitConfigs[i].Value;
            }
        }
        if (extraEnvironment != null)
        {
            foreach (var pair in extraEnvironment)
                psi.Environment[pair.Key] = pair.Value;
        }

        using var process = new Process { StartInfo = psi };
        var output = new StringBuilder();
        var gate = new object();

        void Handle(string? line)
        {
            if (line == null)
                return;
            lock (gate)
                output.AppendLine(line);
            onLine?.Invoke(line);
        }

        process.OutputDataReceived += (_, e) => Handle(e.Data);
        process.ErrorDataReceived += (_, e) => Handle(e.Data);

        try
        {
            process.Start();
        }
        catch (Exception)
        {
            throw new GitOperationException("Could not launch 'git'. Make sure Git is installed and on your PATH.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(true);
            }
            catch
            {
            }
        });

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(true);
            }
            catch
            {
            }
            throw;
        }

        process.WaitForExit();

        string text;
        lock (gate)
            text = output.ToString();

        if (process.ExitCode != 0)
            throw new GitOperationException(FriendlyError(text, process.ExitCode));

        return text;
    }

    public static string FriendlyError(string output, int exitCode)
    {
        var lines = output
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();
        var all = string.Join("\n", lines);

        bool Has(string s) => all.Contains(s, StringComparison.OrdinalIgnoreCase);

        if (Has("Authentication failed") || Has("could not read Username") || Has("terminal prompts disabled") ||
            Has("Invalid username or password") || Has("HTTP Basic: Access denied") || Has("Logon failed"))
            return "Authentication failed. Sign in with Git Credential Manager, or check your token / app password / SSH key.";

        if (Has("Permission denied (publickey)"))
            return "SSH authentication failed. Make sure your SSH key is loaded in the ssh-agent and has access to this repository.";

        if (Has("Not possible to fast-forward") || Has("need to specify how to reconcile divergent branches") || Has("diverging branches"))
            return "Cannot fast-forward: local and remote branches have diverged. A merge or rebase is needed.";

        if (Has("There is no tracking information for the current branch") || Has("no upstream branch"))
            return "No upstream branch configured for this branch.";

        if (Has("Repository not found") || Has("does not appear to be a git repository"))
            return "Repository not found or not accessible. Check the URL and your permissions.";

        if (Has("CONFLICT"))
            return "Merge conflict: resolve the conflicted files (marked U) in your editor, stage them, then continue or commit.";

        if (Has("Could not resolve host") || Has("Failed to connect") || Has("unable to access"))
            return "Network error: could not reach the remote. Check your connection and the URL.";

        if (Has("already exists and is not an empty directory"))
            return "The destination folder already exists and is not empty.";

        var fatals = lines
            .Where(l => l.StartsWith("fatal:", StringComparison.OrdinalIgnoreCase) || l.StartsWith("error:", StringComparison.OrdinalIgnoreCase))
            .Distinct()
            .Take(4)
            .ToList();

        if (fatals.Count > 0)
            return string.Join(Environment.NewLine, fatals);

        return lines.Count > 0
            ? string.Join(Environment.NewLine, lines.TakeLast(4))
            : $"git exited with code {exitCode}.";
    }
}
