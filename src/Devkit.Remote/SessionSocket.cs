using System.Net;
using System.Net.WebSockets;
using System.Text.Json;

namespace Devkit.Remote;

internal static class SessionSocket
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);
    private const string Protocol = "devkit.remote.v1";

    internal static async Task RunAsync(HttpContext context, BrowserAccess access, OpenCodeAdapter adapter, IHostApplicationLifetime host)
    {
        if (access.Find(context) is not { } browserLifetime)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        if (!context.WebSockets.IsWebSocketRequest || !context.WebSockets.WebSocketRequestedProtocols.Contains(Protocol) ||
            !BrowserAccess.IsSameOrigin(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        var selectedId = (string?)context.Request.Query["session"];
        if (selectedId is not null && !ValidSessionId(selectedId))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, browserLifetime, host.ApplicationStopping);
        using var socket = await context.WebSockets.AcceptWebSocketAsync(Protocol);
        var receive = ObserveCloseAsync(socket, lifetime);
        try
        {
            byte[]? previous = null;
            using var timer = new PeriodicTimer(RefreshInterval);
            do
            {
                var frame = await ReadFrameAsync(adapter, selectedId, lifetime.Token);
                var current = JsonSerializer.SerializeToUtf8Bytes(frame, Json);
                if (previous is null || !previous.AsSpan().SequenceEqual(current))
                {
                    await socket.SendAsync(current, WebSocketMessageType.Text, true, lifetime.Token);
                    previous = current;
                }
            }
            while (await timer.WaitForNextTickAsync(lifetime.Token));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (WebSocketException) { }
        finally
        {
            await lifetime.CancelAsync();
            await receive;
        }
    }

    private static async Task<Frame> ReadFrameAsync(OpenCodeAdapter adapter, string? selectedId, CancellationToken cancellationToken)
    {
        try
        {
            return new Frame("snapshot", await adapter.ReadAsync(selectedId, cancellationToken), null);
        }
        catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new Frame("unavailable", null,
                "OpenCode rejected the connection. If its password changed, restart Devkit Remote. For a manually configured instance, check its credentials.");
        }
        catch (Exception error) when (error is HttpRequestException { StatusCode: null } ||
            error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new Frame("unavailable", null,
                "Could not reach OpenCode. Check opencode service status on the host. If its address changed, restart Devkit Remote.");
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or NotSupportedException)
        {
            return new Frame("unavailable", null,
                "Could not read the OpenCode session API. Verify that Devkit Remote is connected to an OpenCode V2 service.");
        }
    }

    private static async Task ObserveCloseAsync(WebSocket socket, CancellationTokenSource lifetime)
    {
        try
        {
            // This version sends snapshots only; the selected session is supplied on connection.
            await socket.ReceiveAsync(new byte[1], lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (WebSocketException) { }
        finally
        {
            await lifetime.CancelAsync();
        }
    }

    private static bool ValidSessionId(string id) =>
        id.Length is > 3 and <= 128 && id.StartsWith("ses", StringComparison.Ordinal) &&
        id.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

    private sealed record Frame(string Type, SessionSnapshot? Snapshot, string? Message);
}
