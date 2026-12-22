using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Spectre.Console;
using static ProjectFiles;

internal static class ProjectSetup
{
    internal const string Usage = "Usage:\n  devkit init [path] [--kb [--kb-dir <relative-directory>]] [--opencode] [--dry-run]";
    private const string ManifestPath = ".devkit/project.json";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly Asset[] Assets =
    [
        new("AGENTS.md", "templates/AGENTS.md", KnowledgeBase: true, ManagedBlock: true),
        new(".agents/skills/devkit-kb/SKILL.md", "skills/devkit-kb/SKILL.md", KnowledgeBase: true),
        new(".opencode/agents/kb-manager.md", "agents/kb-manager.md", KnowledgeBase: false)
    ];

    internal static int Init(string[] options)
    {
        var dryRun = false;
        var includeKb = false;
        var includeOpenCode = false;
        string? path = null;
        string? kbOption = null;
        for (var i = 0; i < options.Length; i++)
        {
            var option = options[i];
            switch (option)
            {
                case "--dry-run" when !dryRun: dryRun = true; break;
                case "--kb" when !includeKb: includeKb = true; break;
                case "--opencode" when !includeOpenCode: includeOpenCode = true; break;
                case "--kb-dir" when kbOption is null && i + 1 < options.Length && !options[i + 1].StartsWith('-'):
                    kbOption = options[++i];
                    break;
                default:
                    if (path is not null || option.StartsWith('-'))
                        return InitUsage();
                    path = option;
                    break;
            }
        }
        if (kbOption is not null && !includeKb)
            return InitUsage("--kb-dir requires --kb.");

        var interactive = !includeKb && !includeOpenCode;
        if (interactive && (Console.IsInputRedirected || Console.IsOutputRedirected))
            return InitUsage("Without an interactive terminal, select features with --kb and/or --opencode.");

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path ?? "."));
        var gitRoot = FindGitRoot(root);
        if (gitRoot is not null && Path.GetRelativePath(gitRoot, root) != ".")
            throw new IOException($"Initialize at the Git checkout root: {gitRoot}");

        var manifestFile = FileTarget(root, ManifestPath);
        var (existing, manifestText) = ReadManifest(manifestFile);
        if (interactive)
        {
            const string kbChoice = "Markdown knowledge base (with KB skill)";
            const string agentChoice = "OpenCode KB manager agent";
            var prompt = new MultiSelectionPrompt<string>()
                .Title("[bold]Devkit setup[/] · Select features to add (existing features stay installed)")
                .InstructionsText("[grey]Space toggles; Enter continues[/]")
                .AddChoices(kbChoice, agentChoice);
            if (existing is null || existing.KnowledgeBase)
                prompt.Select(kbChoice);
            if (existing is null || existing.OpenCodeAgent)
                prompt.Select(agentChoice);
            var chosen = AnsiConsole.Prompt(prompt);
            includeKb = chosen.Contains(kbChoice);
            includeOpenCode = chosen.Contains(agentChoice);
        }

        var original = existing ?? new Manifest(1, false, false, []);
        var next = original with
        {
            KnowledgeBase = original.KnowledgeBase || includeKb,
            OpenCodeAgent = original.OpenCodeAgent || includeOpenCode
        };
        var plan = new List<Change>();
        string? kbSummary = null;
        if (includeKb)
        {
            var configured = ConfiguredKbPath(root);
            if (interactive && configured is null)
                kbOption = AnsiConsole.Prompt(new TextPrompt<string>("[bold]KB directory[/] (new or existing, relative to the project root):")
                    .DefaultValue("kb"));
            var kb = kbOption is null && configured is not null ? configured : ResolveKbPath(root, kbOption ?? "kb");
            if (configured is not null && Path.GetRelativePath(Path.Combine(root, configured), Path.Combine(root, kb)) != ".")
                throw new IOException($"The KB is already configured at '{configured}'. Initialization does not move it.");
            kb = configured ?? kb;
            kbSummary = $"{(Directory.Exists(Path.Combine(root, kb)) ? "Use existing" : "Set up")} KB directory: {kb}";
            if (!original.KnowledgeBase)
            {
                var index = FileTarget(root, $"{kb}/README.md");
                if (!File.Exists(index))
                    plan.Add(new Change(index, ReadAsset("templates/kb/README.md")));
            }
            if (configured is null)
                plan.Add(new Change(FileTarget(root, KbSetting), kb + "\n"));
        }

        var changed = original != next;
        foreach (var asset in Assets)
        {
            if (!(asset.KnowledgeBase ? includeKb : includeOpenCode) || next.Assets.ContainsKey(asset.Target))
                continue;
            var file = FileTarget(root, asset.Target);
            var template = AssetContent(asset);
            if (File.Exists(file))
            {
                if (!asset.ManagedBlock)
                    throw new IOException($"Unmanaged file already exists: {asset.Target}. Review and move it aside before initializing.");
                var current = FileText.Read(file);
                if (FindInstructionsBlock(current.Text) is not null)
                    throw new IOException("Unmanaged devkit block already exists in AGENTS.md. Review and remove only that block before initializing.");
                var separator = current.Text.Length == 0 ? "" : current.Text.EndsWith('\n') ? current.Newline : current.Newline + current.Newline;
                plan.Add(new Change(file, current.Text + separator + (template + "\n").Replace("\n", current.Newline), current));
            }
            else
                plan.Add(new Change(file, asset.ManagedBlock ? template + "\n" : template));

            next.Assets.Add(asset.Target, Fingerprint(template));
            changed = true;
        }
        if (changed)
            plan.Add(ManifestChange(manifestFile, next, manifestText));

        if (kbSummary is not null && (interactive || plan.Count > 0))
            Console.WriteLine(kbSummary);
        if (gitRoot is null)
            Console.WriteLine($"Initialize Git repository: {root}");
        ShowPlan(root, plan);
        if (dryRun || plan.Count == 0)
            return 0;
        if (interactive && !AnsiConsole.Confirm("Apply these changes?", defaultValue: false))
        {
            Console.WriteLine("Cancelled. No changes written.");
            return 0;
        }
        if (gitRoot is null && !InitGit(root))
            return 1;
        Apply(plan);
        return 0;
    }

    internal static int Update(bool dryRun)
    {
        var root = RequireGitRoot();
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest(manifestFile);
        if (manifest is null)
            throw new IOException("No devkit manifest found. Run devkit init first.");
        var plan = new List<Change>();
        var conflicts = false;
        foreach (var (target, installedFingerprint) in manifest.Assets.ToArray())
        {
            try
            {
                var asset = Array.Find(Assets, entry => entry.Target == target)
                    ?? throw new IOException("no longer provided by this clone");
                var file = FileTarget(root, target);
                if (!File.Exists(file))
                    throw new IOException("installed file is missing");
                var current = FileText.Read(file);
                var (start, length) = asset.ManagedBlock
                    ? FindInstructionsBlock(current.Text) ?? throw new IOException("managed block is missing")
                    : (0, current.Text.Length);
                if (Fingerprint(NormalizeLines(current.Text.Substring(start, length))) != installedFingerprint)
                    throw new IOException("locally edited since installation");
                var template = AssetContent(asset);
                var fingerprint = Fingerprint(template);
                if (fingerprint == installedFingerprint)
                    continue;

                var replacement = template.Replace("\n", current.Newline);
                plan.Add(new Change(file, string.Concat(current.Text.AsSpan(0, start), replacement, current.Text.AsSpan(start + length)), current));
                manifest.Assets[target] = fingerprint;
            }
            catch (IOException error)
            {
                Console.Error.WriteLine($"Skip {target}: {error.Message}");
                conflicts = true;
            }
        }
        if (plan.Count > 0)
            plan.Add(ManifestChange(manifestFile, manifest, manifestText));
        ShowPlan(root, plan);
        if (!dryRun)
            Apply(plan);
        return conflicts ? 1 : 0;
    }

    private static int InitUsage(string? error = null)
    {
        if (error is not null)
            Console.Error.WriteLine(error);
        Console.Error.WriteLine(Usage);
        return 2;
    }

    private static bool InitGit(string root)
    {
        var command = new ProcessStartInfo("git") { UseShellExecute = false };
        command.ArgumentList.Add("init");
        command.ArgumentList.Add(root);
        using var git = Process.Start(command)!;
        git.WaitForExit();
        return git.ExitCode == 0;
    }

    private static (Manifest? Manifest, FileText? Original) ReadManifest(string file)
    {
        if (!File.Exists(file))
            return (null, null);
        var original = FileText.Read(file);
        var manifest = JsonSerializer.Deserialize<Manifest>(original.Text, JsonOptions);
        return manifest is { Schema: 1, Assets: not null }
            ? (manifest, original)
            : throw new IOException($"Invalid or unsupported devkit manifest: {file}");
    }

    private static Change ManifestChange(string file, Manifest manifest, FileText? original) =>
        new(file, JsonSerializer.Serialize(manifest, JsonOptions) + "\n", original);

    private static string AssetContent(Asset asset)
    {
        var template = ReadAsset(asset.Source);
        return asset.ManagedBlock ? InstructionsBlock(template) : template;
    }

    private static string Fingerprint(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void ShowPlan(string root, List<Change> plan)
    {
        foreach (var change in plan)
            Console.WriteLine($"{(File.Exists(change.File) ? "Update" : "Create")} {RelativePath(root, change.File)}");
    }

    private static void Apply(List<Change> plan)
    {
        foreach (var change in plan)
        {
            var current = File.Exists(change.File) ? FileText.Read(change.File) : null;
            if (current != change.Original)
                throw new IOException($"File changed after planning: {change.File}");
        }
        foreach (var change in plan)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(change.File)!);
            using var stream = new FileStream(change.File, change.Original is null ? FileMode.CreateNew : FileMode.Truncate);
            using var writer = change.Original is { } original ? new StreamWriter(stream, original.Encoding) : new StreamWriter(stream);
            writer.Write(change.Content);
        }
    }

    private sealed record Asset(string Target, string Source, bool KnowledgeBase, bool ManagedBlock = false);
    private sealed record Manifest(int Schema, bool KnowledgeBase, bool OpenCodeAgent, Dictionary<string, string> Assets);
    private sealed record Change(string File, string Content, FileText? Original = null);
}
