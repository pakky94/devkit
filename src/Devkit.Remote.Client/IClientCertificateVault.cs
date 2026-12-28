using System.Security.Cryptography.X509Certificates;

namespace Devkit.Remote.Client;

public interface IClientCertificateVault
{
    X509Certificate2 CreateAndStore(string hostId);
    X509Certificate2? Find(string thumbprint);
    void Remove(string thumbprint);
}
