using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Devkit.Jira;

internal sealed class JiraApi(Uri baseUri, string token)
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    }) { Timeout = Timeout.InfiniteTimeSpan };

    internal static bool ValidToken(string token) =>
        token.Length <= 4096 && Regex.IsMatch(token, @"\A[A-Za-z0-9._~+/-]+=*\z");

    internal async Task<string> AccountFingerprintAsync(CancellationToken cancellationToken)
    {
        using var result = await GetAsync("myself", cancellationToken);
        var value = Property(result.RootElement, "key");
        var key = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (string.IsNullOrWhiteSpace(key) || key.Length > 1024 || key.Any(char.IsControl))
            throw new JiraException("The server did not return a valid Jira Data Center account key.");
        return ManagedAssets.Fingerprint(key);
    }

    internal async Task<object> SearchAsync(string jql, int startAt, int limit, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(jql) || jql.Length > 8000)
            throw new JiraException("Provide a JQL query of 1–8,000 characters.");
        using var result = await GetAsync($"search?jql={Uri.EscapeDataString(jql)}&{Page(startAt, limit)}&fields=summary,status,issuetype,project,assignee,updated",
            cancellationToken);
        return ReadPage(result.RootElement, "issues", issue => ReadIssue(issue, includeDescription: false));
    }

    internal async Task<object> IssueAsync(string key, CancellationToken cancellationToken)
    {
        using var result = await GetAsync($"issue/{IssueKey(key)}?fields=summary,description,status,issuetype,project,assignee,updated", cancellationToken);
        return ReadIssue(result.RootElement, includeDescription: true);
    }

    internal async Task<object> CommentsAsync(string key, int startAt, int limit, CancellationToken cancellationToken)
    {
        using var result = await GetAsync($"issue/{IssueKey(key)}/comment?{Page(startAt, limit)}", cancellationToken);
        return ReadPage(result.RootElement, "comments", comment => new
        {
            id = Text(comment, "id"),
            author = Text(Property(comment, "author"), "displayName"),
            body = Text(comment, "body", 8000),
            created = Text(comment, "created"),
            updated = Text(comment, "updated")
        });
    }

    private async Task<JsonDocument> GetAsync(string endpoint, CancellationToken cancellationToken)
    {
        if (!ValidToken(token))
            throw new JiraException("The saved Jira PAT has an invalid format. Open Jira setup to replace it.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, $"rest/api/2/{endpoint}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        try
        {
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (!response.IsSuccessStatusCode)
                throw new JiraException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => "Jira rejected the PAT. Open Jira setup to check or rotate it.",
                    HttpStatusCode.Forbidden => "Jira denied access to this resource.",
                    HttpStatusCode.NotFound => "Jira could not find this resource, or the account cannot see it.",
                    HttpStatusCode.BadRequest => "Jira rejected the request. Check the JQL or other arguments.",
                    HttpStatusCode.TooManyRequests => "Jira is rate limiting requests. Try again later.",
                    _ when (int)response.StatusCode is >= 300 and < 400 => "Jira redirected the request. Configure the final Jira base URL.",
                    _ => $"Jira returned HTTP {(int)response.StatusCode}."
                });
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            using var body = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = await stream.ReadAsync(buffer, deadline.Token)) != 0)
            {
                if (body.Length + count > 2 * 1024 * 1024)
                    throw new JiraException("The Jira response is too large. Try a smaller page or narrower query.");
                body.Write(buffer, 0, count);
            }
            body.Position = 0;
            return await JsonDocument.ParseAsync(body, cancellationToken: deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new JiraException("The Jira request timed out.");
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or IOException)
        {
            throw new JiraException("Jira did not return a readable response. Check the URL, HTTPS certificate, and network connection.");
        }
    }

    private object ReadIssue(JsonElement issue, bool includeDescription)
    {
        var fields = Property(issue, "fields");
        return new
        {
            key = Text(issue, "key"),
            summary = Text(fields, "summary"),
            description = includeDescription ? Text(fields, "description", 24000) : null,
            status = Text(Property(fields, "status"), "name"),
            type = Text(Property(fields, "issuetype"), "name"),
            project = Text(Property(fields, "project"), "key"),
            assignee = Text(Property(fields, "assignee"), "displayName"),
            updated = Text(fields, "updated")
        };
    }

    private static object ReadPage<T>(JsonElement root, string collection, Func<JsonElement, T> convert)
    {
        var items = Property(root, collection);
        var offset = Property(root, "startAt");
        var total = Property(root, "total");
        if (items.ValueKind != JsonValueKind.Array || offset.ValueKind != JsonValueKind.Number ||
            total.ValueKind != JsonValueKind.Number || !offset.TryGetInt32(out var startAt) || !total.TryGetInt32(out var count))
            throw new JiraException("Jira returned an invalid page.");
        var results = items.EnumerateArray().Select(convert).ToArray();
        var next = (long)startAt + results.Length;
        return new { items = results, startAt, total = count, nextStartAt = results.Length > 0 && next < count ? next : (long?)null };
    }

    private static string Page(int startAt, int limit)
    {
        if (startAt < 0 || limit is < 1 or > 50)
            throw new JiraException("Use a nonnegative startAt and a limit between 1 and 50.");
        return $"startAt={startAt}&maxResults={limit}";
    }

    private static string IssueKey(string key) =>
        key.Length <= 128 && Regex.IsMatch(key, @"\A[A-Za-z][A-Za-z0-9_]*-[0-9]+\z")
            ? Uri.EscapeDataString(key)
            : throw new JiraException("Provide a Jira issue key, such as OPS-42.");

    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private string? Text(JsonElement element, string name, int maximum = 1024)
    {
        var value = Property(element, name);
        if (value.ValueKind != JsonValueKind.String)
            return null;
        var text = value.GetString()!.Replace(token, "[redacted]", StringComparison.Ordinal);
        return text.Length <= maximum ? text : text[..maximum] + " [truncated]";
    }
}
