using System.Net;
using System.Text.Json;
using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class RemoteSessionActionTests
{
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
