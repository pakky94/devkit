using System.Net;
using System.Text;
using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class RemoteSessionFormTests
{
    [Fact]
    public async Task Snapshot_exposes_safe_form_fields_options_and_multi_custom_flags()
    {
        using var http = new HttpClient(new FormHandler()) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var adapter = new OpenCodeAdapter(http);

        var snapshot = await adapter.ReadAsync("ses_example", TestContext.Current.CancellationToken);

        var question = Assert.Single(snapshot.Selected!.Requests, request => request.Kind == "question");
        Assert.Equal("frm_example", question.Id);
        Assert.Equal("Choose deployment", question.Title);
        Assert.Empty(question.Resources);
        Assert.Equal(3, question.Fields!.Length);
        Assert.Equal("environment", question.Fields[0].Key);
        Assert.Equal("Environment", question.Fields[0].Title);
        Assert.Equal("Pick one or more targets", question.Fields[0].Description);
        Assert.True(question.Fields[0].Required);
        Assert.True(question.Fields[0].Multiple);
        Assert.True(question.Fields[0].Custom);
        Assert.Equal(new QuestionOption("test", "Test", "Temporary environment"), question.Fields[0].Options[0]);
        Assert.Equal("region", question.Fields[1].Key);
        Assert.Equal("string", question.Fields[1].Type);
        Assert.False(question.Fields[1].Multiple);
        Assert.Null(question.Fields[1].Custom);
        Assert.Equal("conditional", question.Fields[2].Key);
        Assert.True(question.Fields[2].Hidden);
        Assert.True(question.Fields[2].When);
    }

    [Fact]
    public async Task Question_tool_fields_are_required_and_keep_native_order()
    {
        using var http = new HttpClient(new FormHandler(true)) { BaseAddress = new Uri("http://127.0.0.1:49374") };
        var snapshot = await new OpenCodeAdapter(http).ReadAsync("ses_example", TestContext.Current.CancellationToken);
        var fields = Assert.Single(snapshot.Selected!.Requests).Fields!;
        Assert.Equal(new[] { "q0", "q1" }, fields.Select(field => field.Key));
        Assert.All(fields, field => Assert.True(field.Required));
        Assert.True(fields[1].Multiple);
        Assert.True(fields[1].Custom);
    }

    private sealed class FormHandler(bool questionTool = false) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = request.RequestUri!.AbsolutePath switch
            {
                "/api/session" => """{"data":[]}""",
                "/api/session/active" => """{"data":{}}""",
                "/api/session/ses_example" => """{"data":{"id":"ses_example","title":"Session","location":{"directory":"/tmp"},"outcome":"idle"}}""",
                "/api/session/ses_example/message" => """{"data":[]}""",
                "/api/session/ses_example/permission" => """{"data":[]}""",
                "/api/session/ses_example/form" when questionTool => """{"data":[{"id":"frm_question","title":"Questions","metadata":{"kind":"question"},"fields":[{"key":"q0","type":"string","title":"First","options":[{"value":"One","label":"One"}],"custom":true},{"key":"q1","type":"multiselect","title":"Second","options":[{"value":"Two","label":"Two"}],"custom":true}]}]}""",
                "/api/session/ses_example/form" => """{"data":[{"id":"frm_example","sessionID":"ses_example","title":"Choose deployment","fields":[{"key":"environment","type":"multiselect","title":"Environment","description":"Pick one or more targets","required":true,"custom":true,"options":[{"value":"test","label":"Test","description":"Temporary environment"},{"value":"prod","label":"Production"}]},{"key":"region","type":"string","title":"Region","description":"Where should it run?"},{"key":"conditional","type":"string","hidden":true,"when":[{"key":"environment","value":"test"}]}]}]}""",
                _ => throw new InvalidOperationException($"Unexpected request path: {request.RequestUri}")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
