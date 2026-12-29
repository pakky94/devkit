using System.Text.Json;
using System.Runtime.InteropServices;
using static ManagedAssets;
using static ProjectFiles;

internal static class McpLocalSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal static (string[]? Paths, FileText? Original) Read(string commonDirectory, string integration)
    {
        var file = SettingsFile(commonDirectory, integration);
        if (!File.Exists(file))
            return (null, null);
        var original = FileText.Read(file);
        var settings = JsonSerializer.Deserialize<Settings>(original.Text, JsonOptions);
        if (settings?.Paths is not { Length: > 0 } paths || paths.Any(string.IsNullOrWhiteSpace))
            throw new IOException($"Invalid local MCP path settings: {file}");
        return (paths, original);
    }

    internal static void PlanSave(List<Change> plan, string commonDirectory, string integration, IReadOnlyList<string> paths)
    {
        var (saved, original) = Read(commonDirectory, integration);
        if (saved is not null && saved.SequenceEqual(paths))
        {
            if (plan.Count > 0)
                CheckUnchanged(plan, commonDirectory, integration, original);
            return;
        }
        var content = JsonSerializer.Serialize(new Settings(paths.ToArray()), JsonOptions) + "\n";
        plan.Add(new Change(SettingsFile(commonDirectory, integration), content, original));
    }

    internal static void CheckUnchanged(List<Change> plan, string commonDirectory, string integration, FileText? original) =>
        plan.Add(new Change(SettingsFile(commonDirectory, integration), null, original, CheckOnly: true));

    // Keep an explicitly absolute or home-relative path fixed. Rebase other paths
    // from the caller's directory so they can be resolved in another worktree.
    internal static string FromWorkingDirectory(string path, string workingDirectory, string root) =>
        string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || HomePrefixLength(path) > 0 || workingDirectory == root
            ? path
            : Path.GetRelativePath(root, Path.GetFullPath(path, workingDirectory));

    internal static string ResolvePath(string path, string checkout)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Supply a folder after --root.");
        var homePrefix = HomePrefixLength(path);
        if (homePrefix > 0)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(home))
                throw new IOException("Cannot resolve your home directory. Supply an absolute folder path.");
            path = Path.Join(home, path.AsSpan(homePrefix));
        }
        var fullPath = Path.GetFullPath(path, checkout);
        // macOS exposes the temporary directory through /var, while the
        // filesystem's canonical path is /private/var. Persist one stable,
        // canonical root so generated OfficeIMO settings and callers agree.
        if (OperatingSystem.IsMacOS() && Directory.Exists(fullPath))
        {
            var resolved = realpath(fullPath, IntPtr.Zero);
            if (resolved != IntPtr.Zero)
            {
                try { return Marshal.PtrToStringUTF8(resolved) ?? fullPath; }
                finally { free(resolved); }
            }
        }
        return fullPath;
    }

    private static int HomePrefixLength(string path)
    {
        var separator = path.AsSpan().IndexOfAny(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var firstPart = separator < 0 ? path : path[..separator];
        return firstPart is "~" or "$HOME" or "${HOME}" ? firstPart.Length : 0;
    }

    private static string SettingsFile(string commonDirectory, string integration) =>
        FileTarget(commonDirectory, $"devkit/mcp/{integration}.json");

    [DllImport("libc", SetLastError = true)]
    private static extern IntPtr realpath(string path, IntPtr resolvedPath);

    [DllImport("libc")]
    private static extern void free(IntPtr pointer);

    private sealed record Settings(string[] Paths);
}
