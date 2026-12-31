using System.Net;
using System.Text;
using System.Text.Json;
using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class WorkspaceSessionSearchTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("ses_draft498813bdced84d3f840da909174a4d11")]
    public async Task Creating_workspace_session_posts_location_and_validates_matching_session(string? id)
    {
        var handler = new CreateHandler(responseId: id ?? "ses_new");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var session = await new OpenCodeAdapter(http).CreateWorkspaceSessionAsync(
            "/repo with spaces", TestContext.Current.CancellationToken, id);

        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("/api/session", handler.Path);
        Assert.Equal("", handler.Query);
        using var body = JsonDocument.Parse(handler.Body);
        Assert.Equal("/repo with spaces", body.RootElement.GetProperty("location").GetProperty("directory").GetString());
        Assert.Equal(id ?? "ses_new", session.Id);
        Assert.Equal(id is not null, body.RootElement.TryGetProperty("id", out var requestedId));
        if (id is not null) Assert.Equal(id, requestedId.GetString());
        Assert.Equal("/repo with spaces", session.Directory);
    }

    [Fact]
    public async Task Creating_workspace_session_rejects_response_for_another_directory()
    {
        using var http = new HttpClient(new CreateHandler(mismatch: true)) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        await Assert.ThrowsAsync<JsonException>(() =>
            new OpenCodeAdapter(http).CreateWorkspaceSessionAsync("/repo", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("""{"data":{"id":"ses_new","location":null}}""")]
    [InlineData("""{"data":{"id":"ses_new","location":{}}}""")]
    [InlineData("""{"data":{"id":"ses_new","location":{"directory":null}}}""")]
    public async Task Creating_workspace_session_rejects_missing_or_null_location_data(string json)
    {
        using var http = new HttpClient(new CreateHandler(json)) { BaseAddress = new Uri("http://127.0.0.1:49374") };

        await Assert.ThrowsAsync<JsonException>(() =>
            new OpenCodeAdapter(http).CreateWorkspaceSessionAsync("/repo", TestContext.Current.CancellationToken));
    }

    private sealed class CreateHandler(bool mismatch = false, string responseId = "ses_new") : HttpMessageHandler
    {
        private readonly string? malformedJson = null;
        internal CreateHandler(string malformedJson) : this() => this.malformedJson = malformedJson;
        internal HttpMethod? Method { get; private set; }
        internal string? Path { get; private set; }
        internal string? Query { get; private set; }
        internal string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method = request.Method;
            Path = request.RequestUri!.AbsolutePath;
            Query = request.RequestUri.Query;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            var directory = mismatch ? "/other" : "/repo with spaces";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(malformedJson ?? JsonSerializer.Serialize(new
                    {
                        data = new { id = responseId, title = "Untitled session", location = new { directory }, outcome = "idle" }
                    }), Encoding.UTF8, "application/json")
            };
        }
    }

    [Fact]
    public async Task Workspace_session_search_filters_by_directory_and_title_and_returns_cursor()
    {
        using var http = new HttpClient(new SearchHandler()) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);

        var page = await adapter.ReadWorkspaceSessionsAsync(
            "/repo with spaces",
            "release notes",
            null,
            TestContext.Current.CancellationToken);

        var session = Assert.Single(page.Sessions);
        Assert.Equal("ses_search", session.Id);
        Assert.Equal("/repo with spaces", session.Directory);
        Assert.Equal("next-page", page.NextCursor);
    }

    [Fact]
    public async Task Workspace_session_search_uses_cursor_for_next_page()
    {
        using var http = new HttpClient(new SearchHandler()) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);

        var page = await adapter.ReadWorkspaceSessionsAsync(
            "/repo",
            "ignored on cursor page",
            "next-page",
            TestContext.Current.CancellationToken);

        Assert.Equal("ses_next", Assert.Single(page.Sessions).Id);
        Assert.Null(page.NextCursor);
    }

    private sealed class SearchHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var json = uri.AbsolutePath switch
            {
                "/api/session" when uri.Query.Contains("directory=%2Frepo%20with%20spaces", StringComparison.OrdinalIgnoreCase) &&
                    uri.Query.Contains("search=release%20notes", StringComparison.OrdinalIgnoreCase) &&
                    uri.Query.Contains("parentID=null", StringComparison.OrdinalIgnoreCase) =>
                    """{"data":[{"id":"ses_search","title":"Release notes","location":{"directory":"/repo with spaces"},"outcome":"idle"}],"cursor":{"previous":null,"next":"next-page"}}""",
                "/api/session" when uri.Query.Contains("cursor=next-page", StringComparison.Ordinal) &&
                    uri.Query.Contains("parentID=null", StringComparison.OrdinalIgnoreCase) =>
                    """{"data":[{"id":"ses_next","title":"Older result","location":{"directory":"/repo"},"outcome":"completed"}],"cursor":{"previous":"previous-page","next":null}}""",
                "/api/session/active" => """{"data":{}}""",
                _ => throw new InvalidOperationException($"Unexpected request URI: {uri}")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
