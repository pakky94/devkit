using System.Net;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Net.Http.Json;

namespace Devkit.Remote.Client;

public sealed class RemoteClient
{
    private readonly HostRegistry _registry;
    private readonly IClientCertificateVault _vault;
    public RemoteClient(HostRegistry registry, IClientCertificateVault vault)
    {
        _registry = registry; _vault = vault;
    }

    public async Task<RemoteHost> PairAsync(string origin, string code, string fingerprint, string? name, CancellationToken ct)
    {
        if (!HostAddress.TryParse(origin, out var address)) throw new ArgumentException("Host address must be an HTTPS origin without path, credentials, query, or fragment.");
        if (name?.Length > 100) throw new ArgumentException("Host display name must be 100 characters or fewer.");
        var pin = HostAddress.NormalizeFingerprint(fingerprint);
        var id = Guid.NewGuid().ToString("N");
        var cert = _vault.CreateAndStore(id);
        try
        {
            using var handler = CreateHandler(cert, pin);
            using var client = new HttpClient(handler) { BaseAddress = address };
            using var response = await client.PostAsJsonAsync("/remote/v1/pair", new { code }, ct);
            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<PairResponse>(cancellationToken: ct);
            if (result?.ClientFingerprint is null ||
                !string.Equals(HostAddress.NormalizeFingerprint(result.ClientFingerprint), HostAddress.NormalizeFingerprint(cert.GetCertHashString(HashAlgorithmName.SHA256)), StringComparison.Ordinal))
                throw new HttpRequestException("Host pairing response did not confirm this client certificate.");
            var host = new RemoteHost(id, string.IsNullOrWhiteSpace(name) ? address!.Host : name.Trim(), address!.GetLeftPart(UriPartial.Authority), pin, cert.Thumbprint!, DateTimeOffset.UtcNow);
            _registry.Add(host);
            return host;
        }
        catch { _vault.Remove(cert.Thumbprint!); throw; }
    }

    public HttpClient CreateHostClient(RemoteHost host)
    {
        var cert = _vault.Find(host.ClientThumbprint) ?? throw new InvalidOperationException("Stored client certificate is unavailable.");
        var handler = CreateHandler(cert, host.HostFingerprint);
        return new HttpClient(handler) { BaseAddress = new Uri(host.Origin), Timeout = TimeSpan.FromMinutes(10) };
    }

    public async Task<bool> IsHostReachableAsync(RemoteHost host, CancellationToken ct)
    {
        try
        {
            using var client = CreateHostClient(host);
            client.Timeout = TimeSpan.FromSeconds(3);
            using var response = await client.GetAsync("/remote/v1/health", ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception error) when (error is HttpRequestException or InvalidOperationException or
            CryptographicException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    public static SocketsHttpHandler CreateHandler(X509Certificate2 clientCertificate, string fingerprint)
    {
        var pin = HostAddress.NormalizeFingerprint(fingerprint);
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false };
        handler.SslOptions.ClientCertificates = new X509CertificateCollection { clientCertificate };
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
            certificate is not null && string.Equals(Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData())), pin, StringComparison.Ordinal);
        return handler;
    }

    public static async Task ProxyHttpAsync(HttpContext context, RemoteHost host, RemoteClient client, string path)
    {
        var upstreamUri = new Uri(new Uri(host.Origin), path.TrimStart('/') + context.Request.QueryString);
        using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), upstreamUri);
        if (context.Request.ContentLength > 0 || context.Request.Headers.ContainsKey("Transfer-Encoding"))
            request.Content = new StreamContent(context.Request.Body);
        foreach (var header in context.Request.Headers)
        {
            if (header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase) || header.Key.Equals("Origin", StringComparison.OrdinalIgnoreCase) ||
                header.Key.Equals("Connection", StringComparison.OrdinalIgnoreCase) || header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
            if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()))
                request.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
        }
        request.Headers.Host = new Uri(host.Origin).Authority;
        request.Headers.TryAddWithoutValidation("Origin", host.Origin);
        using var upstreamClient = client.CreateHostClient(host);
        using var upstream = await upstreamClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
        context.Response.StatusCode = (int)upstream.StatusCode;
        foreach (var h in upstream.Headers.Concat(upstream.Content.Headers))
            if (!h.Key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)) context.Response.Headers[h.Key] = h.Value.ToArray();
        await upstream.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
    }

    public static async Task ProxyWebSocketAsync(HttpContext context, RemoteHost host, RemoteClient client, string path)
    {
        using var socket = new ClientWebSocket();
        var cert = client._vault.Find(host.ClientThumbprint) ?? throw new InvalidOperationException("Stored client certificate is unavailable.");
        socket.Options.ClientCertificates.Add(cert);
        var pin = HostAddress.NormalizeFingerprint(host.HostFingerprint);
        socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
            certificate is not null && string.Equals(Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData())), pin, StringComparison.Ordinal);
        socket.Options.SetRequestHeader("Origin", host.Origin);
        foreach (var protocol in context.WebSockets.WebSocketRequestedProtocols) socket.Options.AddSubProtocol(protocol);
        var destination = new Uri(host.Origin);
        var uri = new UriBuilder(destination) { Scheme = "wss", Path = path, Query = context.Request.QueryString.ToUriComponent() };
        await socket.ConnectAsync(uri.Uri, context.RequestAborted);
        using var downstream = await context.WebSockets.AcceptWebSocketAsync(socket.SubProtocol);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        var up = Pump(downstream, socket, cts.Token);
        var down = Pump(socket, downstream, cts.Token);
        try
        {
            var completed = await Task.WhenAny(up, down);
            if (completed.IsFaulted || completed.IsCanceled)
                cts.Cancel();
            await Task.WhenAll(up, down);
        }
        finally
        {
            cts.Cancel();
        }
    }
    private static async Task Pump(WebSocket source, WebSocket target, CancellationToken ct)
    {
        var buffer = new byte[32 * 1024];
        while (source.State == WebSocketState.Open)
        {
            var chunk = await source.ReceiveAsync(buffer, ct);
            if (chunk.MessageType == WebSocketMessageType.Close)
            {
                if (target.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    await target.CloseOutputAsync(chunk.CloseStatus ?? WebSocketCloseStatus.NormalClosure,
                        chunk.CloseStatusDescription, ct);
                break;
            }
            await target.SendAsync(buffer.AsMemory(0, chunk.Count), chunk.MessageType, chunk.EndOfMessage, ct);
        }
    }
    private sealed record PairResponse(string? ClientFingerprint);
}
