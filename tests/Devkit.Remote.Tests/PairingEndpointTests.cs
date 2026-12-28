using System.Net;
using Devkit.Remote;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;

namespace Devkit.Remote.Tests;

public sealed class PairingEndpointTests
{
    [Fact]
    public void PairingCodeCanOnlyBeIssuedFromLoopback()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");

        var result = PairingEndpoints.IssueCode(context, new PairingCodeRegistry(), new RemoteTlsIdentity(new string('A', 64)));

        Assert.IsType<StatusCodeHttpResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, ((StatusCodeHttpResult)result).StatusCode);
    }

    [Fact]
    public async Task LoopbackPairingCodeIncludesExpiry()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("127.0.0.1:5074");
        context.Request.Headers.Origin = "http://127.0.0.1:5074";
        var result = PairingEndpoints.IssueCode(context, new PairingCodeRegistry(), new RemoteTlsIdentity(new string('A', 64)));
        var response = new DefaultHttpContext();
        response.Response.Body = new MemoryStream();
        response.RequestServices = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();

        await result.ExecuteAsync(response);

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        response.Response.Body.Position = 0;
        var body = await new StreamReader(response.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Contains("code", body);
        Assert.Contains("expiresAt", body);
        Assert.Contains("hostFingerprint", body);
    }
}
