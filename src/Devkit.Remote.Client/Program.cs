using System.Net;
using Devkit.Remote.Client;

var configuredWebRoot = Environment.GetEnvironmentVariable("DEVKIT_REMOTE_CLIENT_WEB_ROOT");
var webRootCandidates = new[]
{
    Path.Combine(Directory.GetCurrentDirectory(), "src", "Devkit.Remote.Web", "dist"),
    Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Devkit.Remote.Web", "dist"))
};
var webRoot = configuredWebRoot is not null
    ? Path.GetFullPath(configuredWebRoot)
    : webRootCandidates.FirstOrDefault(Directory.Exists) ?? webRootCandidates[0];
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, WebRootPath = webRoot });
var port = builder.Configuration.GetValue("DEVKIT_REMOTE_CLIENT_PORT", 5076);
if (port is < 1 or > 65535)
{
    Console.Error.WriteLine("DEVKIT_REMOTE_CLIENT_PORT must be a valid TCP port.");
    return 1;
}
var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
if (string.IsNullOrWhiteSpace(localData))
    localData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
var statePath = builder.Configuration["DEVKIT_REMOTE_CLIENT_STATE_PATH"] ??
    Path.Combine(localData, "DevkitRemote", "client-hosts.json");
builder.WebHost.ConfigureKestrel(options =>
{
    options.Listen(IPAddress.Loopback, port);
    options.Listen(IPAddress.IPv6Loopback, port);
});
builder.Services.AddSingleton(new HostRegistry(statePath));
builder.Services.AddSingleton<IClientCertificateVault, ClientCertificateVault>();
builder.Services.AddSingleton<RemoteClient>();
var app = builder.Build();
app.Use(async (context, next) =>
{
    if (context.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    if (!IsLoopbackHost(context.Request.Host))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    if (HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method) ||
        HttpMethods.IsPatch(context.Request.Method) || HttpMethods.IsDelete(context.Request.Method))
    {
        var origin = context.Request.Headers.Origin.ToString();
        if (origin.Length > 0 &&
            (!Uri.TryCreate(origin, UriKind.Absolute, out var parsed) ||
             !string.Equals(parsed.Scheme, context.Request.Scheme, StringComparison.OrdinalIgnoreCase) ||
             !string.Equals(parsed.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }
    if (context.WebSockets.IsWebSocketRequest)
    {
        var origin = context.Request.Headers.Origin.ToString();
        if (!string.Equals(origin, $"{context.Request.Scheme}://{context.Request.Host}", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }
    await next();
});
app.Use(async (context, next) =>
{
    if (context.Request.Path == "/" &&
        !string.Equals(context.Request.Query["client"].ToString(), "1", StringComparison.Ordinal))
    {
        var host = context.Request.Query["host"].ToString();
        var query = string.IsNullOrEmpty(host) ? "?client=1" : $"?client=1&host={Uri.EscapeDataString(host)}";
        context.Response.Redirect("/" + query);
        return;
    }
    await next();
});
app.UseWebSockets();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapRemoteClient();
app.MapFallbackToFile("index.html");
app.Run();
return 0;

static bool IsLoopbackHost(HostString host) =>
    host.HasValue &&
    (string.Equals(host.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
     string.Equals(host.Host, "127.0.0.1", StringComparison.Ordinal) ||
     string.Equals(host.Host, "::1", StringComparison.Ordinal) ||
     string.Equals(host.Host, "[::1]", StringComparison.Ordinal));
