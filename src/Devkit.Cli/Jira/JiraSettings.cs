using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using static ManagedAssets;
using static ProjectFiles;

namespace Devkit.Jira;

internal sealed class JiraSettings(string? checkout)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string directory = StateDirectory();
    private readonly string? commonDirectory = checkout is null ? null : GitCommonDirectory(checkout);
    internal string? Checkout => checkout;

    internal sealed record Connection(string Name, string BaseUrl, Guid Id, Guid Credential, string? AccountFingerprint = null)
    {
        internal string SecretKey => Fingerprint($"{BaseUrl}\n{Credential:N}");
    }

    internal sealed record State(Connection[] Connections, Dictionary<string, Guid[]> Approvals)
    {
        internal Connection? Find(string name) => Connections.SingleOrDefault(connection => connection.Name == name);
    }

    internal static bool ValidName(string? name) =>
        name is not null && Regex.IsMatch(name, @"\A[a-z0-9][a-z0-9_-]{0,62}\z");

    internal static Uri BaseUri(string address)
    {
        if (address.Length > 2048 || !Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.Host.Length == 0 || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new JiraException("Enter an HTTPS Jira base URL, optionally including its context path.");
        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
    }

    internal (State State, FileText? Original) Read()
    {
        var file = FileTarget(directory, "settings.json");
        var original = File.Exists(file) ? FileText.Read(file) : null;
        if (original is null)
            return (new State([], new(StringComparer.Ordinal)), null);
        var state = JsonSerializer.Deserialize<State>(original.Text, JsonOptions);
        if (state is not { Connections: not null, Approvals: not null })
            throw new JiraException("Devkit's local Jira settings are invalid.");
        return (state, original);
    }

    internal Guid[] Approved(State state)
    {
        var key = CheckoutKey(create: false);
        return key is not null && state.Approvals.TryGetValue(key, out var ids)
            ? state.Connections.Where(connection => HasVerifiedAccount(connection) && ids.Contains(connection.Id))
                .Select(connection => connection.Id).ToArray()
            : [];
    }

    private static bool HasVerifiedAccount(Connection connection) =>
        connection.AccountFingerprint is { } fingerprint && Regex.IsMatch(fingerprint, @"\A[0-9A-F]{64}\z");

    internal (string[] Names, string? Warning) ReadExpected()
    {
        if (checkout is null)
            return ([], null);

        const string path = ".devkit/jira-connections.json";
        const string invalidFormat = $"Ignoring {path}: expected a JSON array of connection names.";
        try
        {
            var file = FileTarget(checkout, path);
            var names = JsonSerializer.Deserialize<string[]>(File.ReadAllText(file));
            return names is null
                ? ([], invalidFormat)
                : (names.Where(ValidName).Distinct().ToArray(), null);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return ([], null);
        }
        catch (JsonException)
        {
            return ([], invalidFormat);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return ([], $"Ignoring {path}: could not read the file.");
        }
    }

    internal void Save(State state, FileText? original, Connection connection, bool? approved)
    {
        var approvals = new Dictionary<string, Guid[]>(state.Approvals, StringComparer.Ordinal);
        var previous = state.Find(connection.Name);
        if (previous is not null && previous.Id != connection.Id)
        {
            // A replacement connection must be approved independently of the old URL and account.
            foreach (var (key, ids) in state.Approvals)
                approvals[key] = ids.Where(id => id != previous.Id).ToArray();
        }

        if (approved is bool grant && CheckoutKey(create: grant) is { } checkoutKey)
        {
            var ids = approvals.GetValueOrDefault(checkoutKey, []).Where(id => id != connection.Id).ToArray();
            if (grant)
                approvals[checkoutKey] = [.. ids, connection.Id];
            else if (ids.Length > 0)
                approvals[checkoutKey] = ids;
            else
                approvals.Remove(checkoutKey);
        }

        var next = state with
        {
            Connections = [.. state.Connections.Where(item => item.Name != connection.Name), connection],
            Approvals = approvals
        };
        Apply([new Change(FileTarget(directory, "settings.json"), JsonSerializer.Serialize(next, JsonOptions) + "\n", original)], directory);
    }

    private static string StateDirectory()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!Path.IsPathFullyQualified(home))
            throw new JiraException("Devkit could not determine the current user's home directory.");
        return Path.Combine(home, ".devkit", "jira");
    }

    private string? CheckoutKey(bool create)
    {
        if (commonDirectory is null)
            return null;
        var marker = FileTarget(commonDirectory, "devkit/jira-checkout");
        if (!File.Exists(marker) && create)
        {
            try { Apply([new Change(marker, $"{Guid.NewGuid():N}\n")], commonDirectory); }
            catch (IOException) when (File.Exists(marker)) { }
        }
        if (!File.Exists(marker))
            return null;
        if (!Guid.TryParseExact(File.ReadAllText(marker).Trim(), "N", out var id))
            throw new JiraException("This clone's Jira approval identifier is invalid.");
        return Fingerprint($"{commonDirectory}\n{id:N}");
    }
}

internal sealed class JiraException(string message) : Exception(message);

internal static class JiraSecrets
{
    internal static async Task<string> ReadAsync(string key, CancellationToken cancellationToken) =>
        await RunAsync("lookup", key, null, cancellationToken)
        ?? throw new JiraException("No Jira PAT is available in the OS credential store. Open Jira setup to supply one.");

    internal static async Task StoreAsync(string key, string token, CancellationToken cancellationToken)
    {
        if (await RunAsync("store", key, token, cancellationToken) is null)
            throw new JiraException("Could not save the PAT to Linux Secret Service. Check that the keyring is unlocked.");
    }

    internal static async Task ClearAsync(string key, CancellationToken cancellationToken) =>
        _ = await RunAsync("clear", key, null, cancellationToken);

    private static async Task<string?> RunAsync(string action, string key, string? value, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
            throw new JiraException("Jira PAT storage currently requires Linux Secret Service.");
        var start = new ProcessStartInfo("secret-tool")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(action);
        if (action == "store")
            start.ArgumentList.Add("--label=Devkit Jira PAT");
        start.ArgumentList.Add("devkit-jira");
        start.ArgumentList.Add(key);
        Process? process;
        try { process = Process.Start(start); }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new JiraException("Install secret-tool and start a desktop Secret Service keyring to use Jira PATs.");
        }
        using (process)
        {
            var output = process!.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            try
            {
                if (value is not null)
                    await process.StandardInput.WriteAsync(value.AsMemory(), cancellationToken);
                process.StandardInput.Close();
                await process.WaitForExitAsync(cancellationToken);
                await error;
                var result = (await output).TrimEnd('\r', '\n');
                return process.ExitCode == 0 && (action != "lookup" || result.Length > 0) ? result : null;
            }
            finally
            {
                if (!process.HasExited)
                    process.Kill();
            }
        }
    }
}
