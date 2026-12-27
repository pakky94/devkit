namespace Devkit.Remote;

internal static class BrowserSecurityHeaders
{
    internal const string ContentSecurityPolicy =
        "default-src 'self'; style-src 'self' 'unsafe-inline'; connect-src 'self' ws: wss:; " +
        "frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
}
