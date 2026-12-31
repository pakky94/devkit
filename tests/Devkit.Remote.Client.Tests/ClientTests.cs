using Devkit.Remote.Client;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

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
    public void Host_handler_offers_the_stored_client_certificate_and_keeps_pin_validation()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=devkit-handler-test", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        var fingerprint = Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));

        using var handler = RemoteClient.CreateHandler(certificate, fingerprint);

        Assert.Same(certificate, handler.SslOptions.ClientCertificates![0]);
        Assert.Null(handler.SslOptions.LocalCertificateSelectionCallback);
        Assert.Contains(certificate,
            handler.SslOptions.ClientCertificates!.Cast<X509Certificate2>());
        Assert.True(handler.SslOptions.RemoteCertificateValidationCallback!(
            null!, certificate, null, System.Net.Security.SslPolicyErrors.None));
        Assert.False(handler.SslOptions.RemoteCertificateValidationCallback!(
            null!, null, null, System.Net.Security.SslPolicyErrors.None));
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
            using var found = vault.Find(thumbprint);
            Assert.NotNull(found);
            Assert.True(found.HasPrivateKey);
            using var privateKey = found.GetECDsaPrivateKey();
            Assert.NotNull(privateKey);
            var data = "retained key"u8.ToArray();
            Assert.True(privateKey.VerifyData(data, privateKey.SignData(data, HashAlgorithmName.SHA256), HashAlgorithmName.SHA256));
            vault.Remove(thumbprint);
            Assert.Null(vault.Find(thumbprint));
        }
        finally
        {
            if (thumbprint is not null) vault.Remove(thumbprint);
        }
    }

    [Fact]
    public void Client_vault_removes_added_certificate_when_private_key_verification_fails()
    {
        using var key = ECDsa.Create();
        var request = new CertificateRequest("CN=devkit-test-no-private-key", key, HashAlgorithmName.SHA256);
        using var withKey = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        using var publicOnly = X509CertificateLoader.LoadCertificate(withKey.Export(X509ContentType.Cert));
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        try
        {
            Assert.Throws<CryptographicException>(() => ClientCertificateVault.AddAndVerify(store, publicOnly));
            Assert.Empty(store.Certificates.Find(X509FindType.FindByThumbprint, publicOnly.Thumbprint, validOnly: false));
        }
        finally
        {
            foreach (var cert in store.Certificates.Find(
                         X509FindType.FindByThumbprint, publicOnly.Thumbprint, validOnly: false))
                store.Remove(cert);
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
        Assert.True(ClientEndpoints.Allowed("workspace-draft-session", "POST"));
        Assert.False(ClientEndpoints.Allowed("workspace-draft-session", "GET"));
        Assert.True(ClientEndpoints.Allowed("workspace-layout", "PUT"));
        Assert.True(ClientEndpoints.Allowed("sessions/ses_123/prompt", "POST"));
        Assert.True(ClientEndpoints.Allowed("sessions/ses_123/question/frm_123/reply", "POST"));
        Assert.True(ClientEndpoints.Allowed("sessions/ses_123/question/frm_123/reject", "POST"));
        Assert.False(ClientEndpoints.Allowed("sessions/ses_123/question/frm_123/reject", "DELETE"));
        Assert.True(ClientEndpoints.Allowed("terminal", "GET"));
        Assert.False(ClientEndpoints.Allowed("projects", "POST"));
        Assert.False(ClientEndpoints.Allowed("workspace-sessions", "DELETE"));
        Assert.False(ClientEndpoints.Allowed("workspace-diff", "POST"));
        Assert.False(ClientEndpoints.Allowed("worktrees", "POST"));
        Assert.False(ClientEndpoints.Allowed("registered-projects", "DELETE"));
        Assert.False(ClientEndpoints.Allowed("admin", "GET"));
    }
}
