using System.Net;
using System.Text;
using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class RemoteSessionHistoryTests
{
    [Fact]
    public async Task Selected_session_loads_all_pages_and_shows_compaction_summary()
    {
        using var http = new HttpClient(new HistoryHandler()) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);

        var snapshot = await adapter.ReadAsync("ses_history", TestContext.Current.CancellationToken);

        Assert.Equal(
            ["Older user turn", "Older assistant turn", "Compaction summary\n\nEarlier work and decisions.", "Latest user turn"],
            snapshot.Selected!.Messages.Select(message => message.Text));
        Assert.Equal(["user", "assistant", "assistant", "user"], snapshot.Selected.Messages.Select(message => message.Role));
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
                    """{"data":[{"id":"msg_latest","type":"user","text":"Latest user turn"},{"id":"msg_compact","type":"compaction","summary":"Earlier work and decisions."}],"cursor":{"previous":null,"next":"older-page"}}""",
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
