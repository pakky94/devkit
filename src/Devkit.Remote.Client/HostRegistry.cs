using System.Text.Json;

namespace Devkit.Remote.Client;

public sealed record RemoteHost(string Id, string Name, string Origin, string HostFingerprint, string ClientThumbprint, DateTimeOffset PairedAt);

public sealed class HostRegistry
{
    private readonly string _path;
    private readonly object _gate = new();
    private Dictionary<string, RemoteHost>? _hosts;

    public HostRegistry(string path) => _path = Path.GetFullPath(path);
    public IReadOnlyList<RemoteHost> List()
    {
        lock (_gate) return Load().Values.OrderBy(h => h.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public RemoteHost? Find(string id) { lock (_gate) return Load().GetValueOrDefault(id); }
    public void Add(RemoteHost host)
    {
        lock (_gate) { var all = Load(); all[host.Id] = host; Save(all); }
    }
    public bool Remove(string id)
    {
        lock (_gate) { var all = Load(); if (!all.Remove(id)) return false; Save(all); return true; }
    }
    private Dictionary<string, RemoteHost> Load()
    {
        if (_hosts is not null) return _hosts;
        if (!File.Exists(_path)) return _hosts = new(StringComparer.Ordinal);
        var list = JsonSerializer.Deserialize<RemoteHost[]>(File.ReadAllText(_path)) ?? [];
        return _hosts = list.ToDictionary(h => h.Id, StringComparer.Ordinal);
    }
    private void Save(Dictionary<string, RemoteHost> hosts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(hosts.Values));
        File.Move(temp, _path, overwrite: true);
        _hosts = hosts;
    }
}
