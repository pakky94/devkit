using System.Net;
using System.Text;
using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class WorkspaceSessionSearchTests
{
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
                    uri.Query.Contains("search=release%20notes", StringComparison.OrdinalIgnoreCase) =>
                    """{"data":[{"id":"ses_search","title":"Release notes","location":{"directory":"/repo with spaces"},"outcome":"idle"}],"cursor":{"previous":null,"next":"next-page"}}""",
                "/api/session" when uri.Query.Contains("cursor=next-page", StringComparison.Ordinal) =>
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
