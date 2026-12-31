using System.Net.Http.Headers;
using System.Text;

namespace Devkit.Remote;

internal sealed class OpenCodeConnectionHandler : DelegatingHandler
{
    private readonly Func<Task<(Uri Origin, string? Password)>> resolve;
    private readonly SemaphoreSlim connectionLock = new(1, 1);
    private Connection? connection;

    public OpenCodeConnectionHandler(IConfiguration configuration)
        : this(() => OpenCodeConnection.ResolveAsync(configuration)) { }

    internal OpenCodeConnectionHandler(Func<Task<(Uri Origin, string? Password)>> resolve)
    {
        this.resolve = resolve;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var established = Volatile.Read(ref connection);
        if (established is null)
        {
            await connectionLock.WaitAsync(cancellationToken);
            try
            {
                established = connection;
                if (established is null)
                {
                    var (origin, password) = await resolve();
                    established = new Connection(origin, password);
                    Volatile.Write(ref connection, established);
                }
            }
            finally
            {
                connectionLock.Release();
            }
        }

        if (request.RequestUri is null || request.RequestUri.Scheme != "http" ||
            request.RequestUri.Host != "devkit.remote" || request.RequestUri.UserInfo.Length != 0)
            throw new InvalidOperationException("OpenCode requests must use relative URIs.");

        request.RequestUri = new Uri(established.Origin, request.RequestUri.PathAndQuery);
        if (!string.IsNullOrEmpty(established.Password))
        {
            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"opencode:{established.Password}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        }

        return await base.SendAsync(request, cancellationToken);
    }

    private sealed record Connection(Uri Origin, string? Password);
}
