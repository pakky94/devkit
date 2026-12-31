namespace Devkit.Remote.Client;

public static class HostAddress
{
    public static bool TryParse(string? value, out Uri? address)
    {
        address = null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
            return false;
        address = new UriBuilder(uri) { Path = "", Query = "", Fragment = "" }.Uri;
        return true;
    }

    public static string NormalizeFingerprint(string value)
    {
        var normalized = value.Replace(":", "", StringComparison.Ordinal).Trim().ToUpperInvariant();
        if (normalized.Length != 64 || normalized.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("Expected a SHA-256 certificate fingerprint.", nameof(value));
        return normalized;
    }
}
