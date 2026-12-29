using System.Net;
using System.Text;
using Devkit.Remote;
using Microsoft.AspNetCore.WebUtilities;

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

    [Fact]
    public async Task Oversized_latest_and_older_pages_retry_without_skipping_messages()
    {
        const string firstCursor = "latest+/%=";
        const string secondCursor = "older+/%=";
        var image = new string('A', (int)Math.Ceiling(3.25 * 1024 * 1024 / 3) * 4);
        string Message(string id) => $$"""{"id":"{{id}}","type":"user","files":[{"name":"image.png","mime":"image/png","data":"{{image}}"}]}""";
        var newest = Message("msg_newest");
        var older = Message("msg_older");
        var oldest = Message("msg_oldest");
        var oversizedJson = $$"""{"data":[{{newest}},{{older}}]}""";
        var attempts = new List<(string? Cursor, string Limit)>();
        using var http = CreateBoundedClient(query =>
        {
            var parameters = QueryHelpers.ParseQuery(query);
            var cursor = parameters.TryGetValue("cursor", out var value) ? value.ToString() : null;
            var limit = parameters["limit"].ToString();
            attempts.Add((cursor, limit));
            Assert.Equal(cursor is null ? "desc" : "", parameters.GetValueOrDefault("order").ToString());
            return (cursor, limit) switch
            {
                (null, "1") => $$$"""{"data":[{{{newest}}}],"cursor":{"next":"{{{firstCursor}}}"}}""",
                (firstCursor, "1") => $$$"""{"data":[{{{older}}}],"cursor":{"next":"{{{secondCursor}}}"}}""",
                (secondCursor, "30") => $$"""{"data":[{{oldest}}]}""",
                (null or firstCursor, _) => oversizedJson,
                _ => throw new InvalidOperationException($"Unexpected pagination query: {query}")
            };
        });
        var adapter = new OpenCodeAdapter(http);
        var token = TestContext.Current.CancellationToken;

        var snapshot = await adapter.ReadAsync("ses_history", token);
        Assert.Null(snapshot.MessagesUnavailable);
        var latestMessage = Assert.Single(snapshot.Selected!.Messages);
        Assert.Equal("msg_newest", latestMessage.Id);
        Assert.Equal($"data:image/png;base64,{image}", Assert.Single(latestMessage.Images!).Url);
        Assert.Equal(firstCursor, snapshot.Selected.OlderCursor);
        var previous = await adapter.ReadOlderMessagesAsync("ses_history", snapshot.Selected.OlderCursor!, token);
        Assert.Equal("msg_older", Assert.Single(previous!.Messages).Id);
        Assert.Equal(secondCursor, previous.OlderCursor);
        var end = await adapter.ReadOlderMessagesAsync("ses_history", previous.OlderCursor!, token);
        Assert.Equal("msg_oldest", Assert.Single(end!.Messages).Id);
        Assert.Null(end.OlderCursor);
        Assert.Equal(["30", "15", "7", "3", "1"], attempts.Where(attempt => attempt.Cursor is null).Select(attempt => attempt.Limit));
        Assert.Equal(["30", "15", "7", "3", "1"], attempts.Where(attempt => attempt.Cursor == firstCursor).Select(attempt => attempt.Limit));
        Assert.Equal((secondCursor, "30"), attempts.Last());
    }

    [Fact]
    public async Task Single_message_has_bounded_headroom_and_live_snapshot_stays_available_beyond_it()
    {
        var file = new string('A', 8 * 1024 * 1024);
        var json = $$"""{"data":[{"id":"msg_image","type":"user","files":[{"mime":"image/png","data":"{{file}}"}]}]}""";
        var smallerJson = json;
        var token = TestContext.Current.CancellationToken;
        using var http = CreateBoundedClient(_ => json);
        var adapter = new OpenCodeAdapter(http);

        var snapshot = await adapter.ReadAsync("ses_history", token);
        Assert.Equal("msg_image", Assert.Single(snapshot.Selected!.Messages).Id);
        Assert.Null(snapshot.MessagesUnavailable);

        json = new string('A', 9 * 1024 * 1024 + 1);
        var oversized = await adapter.ReadAsync("ses_history", token);
        Assert.Equal("ses_history", oversized.Selected!.Session.Id);
        Assert.Empty(oversized.Selected.Messages);
        Assert.Equal(OpenCodeAdapter.OversizedMessageError, oversized.MessagesUnavailable);
        await Assert.ThrowsAsync<OpenCodeAdapter.MessagePageTooLargeException>(() =>
            adapter.ReadOlderMessagesAsync("ses_history", "older-page", token));

        json = smallerJson;
        Assert.Null((await adapter.ReadAsync("ses_history", token)).MessagesUnavailable);
    }

    private static HttpClient CreateBoundedClient(Func<string, string> message)
        => new(new HistoryHandler(message))
        {
            BaseAddress = new Uri("http://127.0.0.1:49374"),
            MaxResponseContentBufferSize = 8 * 1024 * 1024
        };

    private sealed class HistoryHandler(Func<string, string>? message = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var json = uri.AbsolutePath switch
            {
                "/api/session" => """{"data":[]}""",
                "/api/session/active" => """{"data":{}}""",
                "/api/session/ses_history" => """{"data":{"id":"ses_history","title":"History","location":{"directory":"/tmp"},"outcome":"idle"}}""",
                "/api/session/ses_history/message" when message is not null => message(uri.Query),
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
