using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Devkit.Remote;

internal sealed class BrowserAccess
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _sessions = new();

    internal string Code { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    internal CancellationToken? Find(HttpContext context)
    {
        var id = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (id is not null && _sessions.TryGetValue(id, out var session) && !session.IsCancellationRequested)
            return session.Token;
        return null;
    }

    internal static bool IsSameOrigin(HttpRequest request) =>
        string.Equals(request.Headers.Origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase);

    internal static bool IsSameOriginMutation(HttpRequest request) =>
        !HttpMethods.IsPost(request.Method) || IsSameOrigin(request);

    internal static async Task<IResult> SignInAsync(HttpContext context, SignIn request, BrowserAccess access)
    {
        if (!IsSameOrigin(context.Request))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (request.Code is null || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(request.Code.Trim()), Encoding.UTF8.GetBytes(access.Code)))
            return Results.Unauthorized();

        access.Revoke(context);
        var id = Guid.NewGuid().ToString("N");
        var lifetime = new CancellationTokenSource(Lifetime);
        access._sessions[id] = lifetime;
        lifetime.Token.Register(() => access._sessions.TryRemove(id, out _));
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id)], CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(new ClaimsPrincipal(identity));
        return Results.NoContent();
    }

    internal static async Task<IResult> SignOutAsync(HttpContext context, BrowserAccess access)
    {
        if (!IsSameOrigin(context.Request))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        access.Revoke(context);
        await context.SignOutAsync();
        return Results.NoContent();
    }

    private void Revoke(HttpContext context)
    {
        var id = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (id is not null && _sessions.TryRemove(id, out var session))
            session.Cancel();
    }

    internal sealed record SignIn(string? Code);
}
