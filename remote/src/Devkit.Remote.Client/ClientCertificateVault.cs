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
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddYears(5));
        // Store APIs on Windows and macOS persist an imported key more consistently than
        // a key still attached to the temporary ECDsa instance used by CreateSelfSigned.
        using var certificate = X509CertificateLoader.LoadPkcs12(
            created.Export(X509ContentType.Pkcs12), password: null,
            X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.Exportable);
        using var store = OpenStore();
        return AddAndVerify(store, certificate);
    }

    internal static X509Certificate2 AddAndVerify(X509Store store, X509Certificate2 certificate)
    {
        store.Add(certificate);
        try
        {
            var stored = FindStoredPrivateKey(store, certificate.Thumbprint);
            return stored ?? throw new CryptographicException("The OS certificate store did not retain the client private key.");
        }
        catch
        {
            foreach (var added in store.Certificates.Find(
                         X509FindType.FindByThumbprint, certificate.Thumbprint, validOnly: false))
                store.Remove(added);
            throw;
        }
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

    internal static X509Certificate2? FindStoredPrivateKey(X509Store store, string thumbprint) =>
        store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false)
            .OfType<X509Certificate2>().FirstOrDefault(c => c.HasPrivateKey);
}
