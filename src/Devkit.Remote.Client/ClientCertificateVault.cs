using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Devkit.Remote.Client;

/// <summary>Persists private credentials in the OS current-user personal certificate store.</summary>
public sealed class ClientCertificateVault : IClientCertificateVault
{
    private const string FriendlyName = "Devkit Remote client";

    public X509Certificate2 CreateAndStore(string hostId)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN=Devkit Remote client {hostId}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddYears(5));
        using var store = OpenStore();
        store.Add(certificate);
        var stored = store.Certificates.Find(X509FindType.FindByThumbprint, certificate.Thumbprint, validOnly: false)
            .OfType<X509Certificate2>().FirstOrDefault(c => c.HasPrivateKey);
        return stored ?? throw new CryptographicException("The OS certificate store did not retain the client private key.");
    }

    public X509Certificate2? Find(string thumbprint)
    {
        using var store = OpenStore();
        return store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false)
            .OfType<X509Certificate2>().FirstOrDefault(c => c.HasPrivateKey);
    }

    public void Remove(string thumbprint)
    {
        using var store = OpenStore();
        foreach (var cert in store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false))
            store.Remove(cert);
    }

    private static X509Store OpenStore()
    {
        var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        return store;
    }
}
