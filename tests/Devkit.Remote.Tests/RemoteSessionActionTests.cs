using System.Net;
using System.Text.Json;
using Devkit.Remote;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Devkit.Remote.Tests;

public sealed class RemoteSessionActionTests
{
    [Theory]
    [InlineData(false, HttpStatusCode.NoContent)]
    [InlineData(true, HttpStatusCode.NotFound)]
    public async Task Reject_question_cancels_the_form_only_for_root_sessions(bool child, HttpStatusCode expected)
    {
        var actions = new List<(HttpMethod Method, string Path)>();
        using var upstream = new HttpClient(new CaptureHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            actions.Add((request.Method, path));
            if (request.Method == HttpMethod.Get)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                    child ? """{"data":{"id":"ses_example","location":{"directory":"/tmp"},"parentID":"ses_parent"}}""" :
                            """{"data":{"id":"ses_example","location":{"directory":"/tmp"}}}""",
                    System.Text.Encoding.UTF8, "application/json") };
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        })) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new OpenCodeAdapter(upstream));
        builder.Services.AddSingleton<ISessionComposerProvider>(services => services.GetRequiredService<OpenCodeAdapter>());
        await using var app = builder.Build();
        app.MapSessionActionEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            using var request = new HttpRequestMessage(HttpMethod.Post, "/remote/v1/sessions/ses_example/question/frm_1/reject");
            request.Headers.Add("Origin", address);
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.Equal(expected, response.StatusCode);
            Assert.Equal(child ? 0 : 1, actions.Count(action => action == (HttpMethod.Delete, "/api/session/ses_example/form/frm_1")));
        }
        finally { await app.StopAsync(TestContext.Current.CancellationToken); }
    }

    [Theory]
    [InlineData("prompt", "{\"text\":\"continue\"}")]
    [InlineData("interrupt", null)]
    [InlineData("permission/perm1/reply", "{\"decision\":\"once\",\"message\":\"approved\"}")]
    [InlineData("form/question1/reply", "{\"answer\":{\"environment\":[\"test\",\"custom\"],\"region\":\"west\"}}")]
    public async Task Adapter_forwards_actions_to_the_v2_session_route(string suffix, string? json)
    {
        HttpRequestMessage? captured = null;
        string? capturedBody = null;
        using var http = new HttpClient(new CaptureHandler(request =>
        {
            captured = request;
            capturedBody = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        })) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);
        object? body = json is null ? null : JsonDocument.Parse(json).RootElement;

        using var response = await adapter.SendActionAsync("ses_example", suffix, HttpMethod.Post, body, TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, captured!.Method);
        Assert.Equal($"/api/session/ses_example/{suffix}", captured.RequestUri!.AbsolutePath);
        Assert.Equal(json, capturedBody);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Conflict)]
    public async Task Adapter_preserves_not_found_and_conflict_statuses(HttpStatusCode status)
    {
        using var http = new HttpClient(new CaptureHandler(_ => new HttpResponseMessage(status)))
        { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            adapter.SendActionAsync("ses_example", "form/question1/reply", HttpMethod.Post, new { answer = new { environment = new[] { "test", "custom" }, region = "west" } }, TestContext.Current.CancellationToken));

        Assert.Equal(status, error.StatusCode);
    }

    private sealed class CaptureHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
