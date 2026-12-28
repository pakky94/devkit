using Devkit.Remote.Client;

namespace Devkit.Remote.Client.Tests;

public sealed class ClientTests
{
    [Theory]
    [InlineData("https://example.test", true)]
    [InlineData("https://example.test:7443", true)]
    [InlineData("http://example.test", false)]
    [InlineData("https://user@example.test", false)]
    [InlineData("https://example.test/path", false)]
    [InlineData("https://example.test/?q=x", false)]
    [InlineData("https://example.test/#frag", false)]
    [InlineData("/relative", false)]
    public void Host_address_requires_bare_https_origin(string value, bool expected) =>
        Assert.Equal(expected, HostAddress.TryParse(value, out _));

    [Fact]
    public void Fingerprint_requires_sha256_hex()
    {
        Assert.Equal(new string('A', 64), HostAddress.NormalizeFingerprint(new string('a', 64)));
        Assert.Throws<ArgumentException>(() => HostAddress.NormalizeFingerprint("AB:CD"));
    }

    [Fact]
    public void Client_vault_persists_and_removes_private_key_in_current_user_store()
    {
        var hostId = Guid.NewGuid().ToString("N");
        var vault = new ClientCertificateVault();
        string? thumbprint = null;
        try
        {
            var certificate = vault.CreateAndStore(hostId);
            thumbprint = certificate.Thumbprint;
            Assert.NotNull(thumbprint);
            Assert.True(certificate.HasPrivateKey);
            Assert.True(vault.Find(thumbprint)?.HasPrivateKey);
        }
        finally
        {
            if (thumbprint is not null) vault.Remove(thumbprint);
        }
    }

    [Fact]
    public void Registry_persists_multiple_hosts_and_removal()
    {
        var path = Path.Combine(Path.GetTempPath(), "devkit-client-tests", Guid.NewGuid().ToString("N"), "hosts.json");
        var first = new RemoteHost("one", "One", "https://one.test", new string('A', 64), "thumb1", DateTimeOffset.UtcNow);
        var second = first with { Id = "two", Name = "Two", Origin = "https://two.test", ClientThumbprint = "thumb2" };
        var registry = new HostRegistry(path);
        registry.Add(first);
        registry.Add(second);
        var reloaded = new HostRegistry(path);
        Assert.Equal(2, reloaded.List().Count);
        Assert.Equal("https://two.test", reloaded.Find("two")?.Origin);
        Assert.True(reloaded.Remove("one"));
        Assert.False(new HostRegistry(path).Remove("one"));
        Assert.Single(new HostRegistry(path).List());
    }

    [Fact]
    public void Proxy_allowlist_rejects_create_delete_and_unknown_routes()
    {
        Assert.True(ClientEndpoints.Allowed("projects", "GET"));
        Assert.True(ClientEndpoints.Allowed("registered-projects", "GET"));
        Assert.True(ClientEndpoints.Allowed("workspace-sessions", "GET"));
        Assert.True(ClientEndpoints.Allowed("workspace-diff", "GET"));
        Assert.True(ClientEndpoints.Allowed("workspace-sessions", "POST"));
        Assert.True(ClientEndpoints.Allowed("workspace-layout", "PUT"));
        Assert.True(ClientEndpoints.Allowed("sessions/ses_123/prompt", "POST"));
        Assert.True(ClientEndpoints.Allowed("terminal", "GET"));
        Assert.False(ClientEndpoints.Allowed("projects", "POST"));
        Assert.False(ClientEndpoints.Allowed("workspace-sessions", "DELETE"));
        Assert.False(ClientEndpoints.Allowed("workspace-diff", "POST"));
        Assert.False(ClientEndpoints.Allowed("worktrees", "POST"));
        Assert.False(ClientEndpoints.Allowed("registered-projects", "DELETE"));
        Assert.False(ClientEndpoints.Allowed("admin", "GET"));
    }
}
