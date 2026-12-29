using System.Net;

namespace Devkit.Remote;

internal static class BrowserOrigin
{
    internal static bool HasLoopbackHost(HttpRequest request) =>
        request.Host.HasValue &&
        (string.Equals(request.Host.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(request.Host.Host, "127.0.0.1", StringComparison.Ordinal) ||
         string.Equals(request.Host.Host, "::1", StringComparison.Ordinal) ||
         string.Equals(request.Host.Host, "[::1]", StringComparison.Ordinal));

    internal static bool IsAllowedHost(HttpRequest request, IPAddress? remoteAddress) =>
        remoteAddress is null || !IPAddress.IsLoopback(remoteAddress) || HasLoopbackHost(request);

    internal static bool IsSameOrigin(HttpRequest request) =>
        string.Equals(request.Headers.Origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase);

    internal static bool IsSameOriginMutation(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || IsSameOrigin(request);
}
