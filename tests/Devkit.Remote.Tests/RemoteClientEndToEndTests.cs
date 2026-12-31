using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Devkit.Remote;
using Devkit.Remote.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;

namespace Devkit.Remote.Tests;

public sealed class RemoteClientEndToEndTests
{
    [Fact]
    public async Task Pairing_enrolls_a_client_and_proxies_session_actions_and_terminal_websockets()
    {
        var token = TestContext.Current.CancellationToken;
        var statePath = Path.Combine(Path.GetTempPath(), "devkit-remote-e2e", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(statePath);
        using var hostCertificate = CreateCertificate("Devkit Remote test host");
        var clientVault = new InMemoryCertificateVault();
        var pairingCodes = new PairingCodeRegistry();
        var hostCertificates = new ClientCertificateStore(Path.Combine(statePath, "trusted-clients.json"));
        await using var remoteHost = await StartRemoteHostAsync(hostCertificate, hostCertificates, pairingCodes, token);
        await using var localClient = await StartLocalClientAsync(
            Path.Combine(statePath, "hosts.json"), clientVault, token);

        try
        {
            var hostAddress = GetAddress(remoteHost);
            var localAddress = GetAddress(localClient);
            var code = pairingCodes.Issue();
            var registry = localClient.Services.GetRequiredService<HostRegistry>();
            var remoteClient = localClient.Services.GetRequiredService<RemoteClient>();

            var enrolled = await remoteClient.PairAsync(
                hostAddress,
                code.Value,
                ClientCertificateStore.Fingerprint(hostCertificate),
                "Integration host",
                token);

            Assert.Equal("Integration host", enrolled.Name);
            Assert.Equal(enrolled.Id, registry.Find(enrolled.Id)?.Id);
            var enrolledCertificate = clientVault.Find(enrolled.ClientThumbprint);
            Assert.NotNull(enrolledCertificate);
            Assert.True(hostCertificates.IsTrusted(enrolledCertificate));

            using var untrustedVault = new InMemoryCertificateVault();
            var untrustedCertificate = untrustedVault.CreateAndStore("unpaired");
            using (var untrustedHandler = RemoteClient.CreateHandler(
                       untrustedCertificate,
                       ClientCertificateStore.Fingerprint(hostCertificate)))
            using (var untrustedClient = new HttpClient(untrustedHandler) { BaseAddress = new Uri(hostAddress) })
            using (var rejected = await untrustedClient.PostAsJsonAsync(
                       "/remote/v1/sessions/ses_e2e/prompt",
                       new { text = "must not pass" },
                       token))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
            }

            using var localHttp = new HttpClient { BaseAddress = new Uri(localAddress) };
            const string missingHostId = "missing-credential";
            registry.Add(enrolled with { Id = missingHostId, ClientThumbprint = "missing" });
            using var hosts = JsonDocument.Parse(await localHttp.GetStringAsync("/client/v1/hosts", token));
            var connected = hosts.RootElement.EnumerateArray().ToDictionary(
                host => host.GetProperty("id").GetString()!, host => host.GetProperty("connected").GetBoolean());
            Assert.True(connected[enrolled.Id]);
            Assert.False(connected[missingHostId]);

            using var response = await localHttp.PostAsJsonAsync(
                $"/client/v1/hosts/{enrolled.Id}/remote/v1/sessions/ses_e2e/prompt",
                new { text = "continue through proxy" },
                token);
            response.EnsureSuccessStatusCode();
            using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            Assert.Equal("ses_e2e", result.RootElement.GetProperty("sessionId").GetString());
            Assert.Equal("continue through proxy", result.RootElement.GetProperty("text").GetString());

            using var suggestions = await localHttp.GetAsync(
                $"/client/v1/hosts/{enrolled.Id}/remote/v1/sessions/ses_e2e/composer-suggestions?trigger=%2F", token);
            suggestions.EnsureSuccessStatusCode();
            Assert.Equal("ses_e2e:/", await suggestions.Content.ReadAsStringAsync(token));

            using var browserSocket = new ClientWebSocket();
            browserSocket.Options.AddSubProtocol("devkit.remote.v1");
            browserSocket.Options.SetRequestHeader("Origin", localAddress);
            var terminalUri = new UriBuilder(new Uri(localAddress))
            {
                Scheme = "ws",
                Path = $"/client/v1/hosts/{enrolled.Id}/remote/v1/terminal",
                Query = "cwd=%2Ftmp",
            }.Uri;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await browserSocket.ConnectAsync(terminalUri, timeout.Token);
            await browserSocket.SendAsync(
                Encoding.UTF8.GetBytes("""{"type":"attach"}"""),
                WebSocketMessageType.Text,
                true,
                timeout.Token);
            var terminalFrame = await ReceiveJsonAsync(browserSocket, timeout.Token);
            Assert.Equal("attached", terminalFrame.GetProperty("type").GetString());
            Assert.Equal("e2e-terminal", terminalFrame.GetProperty("id").GetString());
            await browserSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", timeout.Token);
        }
        finally
        {
            clientVault.Dispose();
            Directory.Delete(statePath, recursive: true);
        }
    }

    [Fact]
    public async Task Pairing_code_is_single_use_and_failed_enrollment_removes_the_local_credential()
    {
        var token = TestContext.Current.CancellationToken;
        var statePath = Path.Combine(Path.GetTempPath(), "devkit-remote-e2e", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(statePath);
        using var hostCertificate = CreateCertificate("Devkit Remote single-use test host");
        var hostCertificates = new ClientCertificateStore(Path.Combine(statePath, "trusted-clients.json"));
        var pairingCodes = new PairingCodeRegistry();
        var clientVault = new InMemoryCertificateVault();
        await using var remoteHost = await StartRemoteHostAsync(hostCertificate, hostCertificates, pairingCodes, token);
        await using var localClient = await StartLocalClientAsync(
            Path.Combine(statePath, "hosts.json"), clientVault, token);
        try
        {
            var code = pairingCodes.Issue();
            var remoteClient = localClient.Services.GetRequiredService<RemoteClient>();
            var first = await remoteClient.PairAsync(
                GetAddress(remoteHost),
                code.Value,
                ClientCertificateStore.Fingerprint(hostCertificate),
                null,
                token);

            await Assert.ThrowsAsync<HttpRequestException>(() => remoteClient.PairAsync(
                GetAddress(remoteHost),
                code.Value,
                ClientCertificateStore.Fingerprint(hostCertificate),
                null,
                token));

            Assert.NotNull(clientVault.Find(first.ClientThumbprint));
            Assert.Single(localClient.Services.GetRequiredService<HostRegistry>().List());
            Assert.True(hostCertificates.IsTrusted(clientVault.Find(first.ClientThumbprint)!));
            Assert.Equal(1, clientVault.Count);
        }
        finally
        {
            clientVault.Dispose();
            Directory.Delete(statePath, recursive: true);
        }
    }

    private static async Task<WebApplication> StartRemoteHostAsync(
        X509Certificate2 hostCertificate,
        ClientCertificateStore trustedClients,
        PairingCodeRegistry pairingCodes,
        CancellationToken token)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen =>
            listen.UseHttps(https =>
            {
                https.ServerCertificate = hostCertificate;
                https.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
                https.ClientCertificateValidation = (_, _, _) => true;
            })));
        builder.Services.AddSingleton(trustedClients);
        builder.Services.AddSingleton(pairingCodes);
        builder.Services.AddSingleton(new RemoteTlsIdentity(ClientCertificateStore.Fingerprint(hostCertificate)));
        var app = builder.Build();
        app.UseWebSockets();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path != "/remote/v1/pair")
            {
                var certificate = await context.Connection.GetClientCertificateAsync(context.RequestAborted);
                if (certificate is null || !trustedClients.IsTrusted(certificate))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }
            }
            await next();
        });
        app.MapPairingEndpoints();
        app.MapGet("/remote/v1/health", () => Results.Ok());
        app.MapGet("/remote/v1/sessions/{sessionId}/composer-suggestions",
            (string sessionId, string trigger) => Results.Text($"{sessionId}:{trigger}"));
        app.MapPost("/remote/v1/sessions/{sessionId}/prompt", async (HttpContext context, string sessionId) =>
        {
            var body = await context.Request.ReadFromJsonAsync<PromptBody>(context.RequestAborted);
            return Results.Ok(new { sessionId, text = body?.Text });
        });
        app.MapGet("/remote/v1/terminal", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            using var socket = await context.WebSockets.AcceptWebSocketAsync("devkit.remote.v1");
            var input = new byte[256];
            await socket.ReceiveAsync(input, context.RequestAborted);
            await socket.SendAsync(
                Encoding.UTF8.GetBytes("""{"type":"attached","id":"e2e-terminal"}"""),
                WebSocketMessageType.Text,
                true,
                context.RequestAborted);
            var close = await socket.ReceiveAsync(input, context.RequestAborted);
            if (close.MessageType == WebSocketMessageType.Close)
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", context.RequestAborted);
        });
        await app.StartAsync(token);
        return app;
    }

    private static async Task<WebApplication> StartLocalClientAsync(
        string registryPath,
        IClientCertificateVault vault,
        CancellationToken token)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddSingleton(new HostRegistry(registryPath));
        builder.Services.AddSingleton<IClientCertificateVault>(vault);
        builder.Services.AddSingleton<RemoteClient>();
        var app = builder.Build();
        app.UseWebSockets();
        app.MapRemoteClient();
        await app.StartAsync(token);
        return app;
    }

    private static string GetAddress(WebApplication app) =>
        app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

    private static X509Certificate2 CreateCertificate(string subject)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={subject}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature,
            critical: true));
        var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        if (!OperatingSystem.IsWindows()) return certificate;

        // Match the key-container-backed certificates used by Schannel in production.
        using (certificate)
            return X509CertificateLoader.LoadPkcs12(
                certificate.Export(X509ContentType.Pkcs12), password: null, X509KeyStorageFlags.UserKeySet);
    }

    private static async Task<JsonElement> ReceiveJsonAsync(WebSocket socket, CancellationToken token)
    {
        var bytes = new byte[8192];
        using var message = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(bytes, token);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new WebSocketException("Socket closed before receiving the expected frame.");
            message.Write(bytes, 0, result.Count);
            if (!result.EndOfMessage) continue;
            using var document = JsonDocument.Parse(message.ToArray());
            return document.RootElement.Clone();
        }
    }

    private sealed record PromptBody(string? Text);

    private sealed class InMemoryCertificateVault : IClientCertificateVault, IDisposable
    {
        private readonly Dictionary<string, X509Certificate2> _certificates = new(StringComparer.OrdinalIgnoreCase);
        internal int Count => _certificates.Count;

        public X509Certificate2 CreateAndStore(string hostId)
        {
            var certificate = CreateCertificate($"Devkit Remote test client {hostId}");
            _certificates.Add(certificate.Thumbprint!, certificate);
            return certificate;
        }

        public X509Certificate2? Find(string thumbprint) =>
            _certificates.GetValueOrDefault(thumbprint);

        public void Remove(string thumbprint)
        {
            if (_certificates.Remove(thumbprint, out var certificate))
                certificate.Dispose();
        }

        public void Dispose()
        {
            foreach (var certificate in _certificates.Values)
                certificate.Dispose();
            _certificates.Clear();
        }
    }
}
