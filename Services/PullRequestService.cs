using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using BranchFox.Models;

namespace BranchFox.Services;

public static class PullRequestService
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly Regex ScpLike = new(@"^(?:[^@/]+@)?([^:/]+):(.+)$", RegexOptions.Compiled);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BranchFox/0.9");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public static RemoteHostInfo? ParseRemoteHost(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;

        var value = url.Trim();
        string host;
        string path;
        if (value.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
                return null;
            host = uri.Host;
            path = uri.AbsolutePath;
        }
        else
        {
            var match = ScpLike.Match(value);
            if (!match.Success)
                return null;
            host = match.Groups[1].Value;
            path = match.Groups[2].Value;
        }

        host = host.ToLowerInvariant();
        path = path.Trim('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            path = path[..^4];
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
            return null;

        string provider;
        string owner;
        if (host == "github.com")
        {
            provider = "github";
            owner = segments[0];
        }
        else if (host == "bitbucket.org")
        {
            provider = "bitbucket";
            owner = segments[0];
        }
        else if (host == "gitlab.com")
        {
            provider = "gitlab";
            owner = string.Join('/', segments[..^1]);
        }
        else
        {
            return null;
        }

        return new RemoteHostInfo
        {
            Provider = provider,
            Host = host,
            Owner = owner,
            Repo = segments[^1],
        };
    }

    public static async Task<List<PullRequestInfo>> ListOpenAsync(RemoteHostInfo host, string token, IProgress<string>? progress, CancellationToken ct)
    {
        return host.Provider switch
        {
            "github" => await ListGitHubAsync(host, token, progress, ct).ConfigureAwait(false),
            "gitlab" => await ListGitLabAsync(host, token, progress, ct).ConfigureAwait(false),
            "bitbucket" => await ListBitbucketAsync(host, token, progress, ct).ConfigureAwait(false),
            _ => throw new HostingException($"Pull requests are not supported for {host.Host}."),
        };
    }

    private static async Task<string> GetStringAsync(HttpRequestMessage request, string provider, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new HostingException($"Network error: could not reach {provider}. Check your connection.", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new HostingException(MapError(provider, response.StatusCode));
            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task<List<PullRequestInfo>> ListGitHubAsync(RemoteHostInfo host, string token, IProgress<string>? progress, CancellationToken ct)
    {
        var url = $"https://api.github.com/repos/{Uri.EscapeDataString(host.Owner)}/{Uri.EscapeDataString(host.Repo)}/pulls?state=open&per_page=50&sort=updated&direction=desc";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        progress?.Report("Loading pull requests from GitHub…");
        var json = await GetStringAsync(request, "GitHub", ct).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new JsonException();
            return document.RootElement.EnumerateArray().Select(ParseGitHub).ToList();
        }
        catch (JsonException ex)
        {
            throw new HostingException("GitHub returned an unexpected response.", ex);
        }
    }

    private static async Task<List<PullRequestInfo>> ListGitLabAsync(RemoteHostInfo host, string token, IProgress<string>? progress, CancellationToken ct)
    {
        var project = Uri.EscapeDataString($"{host.Owner}/{host.Repo}");
        var url = $"https://gitlab.com/api/v4/projects/{project}/merge_requests?state=opened&per_page=50&order_by=updated_at&sort=desc";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.TryAddWithoutValidation("PRIVATE-TOKEN", token.Trim());

        progress?.Report("Loading merge requests from GitLab…");
        var json = await GetStringAsync(request, "GitLab", ct).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new JsonException();
            return document.RootElement.EnumerateArray().Select(ParseGitLab).ToList();
        }
        catch (JsonException ex)
        {
            throw new HostingException("GitLab returned an unexpected response.", ex);
        }
    }

    private static async Task<List<PullRequestInfo>> ListBitbucketAsync(RemoteHostInfo host, string token, IProgress<string>? progress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new HostingException("Connect Bitbucket Cloud in Hosting first to load pull requests.");

        var url = $"https://api.bitbucket.org/2.0/repositories/{Uri.EscapeDataString(host.Owner)}/{Uri.EscapeDataString(host.Repo)}/pullrequests?state=OPEN&pagelen=50&sort=-updated_on";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());

        progress?.Report("Loading pull requests from Bitbucket…");
        var json = await GetStringAsync(request, "Bitbucket", ct).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Array)
                throw new JsonException();
            return values.EnumerateArray().Select(ParseBitbucket).ToList();
        }
        catch (JsonException ex)
        {
            throw new HostingException("Bitbucket returned an unexpected response.", ex);
        }
    }

    public static string MapError(string provider, HttpStatusCode status)
    {
        var providerName = provider switch { "GitHub" => "GitHub", "GitLab" => "GitLab", _ => provider };
        return status switch
        {
            HttpStatusCode.Unauthorized => $"{providerName} authentication failed. Connect {providerName} in Hosting with a valid token.",
            HttpStatusCode.Forbidden => $"{providerName} denied access or the rate limit was reached. Check the token and try again later.",
            HttpStatusCode.NotFound => $"{providerName} repository was not found, or the remote uses a different host.",
            HttpStatusCode.TooManyRequests => $"{providerName} rate limit reached. Wait a minute and try again.",
            _ => $"{providerName} request failed ({(int)status} {status}).",
        };
    }

    public static PullRequestInfo ParseGitHub(JsonElement item)
    {
        string Str(string name) => item.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
        string Nested(string obj, string prop)
        {
            if (!item.TryGetProperty(obj, out var o) || o.ValueKind != JsonValueKind.Object)
                return "";
            return o.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        }

        var updated = DateTimeOffset.MinValue;
        if (DateTimeOffset.TryParse(Str("updated_at"), out var dto))
            updated = dto;

        var number = item.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.Number ? n.GetInt32().ToString() : Str("number");
        var draft = item.TryGetProperty("draft", out var draftProp) && draftProp.ValueKind == JsonValueKind.True;

        return new PullRequestInfo
        {
            Provider = "GitHub",
            Number = number.Length > 0 ? "#" + number : "",
            Title = Str("title"),
            Author = Nested("user", "login"),
            SourceBranch = Nested("head", "ref"),
            TargetBranch = Nested("base", "ref"),
            UpdatedOn = updated,
            WebUrl = Str("html_url"),
            IsDraft = draft,
        };
    }

    public static PullRequestInfo ParseGitLab(JsonElement item)
    {
        string Str(string name) => item.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
        var updated = DateTimeOffset.MinValue;
        if (DateTimeOffset.TryParse(Str("updated_at"), out var dto))
            updated = dto;

        var author = "";
        if (item.TryGetProperty("author", out var authorObj) && authorObj.ValueKind == JsonValueKind.Object &&
            authorObj.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
            author = nameProp.GetString() ?? "";

        var iid = item.TryGetProperty("iid", out var iidProp) && iidProp.ValueKind == JsonValueKind.Number ? iidProp.GetInt32().ToString() : "";
        var draft = item.TryGetProperty("draft", out var draftProp) && draftProp.ValueKind == JsonValueKind.True;

        return new PullRequestInfo
        {
            Provider = "GitLab",
            Number = iid.Length > 0 ? "!" + iid : "",
            Title = Str("title"),
            Author = author,
            SourceBranch = Str("source_branch"),
            TargetBranch = Str("target_branch"),
            UpdatedOn = updated,
            WebUrl = Str("web_url"),
            IsDraft = draft,
        };
    }

    public static PullRequestInfo ParseBitbucket(JsonElement item)
    {
        string Str(string name) => item.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
        string Nested(string obj, string sub, string prop)
        {
            if (!item.TryGetProperty(obj, out var o) || o.ValueKind != JsonValueKind.Object)
                return "";
            if (!o.TryGetProperty(sub, out var s) || s.ValueKind != JsonValueKind.Object)
                return "";
            return s.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        }

        var updated = DateTimeOffset.MinValue;
        if (DateTimeOffset.TryParse(Str("updated_on"), out var dto))
            updated = dto;

        var id = item.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.Number ? idProp.GetInt32().ToString() : "";
        var web = "";
        if (item.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Object &&
            links.TryGetProperty("html", out var html) && html.ValueKind == JsonValueKind.Object &&
            html.TryGetProperty("href", out var href) && href.ValueKind == JsonValueKind.String)
            web = href.GetString() ?? "";

        var draft = item.TryGetProperty("draft", out var draftProp) && draftProp.ValueKind == JsonValueKind.True;

        return new PullRequestInfo
        {
            Provider = "Bitbucket",
            Number = id.Length > 0 ? "#" + id : "",
            Title = Str("title"),
            Author = Nested("author", "user", "display_name"),
            SourceBranch = Nested("source", "branch", "name"),
            TargetBranch = Nested("destination", "branch", "name"),
            UpdatedOn = updated,
            WebUrl = web,
            IsDraft = draft,
        };
    }
}
