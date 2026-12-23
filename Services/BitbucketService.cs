using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using BranchFox.Models;

namespace BranchFox.Services;

public sealed class BitbucketException : Exception
{
    public BitbucketException(string message, Exception? inner = null) : base(message, inner) { }
}

public static class BitbucketService
{
    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BranchFox/0.1");
        return client;
    }

    public static async Task<List<BitbucketRepo>> ListRepositoriesAsync(
        string workspace,
        string token,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        workspace = workspace.Trim();
        token = token.Trim();
        if (workspace.Length == 0)
            throw new BitbucketException("Workspace is required.");
        if (token.Length == 0)
            throw new BitbucketException("API token is required.");

        var results = new List<BitbucketRepo>();
        var url = $"https://api.bitbucket.org/2.0/repositories/{Uri.EscapeDataString(workspace)}?pagelen=100&sort=-updated_on";
        var pages = 0;

        while (!string.IsNullOrEmpty(url) && pages < 25)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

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
                throw new BitbucketException("Network error: could not reach Bitbucket. Check your connection.", ex);
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                    throw new BitbucketException(MapError(response.StatusCode, workspace));

                var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                try
                {
                    using var document = JsonDocument.Parse(json);
                    var root = document.RootElement;

                    if (root.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in values.EnumerateArray())
                            results.Add(ParseRepository(item, workspace));
                    }

                    url = root.TryGetProperty("next", out var next) && next.ValueKind == JsonValueKind.String
                        ? next.GetString() ?? ""
                        : "";
                }
                catch (JsonException ex)
                {
                    throw new BitbucketException("Bitbucket returned an unexpected response.", ex);
                }
            }

            pages++;
            progress?.Report($"Loaded {results.Count} repositories…");
        }

        return results;
    }

    public static string MapError(HttpStatusCode status, string workspace) => status switch
    {
        HttpStatusCode.Unauthorized =>
            "Bitbucket authentication failed. Check that the API token is correct and has not expired.",
        HttpStatusCode.Forbidden =>
            $"Bitbucket denied access. Make sure the token has the read:repository:bitbucket scope and access to workspace '{workspace}'.",
        HttpStatusCode.NotFound =>
            $"Workspace '{workspace}' was not found or the token cannot see it.",
        HttpStatusCode.TooManyRequests =>
            "Bitbucket rate limit reached. Wait a minute and try again.",
        _ => $"Bitbucket request failed ({(int)status} {status}).",
    };

    public static BitbucketRepo ParseRepository(JsonElement item, string workspace)
    {
        string Str(string name) =>
            item.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString() ?? ""
                : "";

        var slug = Str("slug");
        var fullName = Str("full_name");
        if (fullName.Length == 0 && slug.Length > 0)
            fullName = $"{workspace}/{slug}";

        var updated = DateTimeOffset.MinValue;
        if (DateTimeOffset.TryParse(Str("updated_on"), out var parsed))
            updated = parsed;

        var cloneUrl = "";
        var webUrl = "";
        if (item.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Object)
        {
            if (links.TryGetProperty("clone", out var clones) && clones.ValueKind == JsonValueKind.Array)
            {
                foreach (var clone in clones.EnumerateArray())
                {
                    if (clone.TryGetProperty("name", out var name) && name.GetString() == "https" &&
                        clone.TryGetProperty("href", out var href))
                    {
                        cloneUrl = href.GetString() ?? "";
                        break;
                    }
                }
            }

            if (links.TryGetProperty("html", out var html) && html.TryGetProperty("href", out var htmlHref))
                webUrl = htmlHref.GetString() ?? "";
        }

        if (cloneUrl.Length == 0 && fullName.Length > 0)
            cloneUrl = $"https://bitbucket.org/{fullName}.git";
        if (webUrl.Length == 0 && fullName.Length > 0)
            webUrl = $"https://bitbucket.org/{fullName}";

        var isPrivate = item.TryGetProperty("is_private", out var privateProp) && privateProp.ValueKind == JsonValueKind.True;

        return new BitbucketRepo
        {
            Name = Str("name"),
            Slug = slug,
            FullName = fullName,
            Description = Str("description"),
            CloneUrl = cloneUrl,
            WebUrl = webUrl,
            IsPrivate = isPrivate,
            UpdatedOn = updated,
        };
    }
}
