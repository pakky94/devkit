using System.ComponentModel;
using System.Runtime.InteropServices;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using static ProjectFiles;

internal static class KbLinkValidation
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseYamlFrontMatter()
        .UsePipeTables()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .UsePreciseSourceLocation()
        .Build();
    private static readonly char[] InvalidPathComponentCharacters = Path.GetInvalidFileNameChars();

    internal static int Run()
    {
        var root = RequireGitRoot();
        var headingsByFile = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var failures = 0;
        foreach (var file in EnumerateKbMarkdown(root).Order(StringComparer.Ordinal))
        {
            var source = RelativePath(root, file);
            MarkdownDocument document;
            try
            {
                document = Parse(file);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"{source}: {error.Message}");
                failures++;
                continue;
            }

            if (!headingsByFile.ContainsKey(file))
                headingsByFile.Add(file, HeadingIds(document));

            foreach (var link in document.Descendants<LinkInline>())
            {
                if (link.Url is not { } destination || IsInImage(link) || IsExternal(destination))
                    continue;

                try
                {
                    CheckDestination(root, file, destination, headingsByFile);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Console.Error.WriteLine($"{source}:{link.Line + 1}: {destination}: {error.Message}");
                    failures++;
                }
            }
        }

        if (failures == 0)
            Console.WriteLine("OK: no broken KB links found.");
        return failures == 0 ? 0 : 1;
    }

    private static MarkdownDocument Parse(string file) => Markdown.Parse(ReadMarkdownText(file), Pipeline);

    internal static string ReadMarkdownText(string file)
    {
        if (!OperatingSystem.IsWindows())
        {
            // FileAttributes does not distinguish regular files from Unix special files.
            if (LStat(file, out var status) != 0)
                throw new IOException(new Win32Exception(Marshal.GetLastPInvokeError()).Message);
            if ((status.Mode & FileTypeMask) != RegularFile)
                throw new IOException("Markdown input is not a regular file.");
        }
        return File.ReadAllText(file);
    }

    // The .NET runtime's Unix portability layer uses this layout across Unix platforms.
    private const int FileTypeMask = 0xF000;
    private const int RegularFile = 0x8000;

    [DllImport("System.Native", EntryPoint = "SystemNative_LStat", SetLastError = true)]
    private static extern int LStat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out UnixFileStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct UnixFileStatus
    {
        public int Flags;
        public int Mode;
        public uint Uid;
        public uint Gid;
        public long Size;
        public long AccessTime;
        public long AccessTimeNanoseconds;
        public long ModificationTime;
        public long ModificationTimeNanoseconds;
        public long ChangeTime;
        public long ChangeTimeNanoseconds;
        public long BirthTime;
        public long BirthTimeNanoseconds;
        public long Device;
        public long SpecialDevice;
        public long Inode;
        public uint UserFlags;
    }

    private static HashSet<string> HeadingIds(MarkdownDocument document) => document
        .Descendants<HeadingBlock>()
        .Select(heading => heading.GetAttributes().Id)
        .OfType<string>()
        .ToHashSet(StringComparer.Ordinal);

    private static bool IsInImage(LinkInline link)
    {
        for (Inline? inline = link; inline is not null; inline = inline.Parent)
            if (inline is LinkInline { IsImage: true })
                return true;
        return false;
    }

    private static bool IsExternal(string destination)
    {
        var colon = destination.IndexOf(':');
        return destination.StartsWith("//", StringComparison.Ordinal) ||
            (colon > 0 && Uri.CheckSchemeName(destination[..colon]));
    }

    private static void CheckDestination(
        string root, string source, string destination, Dictionary<string, HashSet<string>> headingsByFile)
    {
        var fragmentStart = destination.IndexOf('#');
        var path = fragmentStart < 0 ? destination : destination[..fragmentStart];
        var queryStart = path.IndexOf('?');
        if (queryStart >= 0)
            path = path[..queryStart];

        var fromRoot = path.StartsWith('/');
        var baseDirectory = fromRoot ? root : Path.GetDirectoryName(source)!;
        var relative = path.Length == 0 ? Path.GetFileName(source) :
            Uri.UnescapeDataString(fromRoot ? path[1..] : path);

        var resolved = ResolveTarget(root, baseDirectory, relative);
        if (fragmentStart < 0 || fragmentStart == destination.Length - 1 ||
            !IsMarkdown(relative) || resolved.Attributes.HasFlag(FileAttributes.Directory))
            return;

        if (!headingsByFile.TryGetValue(resolved.Path, out var headings))
        {
            headings = HeadingIds(Parse(resolved.Path));
            headingsByFile.Add(resolved.Path, headings);
        }

        var fragment = Uri.UnescapeDataString(destination[(fragmentStart + 1)..]);
        if (!headings.Contains(fragment))
            throw new IOException($"heading anchor '#{fragment}' not found.");
    }

    internal static (string Path, FileAttributes Attributes) ResolveTarget(string root, string baseDirectory, string relative)
    {
        if (Path.IsPathRooted(relative))
            throw new IOException("target is outside the checkout.");

        var remainingLinks = 40;
        try
        {
            return WalkTarget(root, baseDirectory, relative.Replace(Path.DirectorySeparatorChar, '/'), ref remainingLinks);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new IOException("target not found.", error);
        }
    }

    // Expand one symbolic link at a time so an external target is never opened.
    private static (string Path, FileAttributes Attributes) WalkTarget(
        string root, string current, string relative, ref int remainingLinks)
    {
        var attributes = FileAttributes.Directory;
        foreach (var part in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!attributes.HasFlag(FileAttributes.Directory))
                throw new DirectoryNotFoundException();
            if (part == ".")
                continue;
            if (part == "..")
            {
                if (current == root)
                    throw new IOException("target is outside the checkout.");
                current = Path.GetDirectoryName(current)!;
                continue;
            }
            if (part.IndexOfAny(InvalidPathComponentCharacters) >= 0 ||
                (OperatingSystem.IsWindows() && (part.EndsWith('.') || part.EndsWith(' '))))
                throw new IOException("target contains an invalid path component.");

            current = Path.Join(current, part);
            var linkTarget = new FileInfo(current).LinkTarget;
            if (linkTarget is null)
            {
                attributes = File.GetAttributes(current);
                if (attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("cannot resolve symbolic link.");
                continue;
            }
            if (remainingLinks-- == 0)
                throw new IOException("too many symbolic links.");

            var parent = Path.GetDirectoryName(current)!;
            linkTarget = linkTarget.Replace(Path.DirectorySeparatorChar, '/');
            if (Path.IsPathRooted(linkTarget))
            {
                var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                var normalizedRoot = root.Replace(Path.DirectorySeparatorChar, '/');
                var prefix = normalizedRoot.EndsWith('/') ? normalizedRoot : normalizedRoot + '/';
                if (string.Equals(linkTarget, normalizedRoot, comparison))
                    linkTarget = ".";
                else if (linkTarget.StartsWith(prefix, comparison))
                    linkTarget = linkTarget[prefix.Length..];
                else
                    throw new IOException("target is outside the checkout.");
                parent = root;
            }
            (current, attributes) = WalkTarget(root, parent, linkTarget, ref remainingLinks);
        }
        if (relative.EndsWith('/') && !attributes.HasFlag(FileAttributes.Directory))
            throw new DirectoryNotFoundException();
        return (current, attributes);
    }
}
