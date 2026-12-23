using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using BranchFox.Models;

namespace BranchFox.Services;

public static class GitHubService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BranchFox/0.3");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static async Task<List<HostingRepo>> ListRepositoriesAsync(string token, IProgress<string>? progress, CancellationToken ct)
    {
        token = token.Trim();
        if (token.Length == 0)
            throw new HostingException("Personal access token is required.");

        var results = new List<HostingRepo>();
        for (var page = 1; page <= 10; page++)
        {
            var url = $"https://api.github.com/user/repos?per_page=100&sort=updated&affiliation=owner,collaborator,organization_member&page={page}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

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
                throw new HostingException("Network error: could not reach GitHub. Check your connection.", ex);
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                    throw new HostingException(MapError(response.StatusCode));

                var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                List<HostingRepo> batch;
                try
                {
                    using var document = JsonDocument.Parse(json);
                    if (document.RootElement.ValueKind != JsonValueKind.Array)
                        throw new JsonException();
                    batch = document.RootElement.EnumerateArray().Select(ParseRepository).ToList();
                }
                catch (JsonException ex)
                {
                    throw new HostingException("GitHub returned an unexpected response.", ex);
                }

                results.AddRange(batch);
                if (batch.Count < 100)
                    break;
            }

            progress?.Report($"Loaded {results.Count} repositories…");
        }

        return results;
    }

    public static string MapError(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized =>
            "GitHub authentication failed. Check that the personal access token is correct and has not expired.",
        HttpStatusCode.Forbidden =>
            "GitHub denied access or the rate limit was reached. Check the token scopes and try again later.",
        HttpStatusCode.NotFound =>
            "GitHub resource was not found.",
        HttpStatusCode.TooManyRequests =>
            "GitHub rate limit reached. Wait a minute and try again.",
        _ => $"GitHub request failed ({(int)status} {status}).",
    };

    public static HostingRepo ParseRepository(JsonElement item)
    {
        string Str(string name) =>
            item.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString() ?? ""
                : "";

        var updated = DateTimeOffset.MinValue;
        if (DateTimeOffset.TryParse(Str("updated_at"), out var parsed))
            updated = parsed;

        var isPrivate = item.TryGetProperty("private", out var privateProp) && privateProp.ValueKind == JsonValueKind.True;
        var fullName = Str("full_name");
        var cloneUrl = Str("clone_url");
        if (cloneUrl.Length == 0 && fullName.Length > 0)
            cloneUrl = $"https://github.com/{fullName}.git";
        var webUrl = Str("html_url");
        if (webUrl.Length == 0 && fullName.Length > 0)
            webUrl = $"https://github.com/{fullName}";

        return new HostingRepo
        {
            Provider = "GitHub",
            Name = Str("name"),
            Slug = Str("name"),
            FullName = fullName,
            Description = Str("description"),
            CloneUrl = cloneUrl,
            WebUrl = webUrl,
            IsPrivate = isPrivate,
            UpdatedOn = updated,
        };
    }
}
