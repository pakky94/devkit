using System.Net;
using System.Text;
using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class RemoteSessionComposerTests
{
    [Fact]
    public async Task Composer_options_are_loaded_for_the_session_directory_and_hide_non_primary_agents()
    {
        var requests = new List<string>();
        using var http = new HttpClient(new ComposerHandler(requests)) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);

        var options = await adapter.ReadComposerOptionsAsync("ses_example", TestContext.Current.CancellationToken);

        var model = Assert.Single(options!.Models);
        Assert.Equal("openai/gpt-test", model.Id);
        Assert.Equal("gpt-test", model.ModelId);
        Assert.Equal(128_000, model.ContextLimit);
        Assert.Equal(["low", "high"], model.Variants);
        Assert.Equal(["build"], options.Agents.Select(agent => agent.Id));
        Assert.Contains("/api/model?location%5Bdirectory%5D=%2Frepo", requests);
        Assert.Contains("/api/agent?location%5Bdirectory%5D=%2Frepo", requests);
    }

    [Fact]
    public async Task Context_usage_maps_window_and_last_reply_cache_counts()
    {
        using var http = new HttpClient(new ComposerHandler([])) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);

        var usage = await adapter.ReadContextUsageAsync("ses_example", TestContext.Current.CancellationToken);

        Assert.Equal(new SessionContextUsage(45_000, 128_000, 18_000, 12_000, 500), usage);
    }

    private sealed class ComposerHandler(List<string> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            requests.Add(uri.PathAndQuery);
            var json = uri.AbsolutePath switch
            {
                "/api/session/ses_example" =>
                    """{"data":{"id":"ses_example","title":"Test","location":{"directory":"/repo"},"outcome":"idle"}}""",
                "/api/model" =>
                    """{"data":[{"id":"openai/gpt-test","modelID":"gpt-test","providerID":"openai","name":"GPT Test","enabled":true,"limit":{"context":128000,"output":8192},"variants":[{"id":"low"},{"id":"high"}]}]}""",
                "/api/agent" =>
                    """{"data":[{"id":"build","name":"Build","mode":"primary","hidden":false},{"id":"research","name":"Research","mode":"subagent","hidden":false}]}""",
                "/api/experimental/session/ses_example/context/usage" =>
                    """{"data":{"window":{"measured":45000,"limit":128000},"cache":{"last":{"input":18000,"cacheRead":12000,"cacheWrite":500}}}}""",
                _ => throw new InvalidOperationException($"Unexpected request URI: {uri}")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
