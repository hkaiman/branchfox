using System.IO;
using System.Text.Json;

namespace BranchFox.Services;

public sealed class BitbucketConfig
{
    public string Workspace { get; init; } = "";
    public bool HasToken { get; init; }
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Workspace) && HasToken;
}

public static class BitbucketConfigStore
{
    private const string Target = "BranchFox:bitbucket";
    private const string TokenUser = "x-bitbucket-api-token-auth";
    private static readonly string FilePath = Path.Combine(AppPaths.SettingsDir, "bitbucket.json");

    private sealed class Stored
    {
        public string Workspace { get; set; } = "";
    }

    private static bool _loaded;
    private static string _workspace = "";
    private static string _token = "";

    private static void EnsureLoaded()
    {
        if (_loaded)
            return;
        _loaded = true;

        try
        {
            if (File.Exists(FilePath))
            {
                var stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(FilePath));
                _workspace = stored?.Workspace?.Trim() ?? "";
            }
        }
        catch
        {
        }

        try
        {
            if (CredentialStore.TryRead(Target, out _, out var secret))
                _token = secret;
        }
        catch
        {
        }
    }

    public static BitbucketConfig GetConfig()
    {
        EnsureLoaded();
        return new BitbucketConfig { Workspace = _workspace, HasToken = !string.IsNullOrEmpty(_token) };
    }

    public static string Workspace
    {
        get
        {
            EnsureLoaded();
            return _workspace;
        }
    }

    public static string Token
    {
        get
        {
            EnsureLoaded();
            return _token;
        }
    }

    public static void Save(string workspace, string? newToken)
    {
        EnsureLoaded();
        _workspace = workspace.Trim();
        try
        {
            Directory.CreateDirectory(AppPaths.SettingsDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new Stored { Workspace = _workspace }));
        }
        catch
        {
        }

        if (!string.IsNullOrWhiteSpace(newToken))
        {
            var trimmed = newToken.Trim();
            CredentialStore.Save(Target, TokenUser, trimmed);
            _token = trimmed;
        }
    }

    public static void Clear()
    {
        EnsureLoaded();
        _workspace = "";
        _token = "";
        try
        {
            if (File.Exists(FilePath))
                File.Delete(FilePath);
        }
        catch
        {
        }
        try
        {
            CredentialStore.Delete(Target);
        }
        catch
        {
        }
    }
}
