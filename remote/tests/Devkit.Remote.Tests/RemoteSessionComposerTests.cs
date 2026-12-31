using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Devkit.Remote;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Devkit.Remote.Tests;

public sealed class RemoteSessionComposerTests
{
    [Fact]
    public async Task Prompt_forwards_file_attachments_using_the_OpenCode_files_schema()
    {
        var handler = new ComposerHandler([]) { EchoPrompt = true };
        using var openCode = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://127.0.0.1:49374"),
            MaxResponseContentBufferSize = 64 * 1024,
        };
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = 64 * 1024;
            options.Listen(IPAddress.Loopback, 0);
        });
        builder.Services.AddSingleton(new OpenCodeAdapter(openCode));
        builder.Services.AddSingleton<ISessionComposerProvider>(services => services.GetRequiredService<OpenCodeAdapter>());
        await using var app = builder.Build();
        app.MapSessionActionEndpoints();
        var token = TestContext.Current.CancellationToken;
        await app.StartAsync(token);
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Add("Origin", address);

        const string promptUrl = "/remote/v1/sessions/ses_example/prompt";
        var uri = "data:image/png;base64," + new string('A', 128 * 1024);
        using var response = await client.PostAsJsonAsync(promptUrl,
            new { text = "describe this", messageId = "msg_first_prompt", files = new[] { new { uri, name = "shot.png" } } }, token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var body = JsonDocument.Parse(Assert.IsType<string>(handler.PromptBody));
        Assert.Equal("describe this", body.RootElement.GetProperty("text").GetString());
        Assert.Equal("msg_first_prompt", body.RootElement.GetProperty("id").GetString());
        var file = Assert.Single(body.RootElement.GetProperty("files").EnumerateArray());
        Assert.Equal(uri, file.GetProperty("uri").GetString());
        Assert.Equal("shot.png", file.GetProperty("name").GetString());

        using var oversized = await client.PostAsJsonAsync(promptUrl,
            new { files = new[] { new { uri = "data:image/png;base64," + new string('A', 8 * 1024 * 1024) } } }, token);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Composer_options_retry_empty_catalogs_for_the_session_directory(bool modelsCold, bool agentsCold)
    {
        var requests = new List<string>();
        using var http = new HttpClient(new ComposerHandler(requests, modelsCold, agentsCold))
            { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);

        var options = await adapter.ReadComposerOptionsAsync("ses_example", TestContext.Current.CancellationToken);

        var model = Assert.Single(options!.Models);
        Assert.Equal("openai/gpt-test", model.Id);
        Assert.Equal("gpt-test", model.ModelId);
        Assert.Equal(128_000, model.ContextLimit);
        Assert.Equal(["low", "high"], model.Variants);
        Assert.Equal(["build", "plan"], options.Agents.Select(agent => agent.Id));
        Assert.Equal(new ModelSelection("openai/gpt-test", "openai"), options.DefaultModel);
        Assert.Equal("plan", options.DefaultAgent);
        Assert.Equal(modelsCold ? 2 : 1, requests.Count(path => path == "/api/model?location%5Bdirectory%5D=%2Frepo"));
        Assert.Equal(agentsCold ? 2 : 1, requests.Count(path => path == "/api/agent?location%5Bdirectory%5D=%2Frepo"));
        Assert.Contains("/api/model/default?location%5Bdirectory%5D=%2Frepo", requests);
        Assert.Contains("/api/config?location%5Bdirectory%5D=%2Frepo", requests);
    }

    [Fact]
    public async Task Composer_discovers_and_invokes_commands_and_skills_in_the_session_checkout()
    {
        var requests = new List<string>();
        var handler = new ComposerHandler(requests);
        using var openCode = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new OpenCodeAdapter(openCode));
        builder.Services.AddSingleton<ISessionComposerProvider>(services => services.GetRequiredService<OpenCodeAdapter>());
        await using var app = builder.Build();
        app.MapSessionActionEndpoints();
        var token = TestContext.Current.CancellationToken;
        await app.StartAsync(token);
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Add("Origin", address);
        const string sessionUrl = "/remote/v1/sessions/ses_example";

        using var suggestions = await client.GetAsync(sessionUrl + "/composer-suggestions?trigger=%2F", token);
        suggestions.EnsureSuccessStatusCode();
        var command = Assert.Single((await suggestions.Content.ReadFromJsonAsync<ComposerSuggestion[]>(token))!);
        Assert.Equal("/team/review", command.InsertText);
        Assert.Equal("Review changes", command.Description);

        using var skillSuggestions = await client.GetAsync(sessionUrl + "/composer-suggestions?trigger=%40", token);
        skillSuggestions.EnsureSuccessStatusCode();
        var skill = Assert.Single((await skillSuggestions.Content.ReadFromJsonAsync<ComposerSuggestion[]>(token))!);
        Assert.Equal("@team:release", skill.InsertText);

        using var sent = await client.PostAsJsonAsync(sessionUrl + "/prompt",
            new { text = "/team/review src/app.ts @team:release", files = new[] { new { uri = "data:image/png;base64,AAAA", name = "shot.png" } } }, token);
        Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        using var commandBody = JsonDocument.Parse(Assert.IsType<string>(handler.CommandBody));
        Assert.Equal("team/review", commandBody.RootElement.GetProperty("name").GetString());
        Assert.Equal("src/app.ts @team:release", commandBody.RootElement.GetProperty("text").GetString());
        Assert.Single(commandBody.RootElement.GetProperty("files").EnumerateArray());
        Assert.Equal("team:release", Assert.Single(commandBody.RootElement.GetProperty("skills").EnumerateArray()).GetProperty("id").GetString());

        const string text = "🚀 Use (@team:release), but leave @unknown and user@team:release alone.";
        using var prompted = await client.PostAsJsonAsync(sessionUrl + "/prompt", new { text }, token);
        Assert.Equal(HttpStatusCode.NoContent, prompted.StatusCode);
        using var promptBody = JsonDocument.Parse(Assert.IsType<string>(handler.PromptBody));
        Assert.Equal(text, promptBody.RootElement.GetProperty("text").GetString());
        var mention = Assert.Single(promptBody.RootElement.GetProperty("skills").EnumerateArray()).GetProperty("mention");
        var start = mention.GetProperty("start").GetInt32();
        var end = mention.GetProperty("end").GetInt32();
        Assert.Equal("@team:release", text[start..end]);
        Assert.Equal("@team:release", mention.GetProperty("text").GetString());
        Assert.Contains("/api/command?location%5Bdirectory%5D=%2Frepo", requests);
        Assert.Contains("/api/skill?location%5Bdirectory%5D=%2Frepo", requests);

        using var unmatched = await client.PostAsJsonAsync(sessionUrl + "/prompt", new { text = "/usr/bin" }, token);
        Assert.Equal(HttpStatusCode.NoContent, unmatched.StatusCode);
        using var unmatchedBody = JsonDocument.Parse(Assert.IsType<string>(handler.PromptBody));
        Assert.Equal("/usr/bin", unmatchedBody.RootElement.GetProperty("text").GetString());
        Assert.Single(requests, path => path == "/api/session/ses_example/command");
    }

    [Fact]
    public async Task Missing_catalogs_do_not_stop_plain_prompts()
    {
        var requests = new List<string>();
        var handler = new ComposerHandler(requests) { CatalogsUnavailable = true };
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);
        var token = TestContext.Current.CancellationToken;

        Assert.Null(await adapter.ReadSuggestionsAsync("/repo", "/", token));
        using var response = await adapter.SendPromptAsync("ses_example", "/repo", "/team/review @team:release", [], token);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var prompt = JsonDocument.Parse(Assert.IsType<string>(handler.PromptBody));
        Assert.Equal("/team/review @team:release", prompt.RootElement.GetProperty("text").GetString());
        Assert.False(prompt.RootElement.TryGetProperty("skills", out _));
        Assert.Null(handler.CommandBody);
    }

    [Fact]
    public async Task Context_usage_maps_window_and_last_reply_cache_counts()
    {
        using var http = new HttpClient(new ComposerHandler([])) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);

        var usage = await adapter.ReadContextUsageAsync("ses_example", TestContext.Current.CancellationToken);

        Assert.Equal(new SessionContextUsage(45_000, 128_000, 18_000, 12_000, 500), usage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("high")]
    public async Task Model_switch_forwards_optional_variant_and_returns_no_content(string? variant)
    {
        var token = TestContext.Current.CancellationToken;
        var handler = new ComposerHandler([]);
        using var openCode = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new OpenCodeAdapter(openCode));
        builder.Services.AddSingleton<ISessionComposerProvider>(services => services.GetRequiredService<OpenCodeAdapter>());
        await using var app = builder.Build();
        app.MapSessionActionEndpoints();
        await app.StartAsync(token);
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Add("Origin", address);

        using var response = await client.PostAsJsonAsync("/remote/v1/sessions/ses_example/model",
            new { id = "gpt-test", providerId = "openai", variant }, token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(token));
        using var body = JsonDocument.Parse(Assert.IsType<string>(handler.ModelSwitchBody));
        var model = body.RootElement.GetProperty("model");
        Assert.Equal("gpt-test", model.GetProperty("id").GetString());
        Assert.Equal("openai", model.GetProperty("providerID").GetString());
        Assert.Equal(variant is not null, model.TryGetProperty("variant", out var actualVariant));
        if (variant is not null)
            Assert.Equal(variant, actualVariant.GetString());
    }

    private sealed class ComposerHandler(List<string> requests, bool modelsCold = false, bool agentsCold = false) : HttpMessageHandler
    {
        private int modelRequests;
        private int agentRequests;

        internal string? ModelSwitchBody { get; private set; }
        internal string? PromptBody { get; private set; }
        internal string? CommandBody { get; private set; }
        internal bool CatalogsUnavailable { get; init; }
        internal bool EchoPrompt { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            lock (requests) requests.Add(uri.PathAndQuery);
            if (uri.AbsolutePath == "/api/session/ses_example/model")
            {
                ModelSwitchBody = await request.Content!.ReadAsStringAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            if (uri.AbsolutePath == "/api/session/ses_example/prompt")
            {
                PromptBody = await request.Content!.ReadAsStringAsync(cancellationToken);
                if (EchoPrompt)
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(PromptBody, Encoding.UTF8, "application/json"),
                    };
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            if (uri.AbsolutePath == "/api/session/ses_example/command")
            {
                CommandBody = await request.Content!.ReadAsStringAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            if (CatalogsUnavailable && uri.AbsolutePath is "/api/command" or "/api/skill")
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            var json = uri.AbsolutePath switch
            {
                "/api/session/ses_example" =>
                    """{"data":{"id":"ses_example","title":"Test","location":{"directory":"/repo"},"outcome":"idle"}}""",
                "/api/model" when modelsCold && Interlocked.Increment(ref modelRequests) == 1 =>
                    """{"data":[]}""",
                "/api/model" =>
                    """{"data":[{"id":"openai/gpt-test","modelID":"gpt-test","providerID":"openai","name":"GPT Test","enabled":true,"limit":{"context":128000,"output":8192},"variants":[{"id":"low"},{"id":"high"}]}]}""",
                "/api/model/default" =>
                    """{"data":{"id":"openai/gpt-test","providerID":"openai"}}""",
                "/api/agent" when agentsCold && Interlocked.Increment(ref agentRequests) == 1 =>
                    """{"data":[{"id":"research","name":"Research","mode":"subagent","hidden":false}]}""",
                "/api/agent" =>
                    """{"data":[{"id":"build","name":"Build","mode":"primary","hidden":false},{"id":"research","name":"Research","mode":"subagent","hidden":false},{"id":"plan","name":"Plan","mode":"primary","hidden":false}]}""",
                "/api/config" =>
                    """[{"type":"document","info":{"default_agent":"build"}},{"type":"document","info":{"default_agent":"plan"}},{"type":"directory"}]""",
                "/api/command" => """{"data":[{"name":"team/review","description":"Review changes"}]}""",
                "/api/skill" => """{"data":[{"id":"team:release","name":"Team Release","description":"Prepare a release"}]}""",
                "/api/experimental/session/ses_example/context/usage" =>
                    """{"data":{"window":{"measured":45000,"limit":128000},"cache":{"last":{"input":18000,"cacheRead":12000,"cacheWrite":500}}}}""",
                _ => throw new InvalidOperationException($"Unexpected request URI: {uri}")
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }
}
