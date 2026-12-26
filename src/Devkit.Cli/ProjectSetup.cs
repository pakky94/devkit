using System.Diagnostics;
using Spectre.Console;
using static ManagedAssets;
using static ProjectFiles;

internal static partial class ProjectSetup
{
    internal static string Usage =>
        "Usage:\n  devkit init [path] [--kb [--kb-dir <relative-directory>]] [--opencode] [--bundle <name>]... "
        + "[--mcp officeimo --root <folder> [--root <folder> ...]] [--mcp jira] [--dry-run]"
        + $"\n    Bundles: {string.Join(", ", Bundles.Keys)}";
    private const string ManifestPath = ".devkit/project.json";
    private const string KbSkillTarget = ".agents/skills/kb-guide/SKILL.md";
    private const string OpenCodeAgentTarget = ".opencode/agents/" + GlobalAgents.KbManager + ".md";
    private static readonly string[] LegacyKbSkillTargets =
    [
        ".agents/skills/devkit-kb/SKILL.md",
        ".agents/skills/project-knowledge/SKILL.md"
    ];
    private static readonly string[] KbPageTemplates = ["architecture.md", "requirements.md", "decision.md"];
    private static readonly Asset[] KbAssets =
    [
        new("AGENTS.md", "templates/AGENTS.md", ManagedBlock: true),
        new(KbSkillTarget, "skills/kb-guide/SKILL.md"),
        new(".agents/skills/kb-grill/SKILL.md", "skills/kb-grill/SKILL.md")
    ];
    private static readonly Asset OpenCodeAgent = new(OpenCodeAgentTarget, GlobalAgents.KbManagerSource);
    private static readonly Dictionary<string, Asset[]> Bundles = new(StringComparer.Ordinal)
    {
        ["ponytail"] =
        [
            new(".agents/skills/ponytail/SKILL.md", "skills/ponytail/SKILL.md"),
            new(".agents/skills/ponytail/LICENSE", "skills/ponytail/LICENSE"),
            new(".agents/skills/ponytail-review/SKILL.md", "skills/ponytail-review/SKILL.md"),
            new(".agents/skills/ponytail-audit/SKILL.md", "skills/ponytail-audit/SKILL.md")
        ]
    };

    internal static int Init(string[] options)
    {
        var dryRun = false;
        var includeKb = false;
        var includeOpenCode = false;
        var includeOfficeImo = false;
        var removeOfficeImo = false;
        var includeJira = false;
        var removeJira = false;
        var officeImoFolders = new List<string>();
        var selectedBundles = new HashSet<string>(StringComparer.Ordinal);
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
                case "--mcp" when !includeOfficeImo && i + 1 < options.Length && options[i + 1] == McpIntegrations.Name:
                    includeOfficeImo = true;
                    i++;
                    break;
                case "--mcp" when !includeJira && i + 1 < options.Length && options[i + 1] == McpIntegrations.JiraName:
                    includeJira = true;
                    i++;
                    break;
                case "--mcp":
                    return InitUsage("--mcp requires officeimo or jira. Select each at most once.");
                case "--root" when i + 1 < options.Length && !options[i + 1].StartsWith('-'):
                    officeImoFolders.Add(options[++i]);
                    break;
                case "--bundle":
                    if (i + 1 == options.Length || options[i + 1].StartsWith('-'))
                        return InitUsage("--bundle requires a bundle name.");
                    var bundle = options[++i];
                    if (!Bundles.ContainsKey(bundle) || !selectedBundles.Add(bundle))
                        return InitUsage($"Unknown or repeated bundle: {bundle}");
                    break;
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
        if (includeOfficeImo && officeImoFolders.Count == 0)
            return InitUsage("--mcp officeimo requires at least one --root (use --root . for the project folder).");
        if (!includeOfficeImo && officeImoFolders.Count > 0)
            return InitUsage("--root requires --mcp officeimo.");

        var interactive = !includeKb && !includeOpenCode && !includeOfficeImo && !includeJira && selectedBundles.Count == 0;
        if (interactive && (Console.IsInputRedirected || Console.IsOutputRedirected))
            return InitUsage("Without an interactive terminal, select features with --kb, --opencode, --bundle, or --mcp.");

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path ?? "."));
        var gitRoot = FindGitRoot(root);
        if (gitRoot is not null && Path.GetRelativePath(gitRoot, root) != ".")
            throw new IOException($"Initialize at the Git checkout root: {gitRoot}");

        var manifestFile = FileTarget(root, ManifestPath);
        var (existing, manifestText) = ReadManifest<Manifest>(manifestFile);
        if (interactive)
        {
            const string kbChoice = "Markdown knowledge base (with KB skills)";
            const string agentChoice = "OpenCode KB manager agent";
            var officeImoInstalled = McpIntegrations.IsProjectInstalled(root);
            var jiraInstalled = McpIntegrations.IsJiraManaged(root);
            var mcpChoice = officeImoInstalled
                ? "OfficeIMO MCP server for OpenCode (installed)"
                : "OfficeIMO MCP server for OpenCode";
            var jiraChoice = jiraInstalled
                ? "Jira MCP server for OpenCode (installed)"
                : "Jira MCP server for OpenCode";
            var title = officeImoInstalled || jiraInstalled
                ? "[bold]Devkit setup[/] · Uncheck an installed MCP server to remove it from this project"
                : "[bold]Devkit setup[/] · Select features to add";
            List<string> choices = [kbChoice, agentChoice, mcpChoice, jiraChoice];
            var chosen = new HashSet<string>(StringComparer.Ordinal);
            if (existing is null || existing.KnowledgeBase)
                chosen.Add(kbChoice);
            if (existing is null || existing.OpenCodeAgent)
                chosen.Add(agentChoice);
            if (officeImoInstalled)
                chosen.Add(mcpChoice);
            if (jiraInstalled)
                chosen.Add(jiraChoice);
            foreach (var (name, assets) in Bundles)
            {
                var choice = $"Bundle: {name}";
                choices.Add(choice);
                if (existing is not null && assets.Any(asset => existing.Assets.ContainsKey(asset.Target)))
                    chosen.Add(choice);
            }

            var row = 0;
            var officeImoRow = choices.IndexOf(mcpChoice);
            string[]? savedFolders = null;
            List<string>? draft = null;
            var instructions = "Space: toggle · Right on OfficeIMO: folders · Enter: continue";
            while (true)
            {
                var (key, focused) = InitMenu.Prompt(title, instructions, choices, row, ConsoleKey.RightArrow, chosen);
                row = focused;
                if (key == ConsoleKey.RightArrow)
                {
                    if (row != officeImoRow)
                        continue;
                    draft ??= [.. LoadSavedFolders()];
                    EditOfficeImoFolders(root, draft, savedFolders!.Length == 0);
                    instructions = "Space: toggle · Right on OfficeIMO: folders · Enter: continue";
                    continue;
                }

                removeOfficeImo = officeImoInstalled && !chosen.Contains(mcpChoice);
                includeOfficeImo = chosen.Contains(mcpChoice) &&
                    (!officeImoInstalled || (draft is not null && !draft.SequenceEqual(savedFolders!)));
                if (includeOfficeImo)
                {
                    officeImoFolders = draft ?? [.. LoadSavedFolders()];
                    if (officeImoFolders.Count == 0)
                    {
                        instructions = "OfficeIMO needs a folder. Right: configure folders · Space: uncheck";
                        row = officeImoRow;
                        continue;
                    }
                }
                break;
            }

            includeKb = chosen.Contains(kbChoice);
            includeOpenCode = chosen.Contains(agentChoice);
            includeJira = chosen.Contains(jiraChoice) && !jiraInstalled;
            removeJira = jiraInstalled && !chosen.Contains(jiraChoice);
            foreach (var name in Bundles.Keys)
                if (chosen.Contains($"Bundle: {name}"))
                    selectedBundles.Add(name);

            string[] LoadSavedFolders()
            {
                if (savedFolders is null)
                {
                    var gitDirectory = gitRoot is null ? Path.Combine(root, ".git") : GitCommonDirectory(root);
                    savedFolders = McpLocalSettings.Read(gitDirectory, McpIntegrations.Name).Paths ?? [];
                }
                return savedFolders;
            }
        }

        var commonDirectory = includeOfficeImo
            ? gitRoot is null ? Path.Combine(root, ".git") : GitCommonDirectory(root)
            : null;

        if (includeOpenCode && GlobalAgents.IsInstalled(GlobalAgents.KbManager))
        {
            var localFile = FileTarget(root, OpenCodeAgentTarget);
            Console.WriteLine(File.Exists(localFile) || existing?.Assets.ContainsKey(OpenCodeAgentTarget) == true
                ? $"Keep {OpenCodeAgentTarget}: {GlobalAgents.KbManager} is also installed globally."
                : $"Skip {OpenCodeAgentTarget}: {GlobalAgents.KbManager} is already installed globally.");
            includeOpenCode = false;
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
            var kbDirectory = Path.Combine(root, kb);
            var kbExists = Directory.Exists(kbDirectory);
            kbSummary = $"{(kbExists ? "Use existing" : "Set up")} KB directory: {kb}";
            if (!original.KnowledgeBase)
            {
                var index = FileTarget(root, $"{kb}/README.md");
                if (!File.Exists(index))
                {
                    var indexContent = ReadAsset("templates/kb/README.md");
                    if (!kbExists || !Directory.EnumerateFileSystemEntries(kbDirectory).Any())
                    {
                        indexContent += "\nCopy a [page template](_templates/) when you have a topic to document. Use the finished pages as project references.\n";
                        foreach (var template in KbPageTemplates)
                            plan.Add(new Change(FileTarget(root, $"{kb}/_templates/{template}"), ReadAsset($"templates/kb/_templates/{template}")));
                    }
                    plan.Add(new Change(index, indexContent));
                }
            }
            if (configured is null)
                plan.Add(new Change(FileTarget(root, KbSetting), kb + "\n"));
        }

        var changed = original != next;
        var selectedAssets = new List<Asset>();
        if (includeKb)
            selectedAssets.AddRange(KbAssets);
        if (includeOpenCode)
            selectedAssets.Add(OpenCodeAgent);
        foreach (var name in selectedBundles)
            selectedAssets.AddRange(Bundles[name]);
        foreach (var asset in selectedAssets)
        {
            if (next.Assets.ContainsKey(asset.Target))
                continue;
            if (asset.Target == KbSkillTarget && Array.Exists(LegacyKbSkillTargets, next.Assets.ContainsKey))
            {
                Console.WriteLine("Run devkit update to rename the installed KB skill to kb-guide.");
                continue;
            }
            var file = FileTarget(root, asset.Target);
            var template = AssetContent(asset.Source, asset.ManagedBlock);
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
        if (commonDirectory is not null)
            plan.AddRange(McpIntegrations.PlanProjectInstall(root, officeImoFolders, commonDirectory, hasGit: gitRoot is not null));
        if (removeOfficeImo)
            McpIntegrations.PlanProjectRemoval(root, plan);
        if (includeJira || removeJira)
            McpIntegrations.PlanJira(root, plan, remove: removeJira);

        if (kbSummary is not null && (interactive || plan.Count > 0))
            Console.WriteLine(kbSummary);
        if (gitRoot is null && plan.Count > 0)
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
        Apply(plan, Path.Combine(root, ".devkit"), commonDirectory);
        return 0;
    }

    private static void EditOfficeImoFolders(string root, List<string> folders, bool showLegacy)
    {
        if (showLegacy && folders.Count == 0)
        {
            var legacy = McpIntegrations.LegacyProjectFolders(root);
            if (legacy.Length > 0)
            {
                Console.WriteLine("Re-enter the OfficeIMO folders to save them for other worktrees. Use '.' for this checkout.");
                foreach (var folder in legacy)
                    Console.WriteLine($"  Previous OfficeIMO folder: {folder}");
            }
        }

        var row = 0;
        while (true)
        {
            var (key, focused) = InitMenu.Prompt("[bold]OfficeIMO folders[/]",
                "Enter: add or edit a folder · Left: return to features", ["Add folder", .. folders], row, ConsoleKey.LeftArrow);
            row = focused;
            if (key == ConsoleKey.LeftArrow)
                return;
            if (row == 0)
            {
                folders.Add(PromptOfficeImoFolder("New OfficeIMO folder", folders.Count == 0 ? "." : null));
                continue;
            }

            var index = row - 1;
            var (action, actionRow) = InitMenu.Prompt($"[bold]OfficeIMO folder[/]: {Markup.Escape(folders[index])}",
                "Enter: choose · Left: return to folders", ["Edit folder", "Delete folder"], 0, ConsoleKey.LeftArrow);
            if (action == ConsoleKey.LeftArrow)
                continue;
            if (actionRow == 0)
                folders[index] = PromptOfficeImoFolder("Edit OfficeIMO folder", folders[index]);
            else
                folders.RemoveAt(index);
        }
    }

    private static string PromptOfficeImoFolder(string title, string? defaultPath = null)
    {
        var prompt = new TextPrompt<string>($"{title} (absolute or relative to the project):");
        if (defaultPath is not null)
            prompt.DefaultValue(defaultPath);
        return AnsiConsole.Prompt(prompt);
    }

    internal static int Restore(bool dryRun)
    {
        var root = RequireGitRoot();
        var commonDirectory = GitCommonDirectory(root);
        var plan = new List<Change>();
        McpIntegrations.PlanRestore(root, commonDirectory, plan);
        ShowPlan(root, plan);
        if (!dryRun)
            Apply(plan, Path.Combine(root, ".devkit"), commonDirectory);
        if (plan.Count == 0)
            Console.WriteLine("No local files to restore.");
        return 0;
    }

    internal static int Update(bool dryRun)
    {
        var root = RequireGitRoot();
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        if (manifest is null)
            throw new IOException("No devkit manifest found. Run devkit init first.");
        var legacyKbSkillTarget = Array.Find(LegacyKbSkillTargets, manifest.Assets.ContainsKey);
        var rename = legacyKbSkillTarget is null ? null : new AssetRename(legacyKbSkillTarget, KbSkillTarget, "AGENTS.md");
        var assets = KbAssets.Append(OpenCodeAgent).Concat(Bundles.Values.SelectMany(bundle => bundle));
        return Refresh(root, manifestFile, manifest, manifestText, dryRun, target =>
        {
            var asset = assets.FirstOrDefault(entry => entry.Target == target)
                ?? throw new IOException("no longer provided by this clone");
            return (asset.Source, asset.ManagedBlock);
        }, rename);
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

    private sealed record Asset(string Target, string Source, bool ManagedBlock = false);
    private sealed record Manifest(int Schema, bool KnowledgeBase, bool OpenCodeAgent, Dictionary<string, string> Assets) : IManifest;
}
