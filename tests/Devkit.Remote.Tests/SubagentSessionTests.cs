using System.Net;
using System.Text;
using Devkit.Remote;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Devkit.Remote.Tests;

public sealed class SubagentSessionTests
{
    [Fact]
    public async Task Selected_root_lists_children_with_live_and_outcome_status()
    {
        var handler = new ChildHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:49374") };

        var snapshot = await new OpenCodeAdapter(http).ReadAsync("ses_parent", TestContext.Current.CancellationToken);

        Assert.Equal(["ses_parent"], snapshot.Sessions.Select(session => session.Id));
        Assert.Equal(["ses_live", "ses_done"], snapshot.Children.Select(session => session.Id));
        Assert.Equal(["running", "completed"], snapshot.Children.Select(session => session.Status));
        Assert.Contains(handler.Requests, uri => uri.Contains("parentID=ses_parent", StringComparison.Ordinal));
        Assert.Contains(handler.Requests, uri => uri.Contains("parentID=null", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Selecting_a_child_returns_its_transcript_and_parent_id()
    {
        var handler = new ChildHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:49374") };

        var snapshot = await new OpenCodeAdapter(http).ReadAsync("ses_live", TestContext.Current.CancellationToken);

        Assert.False(snapshot.SelectionUnavailable);
        Assert.Equal("ses_parent", snapshot.Selected?.Session.ParentId);
        Assert.Equal("child transcript", Assert.Single(snapshot.Selected!.Messages).Text);
        Assert.Equal(["ses_parent"], snapshot.Sessions.Select(session => session.Id));
    }

    [Fact]
    public async Task Child_session_action_endpoint_rejects_prompt_before_forwarding()
    {
        var handler = new ChildHandler();
        using var openCode = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new OpenCodeAdapter(openCode));
        builder.Services.AddSingleton<ISessionComposerProvider>(services => services.GetRequiredService<OpenCodeAdapter>());
        await using var app = builder.Build();
        app.MapSessionActionEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            using var request = new HttpRequestMessage(HttpMethod.Post, "/remote/v1/sessions/ses_live/prompt")
            {
                Content = new StringContent("""{"text":"do this"}""", Encoding.UTF8, "application/json")
            };
            request.Headers.Add("Origin", address);

            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.DoesNotContain(handler.Requests, uri => uri.Contains("/prompt", StringComparison.Ordinal));
        }
        finally { await app.StopAsync(TestContext.Current.CancellationToken); }
    }

    [Theory]
    [InlineData("network", HttpStatusCode.ServiceUnavailable)]
    [InlineData("malformed", HttpStatusCode.BadGateway)]
    public async Task Child_validation_upstream_failures_return_controlled_gateway_status(
        string failure, HttpStatusCode expectedStatus)
    {
        var handler = new ChildHandler(failure);
        using var openCode = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new OpenCodeAdapter(openCode));
        builder.Services.AddSingleton<ISessionComposerProvider>(services => services.GetRequiredService<OpenCodeAdapter>());
        await using var app = builder.Build();
        app.MapSessionActionEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            using var request = new HttpRequestMessage(HttpMethod.Post, "/remote/v1/sessions/ses_live/prompt")
            {
                Content = new StringContent("""{"text":"do this"}""", Encoding.UTF8, "application/json")
            };
            request.Headers.Add("Origin", address);

            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

            Assert.Equal(expectedStatus, response.StatusCode);
            Assert.DoesNotContain(handler.Requests, uri => uri.Contains("/prompt", StringComparison.Ordinal));
        }
        finally { await app.StopAsync(TestContext.Current.CancellationToken); }
    }

    [Fact]
    public async Task Child_list_timeout_keeps_parent_transcript_and_reports_children_unavailable()
    {
        using var http = new HttpClient(new TimeoutChildListHandler())
        {
            BaseAddress = new Uri("http://127.0.0.1:49374"),
            Timeout = TimeSpan.FromMilliseconds(30)
        };

        var snapshot = await new OpenCodeAdapter(http).ReadAsync("ses_parent", TestContext.Current.CancellationToken);

        Assert.NotNull(snapshot.Selected);
        Assert.Equal("parent transcript", Assert.Single(snapshot.Selected.Messages).Text);
        Assert.Empty(snapshot.Children);
        Assert.True(snapshot.ChildrenUnavailable);
    }

    [Fact]
    public async Task Malformed_child_record_keeps_parent_usable_and_marks_children_unavailable()
    {
        using var http = new HttpClient(new ChildHandler(malformedChildren: true))
        {
            BaseAddress = new Uri("http://127.0.0.1:49374")
        };

        var snapshot = await new OpenCodeAdapter(http).ReadAsync("ses_parent", TestContext.Current.CancellationToken);

        Assert.NotNull(snapshot.Selected);
        Assert.Equal("Parent", snapshot.Selected.Session.Title);
        Assert.Empty(snapshot.Children);
        Assert.True(snapshot.ChildrenUnavailable);
    }

    [Fact]
    public async Task Malformed_root_list_record_is_skipped_without_taking_down_snapshot()
    {
        using var http = new HttpClient(new ChildHandler(malformedRoot: true))
        {
            BaseAddress = new Uri("http://127.0.0.1:49374")
        };

        var snapshot = await new OpenCodeAdapter(http).ReadAsync(null, TestContext.Current.CancellationToken);

        Assert.Equal(["ses_parent"], snapshot.Sessions.Select(session => session.Id));
    }

    private sealed class ChildHandler(string? failure = null, bool malformedChildren = false, bool malformedRoot = false) : HttpMessageHandler
    {
        internal List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            Requests.Add(uri.PathAndQuery);
            var json = uri.AbsolutePath switch
            {
                "/api/session" when uri.Query.Contains("parentID=ses_parent", StringComparison.Ordinal) && malformedChildren =>
                    """{"data":[{"id":"ses_bad","title":"Bad child","parentID":"ses_parent","location":null,"outcome":"idle"}]}""",
                "/api/session" when uri.Query.Contains("parentID=ses_parent", StringComparison.Ordinal) =>
                    """{"data":[{"id":"ses_live","title":"Research","parentID":"ses_parent","location":{"directory":"/repo"},"outcome":"idle"},{"id":"ses_done","title":"Tests","parentID":"ses_parent","location":{"directory":"/repo"},"outcome":"completed"}]}""",
                "/api/session" when malformedRoot =>
                    """{"data":[{"id":"ses_parent","title":"Parent","location":{"directory":"/repo"},"outcome":"idle"},{"id":"","title":"Bad root","location":null,"outcome":"idle"}]}""",
                "/api/session" => """{"data":[{"id":"ses_parent","title":"Parent","location":{"directory":"/repo"},"outcome":"idle"},{"id":"ses_live","title":"Research","parentID":"ses_parent","location":{"directory":"/repo"},"outcome":"idle"}]}""",
                "/api/session/active" => """{"data":{"ses_live":{}}}""",
                "/api/session/ses_parent" => """{"data":{"id":"ses_parent","title":"Parent","location":{"directory":"/repo"},"outcome":"idle"}}""",
                "/api/session/ses_parent/message" => """{"data":[]}""",
                "/api/session/ses_parent/permission" or "/api/session/ses_parent/form" => """{"data":[]}""",
                "/api/session/ses_live" => """{"data":{"id":"ses_live","title":"Research","parentID":"ses_parent","location":{"directory":"/repo"},"outcome":"idle"}}""",
                "/api/session/ses_live/message" => """{"data":[{"id":"msg","type":"assistant","content":[{"type":"text","text":"child transcript"}]}]}""",
                "/api/session/ses_live/permission" or "/api/session/ses_live/form" => """{"data":[]}""",
                _ => throw new InvalidOperationException($"Unexpected request URI: {uri}")
            };
            if (uri.AbsolutePath == "/api/session/ses_live" && failure == "network")
                throw new HttpRequestException("Upstream unavailable.");
            if (uri.AbsolutePath == "/api/session/ses_live" && failure == "malformed")
                json = """{"data":{"id":""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class TimeoutChildListHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.Query.Contains("parentID=ses_parent", StringComparison.Ordinal))
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            var json = uri.AbsolutePath switch
            {
                "/api/session" => """{"data":[{"id":"ses_parent","title":"Parent","location":{"directory":"/repo"},"outcome":"idle"}]}""",
                "/api/session/active" => """{"data":{}}""",
                "/api/session/ses_parent" => """{"data":{"id":"ses_parent","title":"Parent","location":{"directory":"/repo"},"outcome":"idle"}}""",
                "/api/session/ses_parent/message" => """{"data":[{"id":"msg","type":"assistant","content":[{"type":"text","text":"parent transcript"}]}]}""",
                "/api/session/ses_parent/permission" or "/api/session/ses_parent/form" => """{"data":[]}""",
                _ => throw new InvalidOperationException($"Unexpected request URI: {uri}")
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }
}
