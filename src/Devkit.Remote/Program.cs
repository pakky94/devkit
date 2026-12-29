using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Devkit.Remote;
using Microsoft.AspNetCore.Server.Kestrel.Https;

var configuredWebRoot = Environment.GetEnvironmentVariable("DEVKIT_REMOTE_WEB_ROOT");
var webRootCandidates = new[]
{
    Path.Combine(Directory.GetCurrentDirectory(), "src", "Devkit.Remote.Web", "dist"),
    Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Devkit.Remote.Web", "dist"))
};
var webRoot = configuredWebRoot is not null
    ? Path.GetFullPath(configuredWebRoot)
    : webRootCandidates.FirstOrDefault(Directory.Exists) ?? webRootCandidates[0];
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, WebRootPath = webRoot });
var port = builder.Configuration.GetValue("DEVKIT_REMOTE_PORT", 5074);
var tlsBindAddress = builder.Configuration["DEVKIT_REMOTE_TLS_BIND_ADDRESS"];
var tlsPort = builder.Configuration.GetValue("DEVKIT_REMOTE_TLS_PORT", 5075);
var tlsCertificatePath = builder.Configuration["DEVKIT_REMOTE_TLS_CERTIFICATE_PATH"];
var tlsCertificatePassword = builder.Configuration["DEVKIT_REMOTE_TLS_CERTIFICATE_PASSWORD"];
X509Certificate2? tlsCertificate = null;
if (!string.IsNullOrWhiteSpace(tlsBindAddress) || !string.IsNullOrWhiteSpace(tlsCertificatePath))
{
    if (string.IsNullOrWhiteSpace(tlsBindAddress) || string.IsNullOrWhiteSpace(tlsCertificatePath) ||
        !IPAddress.TryParse(tlsBindAddress, out _) || !File.Exists(tlsCertificatePath))
    {
        Console.Error.WriteLine("Set DEVKIT_REMOTE_TLS_BIND_ADDRESS to an IP address and DEVKIT_REMOTE_TLS_CERTIFICATE_PATH to an existing PKCS#12 certificate.");
        return 1;
    }

    try
    {
        // Schannel needs a key container for the server certificate.
        var storage = OperatingSystem.IsWindows()
            ? X509KeyStorageFlags.UserKeySet
            : X509KeyStorageFlags.EphemeralKeySet;
        tlsCertificate = X509CertificateLoader.LoadPkcs12FromFile(
            tlsCertificatePath, tlsCertificatePassword, storage);
    }
    catch (CryptographicException)
    {
        Console.Error.WriteLine("Devkit Remote could not load its TLS certificate. Check the certificate file and password.");
        return 1;
    }
}
using var loadedTlsCertificate = tlsCertificate;
var statePath = builder.Configuration["DEVKIT_REMOTE_STATE_PATH"];
if (string.IsNullOrWhiteSpace(statePath))
{
    var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    if (string.IsNullOrWhiteSpace(localData))
        localData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
    statePath = Path.Combine(localData, "DevkitRemote", "workspace-state.json");
}
Uri openCodeUrl;
string? openCodePassword;
try
{
    (openCodeUrl, openCodePassword) = await OpenCodeConnection.ResolveAsync(builder.Configuration);
}
catch (InvalidOperationException error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 64 * 1024;
    options.Listen(IPAddress.Loopback, port);
    options.Listen(IPAddress.IPv6Loopback, port);
    if (tlsCertificate is not null && IPAddress.TryParse(tlsBindAddress, out var address))
    {
        options.Listen(address, tlsPort, listen => listen.UseHttps(https =>
        {
            https.ServerCertificate = tlsCertificate;
            https.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
            https.ClientCertificateValidation = (_, _, _) => true;
        }));
    }
});
builder.Services.AddHttpClient<OpenCodeAdapter>(client =>
{
    client.BaseAddress = openCodeUrl;
    client.Timeout = TimeSpan.FromSeconds(5);
    client.MaxResponseContentBufferSize = OpenCodeAdapter.ResponseBufferSize;
    if (!string.IsNullOrEmpty(openCodePassword))
    {
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"opencode:{openCodePassword}"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);
    }
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
    .RemoveAllLoggers();
builder.Services.AddSingleton(new WorkspaceCatalog(statePath));
builder.Services.AddSingleton<PairingCodeRegistry>();
builder.Services.AddSingleton(new ClientCertificateStore(Path.ChangeExtension(statePath, ".clients.json")));
builder.Services.AddSingleton(new RemoteTlsIdentity(
    tlsCertificate is null ? null : ClientCertificateStore.Fingerprint(tlsCertificate)));

var app = builder.Build();
var trustedClients = app.Services.GetRequiredService<ClientCertificateStore>();
app.Use(async (context, next) =>
{
    var remote = context.Connection.RemoteIpAddress;
    if (remote is not null && IPAddress.IsLoopback(remote) &&
        !BrowserOrigin.IsAllowedHost(context.Request, remote))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    if (remote is null || !IPAddress.IsLoopback(remote))
    {
        if (!context.Request.IsHttps ||
            await context.Connection.GetClientCertificateAsync(context.RequestAborted) is not { } clientCertificate)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (context.Request.Path != "/remote/v1/pair" && !trustedClients.IsTrusted(clientCertificate))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
    }
    await next(context);
});
app.Use(async (context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy = BrowserSecurityHeaders.ContentSecurityPolicy;
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.CacheControl = "no-store";
    await next(context);
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(15),
    KeepAliveTimeout = TimeSpan.FromSeconds(10),
});
app.MapGet("/remote/v1/health", () => Results.Ok(new { status = "ready" }));
app.MapGet("/remote/v1/sessions", SessionSocket.RunAsync);
app.MapProjectEndpoints();
app.MapWorkspaceEndpoints();
app.MapSessionActionEndpoints();
app.MapTerminalSocket();
app.MapPairingEndpoints();

app.Run();
return 0;
