using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Devkit.Remote;

public static class SessionActionEndpoints
{
    private const string OlderMessagesEndpoint = "SessionOlderMessages";
    internal const int MaxPromptRequestBytes = 8 * 1024 * 1024;
    private static readonly object SessionDirectory = new();

    public static void MapSessionActionEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/remote/v1/sessions")
            .AddEndpointFilter(async (EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
            {
                if (!BrowserOrigin.IsSameOriginMutation(context.HttpContext.Request))
                    return (object)Results.StatusCode(StatusCodes.Status403Forbidden);
                if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName != OlderMessagesEndpoint &&
                    context.HttpContext.Request.RouteValues.TryGetValue("sessionId", out var value) && value is string sessionId)
                {
                    try
                    {
                        var scope = await context.HttpContext.RequestServices.GetRequiredService<OpenCodeAdapter>()
                            .ReadSessionScopeAsync(sessionId, context.HttpContext.RequestAborted);
                        if (scope.IsChild)
                            return Results.NotFound(new { error = "Session not found." });
                        context.HttpContext.Items[SessionDirectory] = scope.Directory;
                    }
                    catch (HttpRequestException error)
                    {
                        var status = error.StatusCode is null or HttpStatusCode.ServiceUnavailable
                            ? StatusCodes.Status503ServiceUnavailable
                            : StatusCodes.Status502BadGateway;
                        return Results.Problem("Could not verify the OpenCode session.", statusCode: status);
                    }
                    catch (JsonException)
                    {
                        return Results.Problem("OpenCode returned invalid session data.", statusCode: StatusCodes.Status502BadGateway);
                    }
                    catch (NotSupportedException)
                    {
                        return Results.Problem("OpenCode returned unsupported session data.", statusCode: StatusCodes.Status502BadGateway);
                    }
                    catch (OperationCanceledException) when (!context.HttpContext.RequestAborted.IsCancellationRequested)
                    {
                        return Results.Problem("OpenCode did not respond before session verification timed out.", statusCode: StatusCodes.Status504GatewayTimeout);
                    }
                }
                return await next(context);
            });

        api.MapPost("/{sessionId}/prompt", async (string sessionId, PromptRequest request, HttpContext context,
            ISessionComposerProvider provider, CancellationToken token) =>
            !ValidSessionId(sessionId) || request.MessageId is { } id &&
                (!id.StartsWith("msg_", StringComparison.Ordinal) || !ValidRequestId(id))
                ? Results.BadRequest(new { error = "Invalid session or message ID." }) :
            string.IsNullOrWhiteSpace(request.Text) && (request.Files is null || request.Files.Count == 0) || request.Text?.Length > 16_000 ||
            request.Files is { Count: > 10 } || request.Files?.Any(file =>
                file is null || string.IsNullOrWhiteSpace(file.Uri) ||
                !file.Uri.StartsWith("data:", StringComparison.Ordinal) ||
                file.Name is { Length: > 512 }) == true
                ? Results.BadRequest(new { error = "Prompt must contain text or up to 10 valid attachments within size limits." })
                : await Forward(() => provider.SendPromptAsync(sessionId, context.Items[SessionDirectory] as string,
                     request.Text ?? "", request.Files, token, request.MessageId), token, acknowledgeOnly: true))
            .WithMetadata(new RequestSizeLimitAttribute(MaxPromptRequestBytes));

        api.MapGet("/{sessionId}/composer-suggestions", async (string sessionId, string trigger, HttpContext context,
            ISessionComposerProvider provider, CancellationToken token) =>
        {
            if (!ValidSessionId(sessionId) || !provider.CompletionRules.Any(rule => rule.Trigger == trigger))
                return Results.BadRequest(new { error = "Invalid session ID or completion trigger." });
            if (context.Items[SessionDirectory] is not string directory)
                return Results.NotFound(new { error = "Session not found." });

            var suggestions = await provider.ReadSuggestionsAsync(directory, trigger, token);
            return suggestions is null
                ? Results.Problem("Suggestions are unavailable for this session.", statusCode: StatusCodes.Status503ServiceUnavailable)
                : Results.Ok(suggestions);
        });

        api.MapGet("/{sessionId}/composer-options", async (string sessionId, OpenCodeAdapter adapter, CancellationToken token) =>
        {
            if (!ValidSessionId(sessionId))
                return Results.BadRequest(new { error = "Invalid session ID." });
            try
            {
                var options = await adapter.ReadComposerOptionsAsync(sessionId, token);
                return options is null ? Results.NotFound(new { error = "Session not found." }) : Results.Ok(options);
            }
            catch (HttpRequestException)
            {
                return Results.Problem("Could not load models and agents from OpenCode.", statusCode: StatusCodes.Status502BadGateway);
            }
            catch (JsonException)
            {
                return Results.Problem("OpenCode returned invalid model or agent data.", statusCode: StatusCodes.Status502BadGateway);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return Results.Problem("OpenCode did not respond before composer options timed out.", statusCode: StatusCodes.Status504GatewayTimeout);
            }
        });

        api.MapGet("/{sessionId}/context", async (string sessionId, OpenCodeAdapter adapter, CancellationToken token) =>
        {
            if (!ValidSessionId(sessionId))
                return Results.BadRequest(new { error = "Invalid session ID." });
            try
            {
                var usage = await adapter.ReadContextUsageAsync(sessionId, token);
                return usage is null ? Results.NotFound(new { error = "Context usage is unavailable." }) : Results.Ok(usage);
            }
            catch (HttpRequestException)
            {
                return Results.Problem("Could not load context usage from OpenCode.", statusCode: StatusCodes.Status502BadGateway);
            }
            catch (JsonException)
            {
                return Results.Problem("OpenCode returned invalid context usage.", statusCode: StatusCodes.Status502BadGateway);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return Results.Problem("OpenCode did not respond before context usage timed out.", statusCode: StatusCodes.Status504GatewayTimeout);
            }
        });

        api.MapPost("/{sessionId}/model", async (string sessionId, ModelSelectionRequest request, OpenCodeAdapter adapter, CancellationToken token) =>
            !ValidSessionId(sessionId) || !ValidOptionId(request.Id) || !ValidOptionId(request.ProviderId) ||
            request.Variant is not null && !ValidOptionId(request.Variant)
                ? Results.BadRequest(new { error = "Model, provider, or variant selection is invalid." })
                : await Forward(adapter, sessionId, "model", HttpMethod.Post,
                     new { model = new NativeModelSelection(request.Id, request.ProviderId, request.Variant) }, token));

        api.MapPost("/{sessionId}/agent", async (string sessionId, AgentSelectionRequest request, OpenCodeAdapter adapter, CancellationToken token) =>
            !ValidSessionId(sessionId) || !ValidOptionId(request.Agent)
                ? Results.BadRequest(new { error = "Agent selection is invalid." })
                : await Forward(adapter, sessionId, "agent", HttpMethod.Post, new { agent = request.Agent }, token));

        api.MapPost("/{sessionId}/interrupt", async (string sessionId, OpenCodeAdapter adapter, CancellationToken token) =>
            !ValidSessionId(sessionId) ? Results.BadRequest(new { error = "Invalid session ID." }) :
            await Forward(adapter, sessionId, "interrupt", HttpMethod.Post, null, token));

        api.MapPost("/{sessionId}/permission/{requestId}/reply", async (string sessionId, string requestId, PermissionReply request, OpenCodeAdapter adapter, CancellationToken token) =>
            !ValidSessionId(sessionId) || !ValidRequestId(requestId) ? Results.BadRequest(new { error = "Invalid session or request ID." }) :
            request.Reply is not ("once" or "always" or "reject") ? Results.BadRequest(new { error = "Reply must be once, always, or reject." }) :
            request.Message?.Length > 2000 ? Results.BadRequest(new { error = "Permission message must not exceed 2000 characters." }) :
            await Forward(adapter, sessionId, $"permission/{Uri.EscapeDataString(requestId)}/reply", HttpMethod.Post, new { decision = request.Reply, message = request.Message }, token));

        api.MapPost("/{sessionId}/question/{requestId}/reply", async (string sessionId, string requestId, QuestionReply request, OpenCodeAdapter adapter, CancellationToken token) =>
            !ValidSessionId(sessionId) || !ValidRequestId(requestId) ? Results.BadRequest(new { error = "Invalid session or request ID." }) :
            request.Answer is null || request.Answer.Count is < 1 or > 64 || request.Answer.Keys.Any(key => !ValidAnswerKey(key)) ||
            request.Answer.Values.Any(value => value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Array)) ||
            request.Answer.Values.Sum(AnswerSize) > 4096
                ? Results.BadRequest(new { error = "Answer must contain 1–64 safe field keys and at most 4096 characters." })
                : await Forward(adapter, sessionId, $"form/{Uri.EscapeDataString(requestId)}/reply", HttpMethod.Post, new { answer = request.Answer }, token));

        api.MapPost("/{sessionId}/question/{requestId}/reject", async (string sessionId, string requestId, OpenCodeAdapter adapter, CancellationToken token) =>
            !ValidSessionId(sessionId) || !ValidRequestId(requestId) ? Results.BadRequest(new { error = "Invalid session or request ID." }) :
            await Forward(adapter, sessionId, $"form/{Uri.EscapeDataString(requestId)}", HttpMethod.Delete, null, token));

        api.MapGet("/{sessionId}/messages", async (string sessionId, string? cursor, OpenCodeAdapter adapter, CancellationToken token) =>
        {
            if (!ValidSessionId(sessionId))
                return Results.BadRequest(new { error = "Invalid session ID." });
            if (string.IsNullOrWhiteSpace(cursor) || cursor.Length > 8192)
                return Results.BadRequest(new { error = "A valid message cursor is required." });
            try
            {
                var page = await adapter.ReadOlderMessagesAsync(sessionId, cursor, token);
                return page is null
                    ? Results.NotFound(new { error = "Session not found." })
                    : Results.Ok(page);
            }
            catch (OpenCodeAdapter.MessagePageTooLargeException error)
            {
                return Results.Problem(error.Message, statusCode: StatusCodes.Status502BadGateway);
            }
            catch (HttpRequestException)
            {
                return Results.Problem("Could not load older session messages.", statusCode: StatusCodes.Status502BadGateway);
            }
            catch (JsonException)
            {
                return Results.Problem("OpenCode returned invalid session messages.", statusCode: StatusCodes.Status502BadGateway);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return Results.Problem("OpenCode did not respond before older messages timed out.", statusCode: StatusCodes.Status504GatewayTimeout);
            }
        }).WithName(OlderMessagesEndpoint);
    }

    private static Task<IResult> Forward(OpenCodeAdapter adapter, string sessionId, string suffix, HttpMethod method, object? body, CancellationToken token) =>
        Forward(() => adapter.SendActionAsync(sessionId, suffix, method, body, token), token);

    private static async Task<IResult> Forward(Func<Task<HttpResponseMessage>> send, CancellationToken token, bool acknowledgeOnly = false)
    {
        try
        {
            using var response = await send();
            if (acknowledgeOnly || response.StatusCode == HttpStatusCode.NoContent)
                return Results.NoContent();
            var content = await response.Content.ReadAsStringAsync(token);
            if (content.Length > 64 * 1024) return Results.Problem("OpenCode response exceeded the size limit.", statusCode: 502);
            return Results.Content(content, response.Content.Headers.ContentType?.ToString() ?? "application/json", statusCode: (int)response.StatusCode);
        }
        catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict)
        {
            return Results.Problem(statusCode: (int)error.StatusCode.Value, title: error.StatusCode == HttpStatusCode.Conflict ? "Request already resolved or session is busy." : "Session or request not found.");
        }
        catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return Results.Problem("OpenCode rejected the request.", statusCode: (int)error.StatusCode.Value);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.UnsupportedMediaType)
        {
            return Results.Problem("The harness does not support one or more attachments for this request.",
                statusCode: StatusCodes.Status415UnsupportedMediaType);
        }
        catch (HttpRequestException error) when (error.StatusCode is { } status && (int)status is >= 400 and < 500)
        {
            return Results.Problem("OpenCode rejected the session action.", statusCode: (int)status);
        }
        catch (HttpRequestException error) when ((int?)error.StatusCode >= 500)
        {
            var status = error.StatusCode == HttpStatusCode.ServiceUnavailable
                ? StatusCodes.Status503ServiceUnavailable
                : StatusCodes.Status502BadGateway;
            return Results.Problem("OpenCode failed while applying the session action.", statusCode: status);
        }
        catch (HttpRequestException)
        {
            return Results.Problem("Could not reach OpenCode while applying the session action.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return Results.Problem("OpenCode did not respond before the action timed out.", statusCode: StatusCodes.Status504GatewayTimeout);
        }
    }

    private static bool ValidSessionId(string id) =>
        id.Length is > 3 and <= 128 && id.StartsWith("ses", StringComparison.Ordinal) &&
        id.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');
    private static bool ValidRequestId(string id) =>
        id.Length is > 0 and <= 128 && id.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');
    private static bool ValidAnswerKey(string key) =>
        key.Length is > 0 and <= 128 && key.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.');
    private static bool ValidOptionId(string id) =>
        id.Length is > 0 and <= 256 && id.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.' or '/' or ':');
    private static int AnswerSize(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()?.Length ?? 0,
        JsonValueKind.Array => value.EnumerateArray().Sum(AnswerSize),
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText().Length,
        _ => int.MaxValue
    };

    public sealed record PromptRequest(string? Text, List<PromptFile>? Files = null, string? MessageId = null);
    public sealed record PromptFile(string Uri, string? Name = null);
    public sealed record ModelSelectionRequest(string Id, string ProviderId, string? Variant = null);
    private sealed record NativeModelSelection(
        string Id,
        [property: System.Text.Json.Serialization.JsonPropertyName("providerID")] string ProviderId,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Variant);
    public sealed record AgentSelectionRequest(string Agent);
    public sealed record PermissionReply(string Reply, string? Message = null);
    public sealed record QuestionReply(Dictionary<string, JsonElement>? Answer);
}
