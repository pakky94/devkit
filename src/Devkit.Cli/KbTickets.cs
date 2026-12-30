using Markdig;
using Markdig.Extensions.Yaml;
using Markdig.Renderers;
using Markdig.Syntax;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using static ProjectFiles;

internal static class KbTickets
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UseYamlFrontMatter().Build();
    private static readonly IDeserializer MetadataReader = new DeserializerBuilder()
        .WithDuplicateKeyChecking()
        .WithMaximumRecursion(32)
        .IgnoreUnmatchedProperties()
        .Build();

    internal static int ListReady(string? subfolder = null)
    {
        var root = RequireGitRoot();
        var kb = ConfiguredKbPath(root) ?? ResolveKbPath(root, "kb");
        var directory = Path.GetFullPath(Path.Combine(root, kb, "tickets"));
        FileAttributes attributes;
        try { attributes = File.GetAttributes(directory); }
        catch (FileNotFoundException) when (subfolder is null) { return 0; }
        catch (DirectoryNotFoundException) when (subfolder is null) { return 0; }
        if (!attributes.HasFlag(FileAttributes.Directory) || attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException($"{RelativePath(root, directory)}: expected a directory, not a file or symbolic link.");

        var directoryEntries = new Dictionary<string, ILookup<string, string>>(StringComparer.Ordinal);
        directory = CanonicalPath(directory);
        var trackerPrefix = directory + Path.DirectorySeparatorChar;
        var scope = directory;
        if (subfolder is not null)
        {
            if (string.IsNullOrWhiteSpace(subfolder) || Path.IsPathRooted(subfolder))
                throw new IOException("--under expects a relative subfolder of tickets/.");
            var target = KbLinkValidation.ResolveTarget(directory, directory, subfolder);
            scope = CanonicalPath(target.Path);
            if (!scope.StartsWith(trackerPrefix, StringComparison.Ordinal) || !target.Attributes.HasFlag(FileAttributes.Directory))
                throw new IOException($"--under '{subfolder}': expected a subfolder of tickets/.");
        }

        var ticketsByFile = new Dictionary<string, Ticket?>(StringComparer.Ordinal);
        var tickets = new List<Ticket>();
        var exitCode = 0;
        var files = EnumerateMarkdown(scope)
            .Where(IsTicketFile)
            .Select(file => (File: file, Path: RelativePath(root, file)))
            .OrderBy(file => file.Path, StringComparer.Ordinal);
        foreach (var (file, path) in files)
            LoadTicket(file, path);
        var selectedTicketCount = tickets.Count;

        // A scoped query adds external blockers to this list as it discovers them.
        for (var index = 0; index < tickets.Count; index++)
        {
            var ticket = tickets[index];
            foreach (var reference in ticket.Blockers)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(reference) || Path.IsPathRooted(reference))
                        throw new IOException("expected a relative ticket path.");
                    var target = KbLinkValidation.ResolveTarget(root, Path.GetDirectoryName(ticket.File)!, reference);
                    if (!ticketsByFile.TryGetValue(target.Path, out var blocker))
                    {
                        var file = CanonicalPath(target.Path);
                        if (!ticketsByFile.TryGetValue(file, out blocker) && subfolder is not null &&
                            file.StartsWith(trackerPrefix, StringComparison.Ordinal) &&
                            IsTicketFile(file) && !target.Attributes.HasFlag(FileAttributes.Directory))
                            blocker = LoadTicket(file, RelativePath(root, file));
                    }
                    if (blocker is null)
                        throw new IOException("target is not a valid ticket in this tracker.");

                    blocker.Dependents.Add(ticket);
                    ticket.RemainingBlockers++;
                    ticket.HasUnfinishedBlocker |= blocker.Status != "done";
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Console.Error.WriteLine($"{ticket.Path}: blocked_by '{reference}': {error.Message}");
                    ticket.HasDependencyError = true;
                    exitCode = 1;
                }
            }
        }

        // Walk blockers before their dependents to propagate errors without recursing through long chains.
        var pending = new Queue<Ticket>(tickets.Where(ticket => ticket.RemainingBlockers == 0));
        while (pending.TryDequeue(out var blocker))
        {
            foreach (var dependent in blocker.Dependents)
            {
                dependent.HasDependencyError |= blocker.HasDependencyError;
                if (--dependent.RemainingBlockers == 0)
                    pending.Enqueue(dependent);
            }
        }

        for (var index = 0; index < tickets.Count; index++)
        {
            var ticket = tickets[index];
            if (ticket.RemainingBlockers != 0)
            {
                Console.Error.WriteLine($"{ticket.Path}: ticket is in a dependency cycle or depends on one.");
                exitCode = 1;
            }
            else if (index < selectedTicketCount && ticket.Status == "open" &&
                !ticket.HasUnfinishedBlocker && !ticket.HasDependencyError)
            {
                Console.WriteLine($"{ticket.Path}: {ticket.Title}");
            }
        }

        return exitCode;

        string CanonicalPath(string path)
        {
            var current = root;
            foreach (var part in RelativePath(root, path).Split('/'))
            {
                if (part == ".")
                    continue;
                if (!directoryEntries.TryGetValue(current, out var entries))
                {
                    entries = Directory.EnumerateFileSystemEntries(current)
                        .Select(entry => Path.GetFileName(entry))
                        .ToLookup(name => name.Normalize(), StringComparer.OrdinalIgnoreCase);
                    directoryEntries.Add(current, entries);
                }

                // The resolver already checked existence. Prefer exact names so case-sensitive
                // volumes can still have distinct tickets whose names differ only by case.
                var spellings = entries[part.Normalize()];
                if (!spellings.Contains(part, StringComparer.Ordinal) && spellings.Count() == 1)
                    current = Path.Join(current, spellings.First());
                else
                    current = Path.Join(current, part);
            }
            return current;
        }

        Ticket? LoadTicket(string file, string path)
        {
            Ticket? ticket = null;
            try
            {
                ticket = ReadTicket(file, path);
                tickets.Add(ticket);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or YamlException)
            {
                Console.Error.WriteLine($"{path}: {error.Message}");
                exitCode = 1;
            }
            ticketsByFile.Add(file, ticket);
            return ticket;
        }
    }

    private static bool IsTicketFile(string file) =>
        IsMarkdown(file) && !Path.GetFileName(file).Equals("README.md", StringComparison.OrdinalIgnoreCase);

    private static Ticket ReadTicket(string file, string path)
    {
        var text = KbLinkValidation.ReadMarkdownText(file);
        var document = Markdown.Parse(text, Pipeline);
        if (document.FirstOrDefault() is not YamlFrontMatterBlock frontMatter)
            throw new IOException("expected YAML front matter at the top of the ticket.");
        var metadata = MetadataReader.Deserialize<TicketMetadata>(frontMatter.Lines.ToString());
        if (metadata?.Status is not ("open" or "in-progress" or "done"))
            throw new IOException("status must be open, in-progress, or done.");
        if (metadata.BlockedBy is null)
            throw new IOException("blocked_by must be a list of relative ticket paths.");

        var heading = document.OfType<HeadingBlock>().FirstOrDefault(block => block.Level == 1);
        if (heading is null)
            throw new IOException("expected a level-one heading for the ticket title.");
        using var output = new StringWriter();
        var renderer = new HtmlRenderer(output)
        {
            EnableHtmlForBlock = false,
            EnableHtmlForInline = false,
            EnableHtmlEscape = false
        };
        renderer.Render(heading);
        var title = output.ToString().Trim();
        if (string.IsNullOrWhiteSpace(title))
            throw new IOException("expected a level-one heading for the ticket title.");
        title = title.ReplaceLineEndings(" ");
        return new Ticket(file, path, title, metadata.Status, metadata.BlockedBy);
    }

    private sealed class TicketMetadata
    {
        [YamlMember(Alias = "status")]
        public string? Status { get; set; }

        [YamlMember(Alias = "blocked_by")]
        public List<string>? BlockedBy { get; set; } = [];
    }

    private sealed record Ticket(string File, string Path, string Title, string Status, IReadOnlyList<string> Blockers)
    {
        internal List<Ticket> Dependents { get; } = [];
        internal int RemainingBlockers { get; set; }
        internal bool HasUnfinishedBlocker { get; set; }
        internal bool HasDependencyError { get; set; }
    }
}
