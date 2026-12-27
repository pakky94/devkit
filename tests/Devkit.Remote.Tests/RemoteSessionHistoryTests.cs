using System.Net;
using System.Text;
using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class RemoteSessionHistoryTests
{
    [Fact]
    public async Task Selected_session_only_loads_latest_page_and_returns_older_cursor()
    {
        using var http = new HttpClient(new HistoryHandler()) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);

        var snapshot = await adapter.ReadAsync("ses_history", TestContext.Current.CancellationToken);

        Assert.Equal(["Earlier work and decisions.", "", "Latest user turn"], snapshot.Selected!.Messages.Select(message => message.Text));
        Assert.Equal("older-page", snapshot.Selected.OlderCursor);
        Assert.Equal(["assistant", "assistant", "user"], snapshot.Selected.Messages.Select(message => message.Role));
        Assert.Equal("compaction", snapshot.Selected.Messages[0].Kind);
        Assert.Equal(new TokenUsage(12_000, 600, 80, 4_000, 100), snapshot.Selected.Messages[1].Usage);
        var tool = Assert.Single(snapshot.Selected.Messages[1].Tools!);
        Assert.Equal("bash", tool.Name);
        Assert.Equal("completed", tool.Status);
        Assert.Contains("pwd", tool.Input);
        Assert.Equal("/repo", tool.Output);
    }

    [Fact]
    public async Task Older_message_page_is_loaded_only_when_requested()
    {
        using var http = new HttpClient(new HistoryHandler()) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);

        var page = await adapter.ReadOlderMessagesAsync("ses_history", "older-page", TestContext.Current.CancellationToken);

        Assert.Equal(["Older user turn", "Older assistant turn"], page!.Messages.Select(message => message.Text));
        Assert.Null(page.OlderCursor);
    }

    private sealed class HistoryHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var json = uri.AbsolutePath switch
            {
                "/api/session" => """{"data":[]}""",
                "/api/session/active" => """{"data":{}}""",
                "/api/session/ses_history" => """{"data":{"id":"ses_history","title":"History","location":{"directory":"/tmp"},"outcome":"idle"}}""",
                "/api/session/ses_history/message" when uri.Query.Contains("order=desc", StringComparison.Ordinal) =>
                    """{"data":[{"id":"msg_latest","type":"user","text":"Latest user turn"},{"id":"msg_tool","type":"assistant","tokens":{"input":12000,"output":600,"reasoning":80,"cache":{"read":4000,"write":100}},"content":[{"type":"tool","id":"call_1","name":"bash","state":{"status":"completed","input":{"command":"pwd"},"content":[{"type":"text","text":"/repo"}]}}]},{"id":"msg_compact","type":"compaction","summary":"Earlier work and decisions."}],"cursor":{"previous":null,"next":"older-page"}}""",
                "/api/session/ses_history/message" when uri.Query.Contains("cursor=older-page", StringComparison.Ordinal) =>
                    """{"data":[{"id":"msg_old_assistant","type":"assistant","content":[{"type":"text","text":"Older assistant turn"}]},{"id":"msg_old_user","type":"user","text":"Older user turn"}],"cursor":{"previous":"older-page","next":null}}""",
                "/api/session/ses_history/permission" => """{"data":[]}""",
                "/api/session/ses_history/form" => """{"data":[]}""",
                _ => throw new InvalidOperationException($"Unexpected request URI: {uri}")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
