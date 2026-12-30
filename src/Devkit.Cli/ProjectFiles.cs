using System.Diagnostics;
using System.Text;

internal static class ProjectFiles
{
    internal const string KbSetting = ".devkit/kb-path";
    private const string StartMarker = "<!-- devkit:kb:start -->";
    private const string EndMarker = "<!-- devkit:kb:end -->";
    private static readonly Encoding Utf8WithoutBom = new UTF8Encoding(false);

    internal static string RequireGitRoot() => FindGitRoot(Environment.CurrentDirectory)
        ?? throw new IOException("Run this command inside a Git checkout.");

    internal static string GitCommonDirectory(string root)
    {
        var git = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true };
        foreach (var argument in new[] { "rev-parse", "--path-format=absolute", "--git-common-dir" })
            git.ArgumentList.Add(argument);
        using var process = Process.Start(git)!;
        var directory = process.StandardOutput.ReadToEnd().TrimEnd('\r', '\n');
        process.WaitForExit();
        if (process.ExitCode != 0 || !Path.IsPathFullyQualified(directory))
            throw new IOException($"Could not find the shared Git directory for {root}.");
        return Path.TrimEndingDirectorySeparator(directory);
    }

    internal static string? FindGitRoot(string path)
    {
        for (var directory = new DirectoryInfo(path); directory is not null; directory = directory.Parent)
        {
            var marker = Path.Combine(directory.FullName, ".git");
            if (Directory.Exists(marker) || File.Exists(marker))
                return directory.FullName;
        }
        return null;
    }

    internal static string? ConfiguredKbPath(string root)
    {
        var setting = FileTarget(root, KbSetting);
        return File.Exists(setting) ? ResolveKbPath(root, File.ReadAllText(setting).TrimEnd('\r', '\n')) : null;
    }

    internal static IEnumerable<string> EnumerateKbMarkdown(string root)
    {
        var relativeKb = ConfiguredKbPath(root) ?? ResolveKbPath(root, "kb");
        var kb = Path.Combine(root, relativeKb);
        if (!Directory.Exists(kb))
            throw new IOException($"KB directory '{relativeKb}' not found. Run devkit init at the checkout root.");

        return EnumerateMarkdown(kb);
    }

    internal static IEnumerable<string> EnumerateMarkdown(string directory)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false
        };
        return Directory.EnumerateFiles(directory, "*", options).Where(IsMarkdown);
    }

    internal static bool IsMarkdown(string path) =>
        Path.GetExtension(path).Equals(".md", StringComparison.OrdinalIgnoreCase);

    internal static string ResolveKbPath(string root, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains('\r') || path.Contains('\n'))
            throw new IOException("The KB must be a relative directory inside the project.");
        var relative = RelativePath(root, Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, root)));
        var parts = relative.Split('/');
        if (Path.IsPathRooted(relative) || parts[0] is "." or ".." ||
            parts.Any(part => part.Equals(".git", StringComparison.OrdinalIgnoreCase)))
            throw new IOException("The KB must be a directory inside the project, outside Git metadata.");

        var current = root;
        foreach (var part in parts)
        {
            current = Path.Combine(current, part);
            CheckPath(current, directory: true);
            if (Directory.Exists(Path.Combine(current, ".git")) || File.Exists(Path.Combine(current, ".git")))
                throw new IOException($"The KB cannot go through a separate checkout: {current}");
        }
        return relative;
    }

    internal static string FileTarget(string root, string relative)
    {
        var current = root;
        var parts = relative.Split('/');
        for (var i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            CheckPath(current, directory: i < parts.Length - 1);
        }
        return current;
    }

    private static void CheckPath(string path, bool directory)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return; }
        catch (DirectoryNotFoundException) { return; }
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"Refusing to write through a link: {path}");
        if (attributes.HasFlag(FileAttributes.Directory) != directory)
            throw new IOException($"Expected a {(directory ? "directory" : "file")}: {path}");
    }

    internal static string RelativePath(string root, string path) =>
        Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');

    internal static string NormalizeLines(string text) => text.Replace("\r\n", "\n");

    internal static string ReadAsset(string source)
    {
        var path = Path.GetFullPath($"../../toolkit/{source}", AppContext.BaseDirectory);
        if (!File.Exists(path))
            throw new IOException($"Toolkit asset '{source}' not found. Run devkit from the clone's bin/devkit directory.");
        return NormalizeLines(File.ReadAllText(path)).TrimEnd('\n') + "\n";
    }

    internal static string InstructionsBlock(string template) => $"{StartMarker}\n{template}{EndMarker}";

    internal static (int Start, int Length)? FindInstructionsBlock(string text)
    {
        var start = text.IndexOf(StartMarker, StringComparison.Ordinal);
        var end = text.IndexOf(EndMarker, StringComparison.Ordinal);
        if (start < 0 && end < 0)
            return null;
        var afterEnd = end + EndMarker.Length;
        if (start < 0 || end < start || (start > 0 && text[start - 1] != '\n') ||
            (end > 0 && text[end - 1] != '\n') || (afterEnd < text.Length && text[afterEnd] is not ('\r' or '\n')) ||
            text.IndexOf(StartMarker, start + StartMarker.Length, StringComparison.Ordinal) >= 0 ||
            text.IndexOf(EndMarker, afterEnd, StringComparison.Ordinal) >= 0)
            throw new IOException("Incomplete or ambiguous devkit markers in AGENTS.md.");
        return (start, afterEnd - start);
    }

    internal sealed record FileText(string Text, Encoding Encoding)
    {
        internal string Newline => Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

        internal static FileText Read(string path)
        {
            using var reader = new StreamReader(path, Utf8WithoutBom);
            var text = reader.ReadToEnd();
            return new FileText(text, reader.CurrentEncoding);
        }
    }
}
