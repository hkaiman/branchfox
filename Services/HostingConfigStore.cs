using System.IO;

namespace BranchFox.Services;

public sealed class HostingConfig
{
    public string Provider { get; init; } = "bitbucket";
    public string Workspace { get; init; } = "";
    public bool HasToken { get; init; }
    public bool RequiresWorkspace => Provider == "bitbucket";
    public bool IsConfigured => HasToken && (!RequiresWorkspace || !string.IsNullOrWhiteSpace(Workspace));
}

public static class HostingConfigStore
{
    public static readonly string[] Providers = { "bitbucket", "github", "gitlab" };
    private static readonly Dictionary<string, string> TokenCache = new(StringComparer.OrdinalIgnoreCase);

    public static string DisplayName(string provider) => provider switch
    {
        "github" => "GitHub",
        "gitlab" => "GitLab",
        _ => "Bitbucket Cloud",
    };

    private static string Target(string provider) => "BranchFox:" + provider;

    private static string TokenUser(string provider) => provider switch
    {
        "github" => "x-access-token",
        "gitlab" => "oauth2",
        _ => "x-bitbucket-api-token-auth",
    };

    public static string SelectedProvider
    {
        get
        {
            var provider = SettingsStore.Current.HostingProvider;
            if (string.IsNullOrWhiteSpace(provider) || !Providers.Contains(provider))
                provider = "bitbucket";
            return provider;
        }
    }

    public static void SetSelectedProvider(string provider)
    {
        if (!Providers.Contains(provider))
            return;
        SettingsStore.Current.HostingProvider = provider;
        SettingsStore.Save();
    }

    public static string WorkspaceFor(string provider) =>
        provider == "bitbucket" ? SettingsStore.Current.BitbucketWorkspace?.Trim() ?? "" : "";

    public static string TokenFor(string provider)
    {
        if (TokenCache.TryGetValue(provider, out var cached))
            return cached;

        var token = "";
        try
        {
            if (CredentialStore.TryRead(Target(provider), out _, out var secret))
                token = secret;
        }
        catch
        {
        }
        TokenCache[provider] = token;
        return token;
    }

    public static HostingConfig GetConfig(string provider) => new()
    {
        Provider = provider,
        Workspace = WorkspaceFor(provider),
        HasToken = !string.IsNullOrEmpty(TokenFor(provider)),
    };

    public static void Save(string provider, string workspace, string? newToken)
    {
        if (provider == "bitbucket")
            SettingsStore.Current.BitbucketWorkspace = workspace.Trim();
        SettingsStore.Current.HostingProvider = provider;
        SettingsStore.Save();

        if (!string.IsNullOrWhiteSpace(newToken))
        {
            var trimmed = newToken.Trim();
            CredentialStore.Save(Target(provider), TokenUser(provider), trimmed);
            TokenCache[provider] = trimmed;
        }
    }

    public static void Clear(string provider)
    {
        if (provider == "bitbucket")
        {
            SettingsStore.Current.BitbucketWorkspace = null;
            SettingsStore.Save();
        }
        TokenCache.Remove(provider);
        try
        {
            CredentialStore.Delete(Target(provider));
        }
        catch
        {
        }
    }

    public static string TokenPageUrl(string provider) => provider switch
    {
        "github" => "https://github.com/settings/tokens",
        "gitlab" => "https://gitlab.com/-/user_settings/personal_access_tokens",
        _ => "https://id.atlassian.com/manage-profile/security/api-tokens",
    };

    public static string TokenHint(string provider) => provider switch
    {
        "github" => "Create a token at GitHub -> Settings -> Developer settings -> Personal access tokens. Classic tokens need the repo scope; fine-grained tokens need read access to repository contents (add write to push).",
        "gitlab" => "Create a token at GitLab -> Preferences -> Access tokens with read_api and read_repository (add write_repository to push).",
        _ => "Create one at Atlassian account -> Security -> API tokens, app Bitbucket, with scopes read:repository:bitbucket (and write:repository:bitbucket to push).",
    };
}
