using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;

namespace Devkit.Remote.Client;

public static class ClientEndpoints
{
    public static void MapRemoteClient(this WebApplication app)
    {
        app.MapGet("/client/v1/hosts", async (HostRegistry registry, RemoteClient client, CancellationToken token) =>
        {
            var hosts = registry.List();
            var reachable = await Task.WhenAll(hosts.Select(async host => await client.IsHostReachableAsync(host, token)));
            return Results.Ok(hosts.Select((host, index) => new HostDto(host.Id, host.Name, host.Origin, reachable[index])));
        });
        app.MapPost("/client/v1/hosts/pair", async (PairRequest request, RemoteClient client, CancellationToken token) =>
        {
            try
            {
                var host = await client.PairAsync(request.Address ?? "", request.Code ?? "", request.HostFingerprint ?? "", request.Name, token);
                return Results.Ok(new HostDto(host.Id, host.Name, host.Origin, true));
            }
            catch (ArgumentException error) { return Results.BadRequest(new { error = error.Message }); }
            catch (HttpRequestException) { return Results.Problem("Could not securely pair with the host.", statusCode: 502); }
            catch (Exception error) when (error is CryptographicException or UnauthorizedAccessException or IOException)
            { return Results.Problem("The OS certificate store could not persist the client credential.", statusCode: 503); }
        });
        app.MapDelete("/client/v1/hosts/{id}", (string id, HostRegistry registry, IClientCertificateVault vault) =>
        {
            var host = registry.Find(id);
            if (host is null) return Results.NotFound();
            registry.Remove(id);
            vault.Remove(host.ClientThumbprint);
            return Results.NoContent();
        });
        app.Map("/client/v1/hosts/{id}/remote/v1/{**path}", ProxyAsync);
    }

    private static async Task ProxyAsync(HttpContext context)
    {
        var isWebSocket = context.WebSockets.IsWebSocketRequest;
        if (isWebSocket && !string.Equals(context.Request.Headers.Origin.ToString(),
                $"{context.Request.Scheme}://{context.Request.Host}", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var registry = context.RequestServices.GetRequiredService<HostRegistry>();
        var host = registry.Find(context.Request.RouteValues["id"]?.ToString() ?? "");
        if (host is null) { context.Response.StatusCode = 404; return; }
        var path = context.Request.RouteValues["path"]?.ToString() ?? "";
        var method = context.Request.Method;
        if (!Allowed(path, method))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        var remoteClient = context.RequestServices.GetRequiredService<RemoteClient>();
        try
        {
            if (isWebSocket)
                await RemoteClient.ProxyWebSocketAsync(context, host, remoteClient, "/remote/v1/" + path);
            else
                await RemoteClient.ProxyHttpAsync(context, host, remoteClient, "/remote/v1/" + path);
        }
        catch (Exception error) when (error is HttpRequestException or WebSocketException or InvalidOperationException or CryptographicException)
        {
            if (!context.Response.HasStarted) context.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    }

    internal static bool Allowed(string path, string method)
    {
        var read = method == HttpMethods.Get;
        if (path is "sessions" or "registered-projects" or "projects/root" or "projects" or "worktrees" or "workspace-diff" or "workspace-files")
            return read;
        if (path == "workspace-file") return method is "GET" or "PUT";
        if (path == "workspace-sessions") return method is "GET" or "POST";
        if (path == "workspace-draft-session") return method == "POST";
        if (path is "workspace-composer-options" or "workspace-composer-suggestions") return read;
        if (path == "workspace-layout") return method is "GET" or "PUT";
        if (path == "terminal") return method == HttpMethods.Get;
        if (path.StartsWith("sessions/", StringComparison.Ordinal))
        {
            var parts = path.Split('/');
            if (parts.Length == 3 && parts[2] is "messages" or "composer-options" or "composer-suggestions" or "context") return read;
            if (parts.Length == 3 && parts[2] is "prompt" or "model" or "agent" or "interrupt") return method == HttpMethods.Post;
            if (parts.Length == 5 && parts[2] is "permission" or "question" && parts[4] == "reply") return method == HttpMethods.Post;
            if (parts.Length == 5 && parts[2] == "question" && parts[4] == "reject") return method == HttpMethods.Post;
        }
        return false;
    }

    private sealed record PairRequest(string? Address, string? Name, string? Code, string? HostFingerprint);
    private sealed record HostDto(string Id, string Name, string Address, bool Connected);
}
