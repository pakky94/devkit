using System.Security.Cryptography;
using System.Text;

namespace Devkit.Remote;

/// <summary>Holds short-lived, single-use enrollment codes in memory.</summary>
internal sealed class PairingCodeRegistry(TimeProvider? timeProvider = null)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _codes = new(StringComparer.Ordinal);

    internal PairingCode Issue()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var code = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var digest = Digest(code);
        var expiresAt = _clock.GetUtcNow() + Lifetime;
        lock (_gate)
        {
            RemoveExpired(_clock.GetUtcNow());
            _codes[digest] = expiresAt;
        }
        return new PairingCode(code, expiresAt);
    }

    internal bool TryConsume(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 128)
            return false;

        var digest = Digest(code);
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            RemoveExpired(now);
            return _codes.Remove(digest, out var expiresAt) && expiresAt > now;
        }
    }

    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (var code in _codes.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToArray())
            _codes.Remove(code);
    }

    private static string Digest(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    internal sealed record PairingCode(string Value, DateTimeOffset ExpiresAt);
}
