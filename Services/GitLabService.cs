using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using BranchFox.Models;

namespace BranchFox.Services;

public static class GitLabService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BranchFox/0.3");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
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
            var url = $"https://gitlab.com/api/v4/projects?membership=true&simple=true&per_page=100&order_by=last_activity_at&sort=desc&page={page}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("PRIVATE-TOKEN", token);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");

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
                throw new HostingException("Network error: could not reach GitLab. Check your connection.", ex);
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
                    throw new HostingException("GitLab returned an unexpected response.", ex);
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
            "GitLab authentication failed. Check that the personal access token is correct and has not expired.",
        HttpStatusCode.Forbidden =>
            "GitLab denied access. Make sure the token has read_api and read_repository scopes.",
        HttpStatusCode.NotFound =>
            "GitLab resource was not found.",
        HttpStatusCode.TooManyRequests =>
            "GitLab rate limit reached. Wait a minute and try again.",
        _ => $"GitLab request failed ({(int)status} {status}).",
    };

    public static HostingRepo ParseRepository(JsonElement item)
    {
        string Str(string name) =>
            item.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString() ?? ""
                : "";

        var updated = DateTimeOffset.MinValue;
        if (DateTimeOffset.TryParse(Str("last_activity_at"), out var parsed))
            updated = parsed;

        var visibility = Str("visibility");
        var isPrivate = !string.Equals(visibility, "public", StringComparison.OrdinalIgnoreCase);
        var fullName = Str("path_with_namespace");
        var cloneUrl = Str("http_url_to_repo");
        if (cloneUrl.Length == 0 && fullName.Length > 0)
            cloneUrl = $"https://gitlab.com/{fullName}.git";
        var webUrl = Str("web_url");
        if (webUrl.Length == 0 && fullName.Length > 0)
            webUrl = $"https://gitlab.com/{fullName}";

        return new HostingRepo
        {
            Provider = "GitLab",
            Name = Str("name"),
            Slug = Str("path"),
            FullName = fullName,
            Description = Str("description"),
            CloneUrl = cloneUrl,
            WebUrl = webUrl,
            IsPrivate = isPrivate,
            UpdatedOn = updated,
        };
    }
}
