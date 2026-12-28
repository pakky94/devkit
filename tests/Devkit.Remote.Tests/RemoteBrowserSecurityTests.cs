using Devkit.Remote;
using Microsoft.AspNetCore.Http;
using System.Net;

namespace Devkit.Remote.Tests;

public sealed class RemoteBrowserSecurityTests
{
    [Theory]
    [InlineData("localhost:5076", true)]
    [InlineData("LOCALHOST:5076", true)]
    [InlineData("127.0.0.1:5076", true)]
    [InlineData("[::1]:5076", true)]
    [InlineData("attacker.example:5076", false)]
    [InlineData("127.0.0.2:5076", false)]
    [InlineData("localhost.attacker.example:5076", false)]
    public void Loopback_host_is_explicitly_validated(string host, bool expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Host = HostString.FromUriComponent(host);

        Assert.Equal(expected, BrowserOrigin.HasLoopbackHost(context.Request));
    }

    [Fact]
    public void Safe_method_still_rejects_non_loopback_host()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Host = new HostString("attacker.example");

        Assert.False(BrowserOrigin.IsAllowedHost(context.Request, IPAddress.Loopback));
    }

    [Fact]
    public void Authenticated_remote_request_can_use_its_non_loopback_origin()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("remote.example:5075");
        context.Request.Headers.Origin = "https://remote.example:5075";
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");

        Assert.True(BrowserOrigin.IsAllowedHost(context.Request, context.Connection.RemoteIpAddress));
        Assert.True(BrowserOrigin.IsSameOrigin(context.Request));
        context.Request.Method = HttpMethods.Post;
        Assert.True(BrowserOrigin.IsSameOriginMutation(context.Request));
    }

    [Fact]
    public void Local_listener_rejects_rebinding_host_even_with_matching_origin()
    {
        var context = new DefaultHttpContext();
        context.Request.Host = new HostString("attacker.example:5076");
        context.Request.Headers.Origin = "http://attacker.example:5076";

        Assert.False(BrowserOrigin.IsAllowedHost(context.Request, IPAddress.Loopback));
    }

    [Fact]
    public void Content_security_policy_allows_styles_without_allowing_inline_scripts()
    {
        var policy = BrowserSecurityHeaders.ContentSecurityPolicy;

        Assert.Contains("style-src 'self' 'unsafe-inline'", policy, StringComparison.Ordinal);
        Assert.Contains("img-src 'self' data:", policy, StringComparison.Ordinal);
        Assert.Contains("default-src 'self'", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("script-src 'unsafe-inline'", policy, StringComparison.Ordinal);
    }
}
