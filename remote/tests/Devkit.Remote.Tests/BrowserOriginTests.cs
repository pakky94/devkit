using Microsoft.AspNetCore.Http;
using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class BrowserOriginTests
{
    [Fact]
    public void SameOriginMutationRequiresAnExactBrowserOrigin()
    {
        var request = new DefaultHttpContext().Request;
        request.Scheme = "http";
        request.Host = new HostString("localhost:5074");
        request.Method = HttpMethods.Post;

        Assert.False(BrowserOrigin.IsSameOriginMutation(request));

        request.Headers.Origin = "http://localhost:5074";
        Assert.True(BrowserOrigin.IsSameOriginMutation(request));

        request.Headers.Origin = "http://localhost:5075";
        Assert.False(BrowserOrigin.IsSameOriginMutation(request));
    }

    [Fact]
    public void ReadOnlyRequestsDoNotNeedAnOriginHeader()
    {
        var request = new DefaultHttpContext().Request;
        request.Method = HttpMethods.Get;
        request.Host = new HostString("localhost:5074");

        Assert.True(BrowserOrigin.IsSameOriginMutation(request));
    }
}
