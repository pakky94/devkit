using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace Devkit.Remote;

internal sealed class ClientCertificateStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private HashSet<string>? _fingerprints;

    internal ClientCertificateStore(string path) => _path = Path.GetFullPath(path);

    internal bool IsTrusted(X509Certificate2 certificate)
    {
        var fingerprint = Fingerprint(certificate);
        lock (_gate)
            return Load().Contains(fingerprint);
    }

    internal void Trust(X509Certificate2 certificate)
    {
        var fingerprint = Fingerprint(certificate);
        lock (_gate)
        {
            var fingerprints = Load();
            if (!fingerprints.Add(fingerprint))
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(fingerprints.Order(StringComparer.Ordinal)));
            File.Move(temporary, _path, overwrite: true);
            _fingerprints = fingerprints;
        }
    }

    internal static string Fingerprint(X509Certificate2 certificate) =>
        Convert.ToHexString(SHA256.HashData(certificate.RawData));

    private HashSet<string> Load()
    {
        if (_fingerprints is not null)
            return _fingerprints;
        if (!File.Exists(_path))
            return _fingerprints = new HashSet<string>(StringComparer.Ordinal);

        var values = JsonSerializer.Deserialize<string[]>(File.ReadAllText(_path)) ?? [];
        return _fingerprints = values.Where(value => value.Length == 64 && value.All(Uri.IsHexDigit))
            .ToHashSet(StringComparer.Ordinal);
    }
}
