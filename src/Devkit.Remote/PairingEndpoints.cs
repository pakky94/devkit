using System.Net;
using System.Security.Cryptography.X509Certificates;

namespace Devkit.Remote;

internal static class PairingEndpoints
{
    internal static void MapPairingEndpoints(this WebApplication app)
    {
        app.MapPost("/remote/v1/pairing-codes", IssueCode);
        app.MapPost("/remote/v1/pair", EnrollClientAsync);
    }

    internal static IResult IssueCode(
        HttpContext context,
        PairingCodeRegistry registry,
        RemoteTlsIdentity identity)
    {
        if (context.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address) ||
            !BrowserOrigin.IsSameOriginMutation(context.Request))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (identity.Fingerprint is null)
            return Results.Problem("Configure a TLS certificate before issuing a remote pairing code.",
                statusCode: StatusCodes.Status503ServiceUnavailable);

        var code = registry.Issue();
        return Results.Ok(new { code = code.Value, expiresAt = code.ExpiresAt, hostFingerprint = identity.Fingerprint });
    }

    internal static async Task<IResult> EnrollClientAsync(
        HttpContext context,
        PairRequest request,
        PairingCodeRegistry pairingCodes,
        ClientCertificateStore clients)
    {
        if (!context.Request.IsHttps ||
            await context.Connection.GetClientCertificateAsync(context.RequestAborted) is not { } certificate)
            return Results.Unauthorized();
        if (!pairingCodes.TryConsume(request.Code))
            return Results.Unauthorized();

        clients.Trust(certificate);
        return Results.Ok(new { clientFingerprint = ClientCertificateStore.Fingerprint(certificate) });
    }

    internal sealed record PairRequest(string? Code);
}

internal sealed record RemoteTlsIdentity(string? Fingerprint);
