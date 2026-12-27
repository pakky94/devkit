using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Devkit.Remote;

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
    options.ListenLocalhost(port);
});
builder.Services.AddHttpClient<OpenCodeAdapter>(client =>
{
    client.BaseAddress = openCodeUrl;
    client.Timeout = TimeSpan.FromSeconds(5);
    client.MaxResponseContentBufferSize = 8 * 1024 * 1024;
    if (!string.IsNullOrEmpty(openCodePassword))
    {
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"opencode:{openCodePassword}"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);
    }
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
    .RemoveAllLoggers();
builder.Services.AddSingleton(new WorkspaceCatalog(statePath));

var app = builder.Build();
app.Use(async (context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'self'; connect-src 'self' ws: wss:; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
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
app.MapGet("/remote/v1/sessions", SessionSocket.RunAsync);
app.MapProjectEndpoints();
app.MapWorkspaceEndpoints();
app.MapSessionActionEndpoints();
app.MapTerminalSocket();

app.Run();
return 0;
