using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class RemoteBrowserSecurityTests
{
    [Fact]
    public void Content_security_policy_allows_styles_without_allowing_inline_scripts()
    {
        var policy = BrowserSecurityHeaders.ContentSecurityPolicy;

        Assert.Contains("style-src 'self' 'unsafe-inline'", policy, StringComparison.Ordinal);
        Assert.Contains("default-src 'self'", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("script-src 'unsafe-inline'", policy, StringComparison.Ordinal);
    }
}
