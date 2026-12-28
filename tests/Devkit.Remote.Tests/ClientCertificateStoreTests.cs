using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class ClientCertificateStoreTests
{
    [Fact]
    public void TrustedClientFingerprintsPersistAcrossStoreInstances()
    {
        var root = Path.Combine(Path.GetTempPath(), "devkit-remote-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(root, "clients.json");
            using var key = ECDsa.Create();
            var request = new CertificateRequest("CN=devkit-test-client", key, HashAlgorithmName.SHA256);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
            var store = new ClientCertificateStore(path);

            Assert.False(store.IsTrusted(certificate));
            store.Trust(certificate);

            Assert.True(new ClientCertificateStore(path).IsTrusted(certificate));
            store.Trust(certificate);
            Assert.Equal(1, File.ReadAllText(path).Split(ClientCertificateStore.Fingerprint(certificate)).Length - 1);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
