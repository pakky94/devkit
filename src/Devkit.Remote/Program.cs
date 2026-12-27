using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Devkit.Remote;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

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
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
    // HTTPS termination is supported only by a proxy connecting over loopback.
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
    options.KnownProxies.Add(IPAddress.Loopback);
    options.KnownProxies.Add(IPAddress.IPv6Loopback);
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "devkit.remote";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = BrowserAccess.Lifetime;
    options.SlidingExpiration = false;
});
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("signin", limiter =>
    {
        limiter.PermitLimit = 12;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
        limiter.AutoReplenishment = true;
    });
});
builder.Services.AddSingleton<BrowserAccess>();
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

var app = builder.Build();
app.UseForwardedHeaders();
app.Use(async (context, next) =>
{
    if (!context.Request.IsHttps &&
        context.Request.Host.Host is not ("localhost" or "127.0.0.1" or "[::1]"))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'self'; connect-src 'self' ws: wss:; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.CacheControl = "no-store";
    await next(context);
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(15),
    KeepAliveTimeout = TimeSpan.FromSeconds(10),
});
app.MapGet("/remote/v1/auth", (HttpContext context, BrowserAccess access) =>
    Results.Ok(new { signedIn = access.Find(context) is not null }));
app.MapPost("/remote/v1/sign-in", BrowserAccess.SignInAsync).RequireRateLimiting("signin");
app.MapPost("/remote/v1/sign-out", BrowserAccess.SignOutAsync);
app.MapGet("/remote/v1/sessions", SessionSocket.RunAsync);
app.MapProjectEndpoints();
app.MapSessionActionEndpoints();
app.MapTerminalSocket();

var access = app.Services.GetRequiredService<BrowserAccess>();
app.Lifetime.ApplicationStarted.Register(() => Console.WriteLine($"Devkit Remote sign-in code: {access.Code}"));
app.Run();
return 0;
