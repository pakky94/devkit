using System.Diagnostics;
using System.Text.Json;
using Spectre.Console;
using static ManagedAssets;
using static ProjectFiles;

internal static partial class ProjectSetup
{
    internal static string Usage =>
        "Usage:\n  devkit init [path] [--harness <opencode|claude|copilot>]... [--remove-harness <id>]... "
        + "[--kb [--kb-dir <relative-directory>]] [--agent <name>]... [--bundle <name>]... "
        + "[--mcp officeimo --root <folder> [--root <folder> ...]] [--mcp jira] "
        + "[--mcp-mode <officeimo|jira> <direct|codemode|both|none>]... [--dry-run]"
        + $"\n    Bundles: {string.Join(", ", Bundles.Keys)}";
    private const string ManifestPath = ".devkit/project.json";
    private const string KbManagerAgentName = "kb-manager";
    private const string KbSkillTarget = ".agents/skills/kb-guide/SKILL.md";
    private const string OpenCodeAgentTarget = ".opencode/agents/" + GlobalAgents.KbManager + ".md";
    private static readonly string[] LegacyKbSkillTargets =
    [
        ".agents/skills/devkit-kb/SKILL.md",
        ".agents/skills/project-knowledge/SKILL.md"
    ];
    private static readonly string[] KbPageTemplates = ["architecture.md", "requirements.md", "decision.md"];
    private static readonly Asset[] KbAssets = KbAssetsFor(HarnessSupport.All);
    private static readonly Asset[] AgentAssets = HarnessSupport.All
        .Select(harness => new Asset(HarnessSupport.AgentTarget(harness, GlobalAgents.KbManager), GlobalAgents.KbManagerSource))
        .ToArray();
    private static readonly Asset[] OfficeImoCodeModeAssets =
    [
        new(HarnessSupport.SkillTarget(HarnessSupport.OpenCode, "officeimo"), "skills/officeimo/SKILL.md")
    ];
    private static readonly Dictionary<string, Asset[]> Bundles = new(StringComparer.Ordinal)
    {
        ["ponytail"] = BundleAssetsFor("ponytail",
            ("ponytail", "skills/ponytail/SKILL.md"),
            ("ponytail-review", "skills/ponytail-review/SKILL.md"),
            ("ponytail-audit", "skills/ponytail-audit/SKILL.md"))
    };

    internal static int Init(string[] options)
    {
        var dryRun = false;
        var includeKb = false;
        var includeKbManager = false;
        var selectedHarnesses = new HashSet<string>(StringComparer.Ordinal);
        var removedHarnesses = new HashSet<string>(StringComparer.Ordinal);
        var includeOfficeImo = false;
        var removeOfficeImo = false;
        var includeJira = false;
        var removeJira = false;
        var officeImoFolders = new List<string>();
        var requestedMcpModes = new Dictionary<string, string>(StringComparer.Ordinal);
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
                case "--agent" when i + 1 < options.Length && !options[i + 1].StartsWith('-'):
                    var agent = options[++i];
                    if (agent != KbManagerAgentName || includeKbManager)
                        return InitUsage($"Unknown or repeated agent: {agent}");
                    includeKbManager = true;
                    break;
                case "--harness" when i + 1 < options.Length && !options[i + 1].StartsWith('-'):
                    var harness = options[++i];
                    if (!HarnessSupport.All.Contains(harness, StringComparer.Ordinal) || !selectedHarnesses.Add(harness))
                        return InitUsage($"Unknown or repeated harness: {harness}");
                    break;
                case "--remove-harness" when i + 1 < options.Length && !options[i + 1].StartsWith('-'):
                    var removedHarness = options[++i];
                    if (!HarnessSupport.All.Contains(removedHarness, StringComparer.Ordinal) || !removedHarnesses.Add(removedHarness))
                        return InitUsage($"Unknown or repeated harness: {removedHarness}");
                    break;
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
                case "--mcp-mode" when i + 2 < options.Length:
                    var mcpName = options[++i];
                    var mcpMode = options[++i];
                    if (mcpName is not (McpIntegrations.Name or McpIntegrations.JiraName))
                        return InitUsage($"Unknown MCP server: {mcpName}");
                    if (mcpMode is not ("direct" or "codemode" or "both" or "none"))
                        return InitUsage($"Unknown MCP mode: {mcpMode}");
                    if (!requestedMcpModes.TryAdd(mcpName, mcpMode))
                        return InitUsage($"MCP mode was specified more than once: {mcpName}");
                    break;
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
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path ?? "."));
        var gitRoot = FindGitRoot(root);
        if (gitRoot is not null && Path.GetRelativePath(gitRoot, root) != ".")
            throw new IOException($"Initialize at the Git checkout root: {gitRoot}");

        if (requestedMcpModes.TryGetValue(McpIntegrations.Name, out var officeImoMode) && officeImoMode != "none" &&
            !includeOfficeImo)
        {
            if (!McpIntegrations.IsProjectManaged(root) &&
                ProjectSetup.McpMode(root, McpIntegrations.Name) is not ("codemode" or "both"))
                return InitUsage("Install OfficeIMO with --mcp officeimo and --root before changing its access mode.");
            var gitDirectory = gitRoot is null ? Path.Combine(root, ".git") : GitCommonDirectory(root);
            officeImoFolders = [.. (McpLocalSettings.Read(gitDirectory, McpIntegrations.Name).Paths
                ?? McpIntegrations.LegacyProjectFolders(root))];
            if (officeImoFolders.Count == 0)
                return InitUsage("OfficeIMO folder choices are missing. Re-run with --mcp officeimo and explicit --root options.");
            includeOfficeImo = true;
        }
        if (requestedMcpModes.TryGetValue(McpIntegrations.Name, out officeImoMode) && officeImoMode == "none")
            removeOfficeImo = McpIntegrations.IsProjectManaged(root);
        if (requestedMcpModes.TryGetValue(McpIntegrations.JiraName, out var jiraMode) && jiraMode != "none" &&
            !includeJira)
        {
            if (!McpIntegrations.IsJiraManaged(root) &&
                ProjectSetup.McpMode(root, McpIntegrations.JiraName) is not ("codemode" or "both"))
                return InitUsage("Install Jira with --mcp jira before changing its access mode.");
            includeJira = true;
        }
        if (requestedMcpModes.TryGetValue(McpIntegrations.JiraName, out jiraMode) && jiraMode == "none")
            removeJira = McpIntegrations.IsJiraManaged(root);
        if (kbOption is not null && !includeKb)
            return InitUsage("--kb-dir requires --kb.");
        if (includeOfficeImo && officeImoFolders.Count == 0)
            return InitUsage("--mcp officeimo requires at least one --root (use --root . for the project folder).");
        if (!includeOfficeImo && officeImoFolders.Count > 0)
            return InitUsage("--root requires --mcp officeimo.");
        if (selectedHarnesses.Overlaps(removedHarnesses))
            return InitUsage("A harness cannot be selected and removed in the same init command.");

        var harnessFlagsSpecified = selectedHarnesses.Count > 0 || removedHarnesses.Count > 0;
        var interactive = !includeKb && !includeKbManager && !includeOfficeImo && !includeJira &&
            requestedMcpModes.Count == 0 && selectedBundles.Count == 0 && !harnessFlagsSpecified;
        if (interactive && (Console.IsInputRedirected || Console.IsOutputRedirected))
            return InitUsage("Without an interactive terminal, select a harness with --harness and features with --kb, --agent, --bundle, or --mcp.");

        var manifestFile = FileTarget(root, ManifestPath);
        var (existing, manifestText) = ReadManifest<Manifest>(manifestFile);
        var savedHarnesses = existing?.Harnesses ?? [];
        string[] projectHarnesses;
        if (interactive)
        {
            var harnessChoices = HarnessSupport.All.Select(HarnessLabel).ToArray();
            var chosenHarnesses = savedHarnesses.Select(HarnessLabel).ToHashSet(StringComparer.Ordinal);
            while (true)
            {
                var (key, _) = InitMenu.Prompt("[bold]Coding harnesses[/]",
                    "Space: toggle · Enter: continue (select at least one)", harnessChoices, 0, ConsoleKey.RightArrow, chosenHarnesses);
                if (key == ConsoleKey.Enter && chosenHarnesses.Count > 0)
                    break;
                if (key == ConsoleKey.Enter)
                    Console.WriteLine("Select at least one coding harness.");
            }
            projectHarnesses = HarnessSupport.All.Where(harness => chosenHarnesses.Contains(HarnessLabel(harness))).ToArray();

            const string kbChoice = "Markdown knowledge base (with KB skills)";
            const string agentChoice = "KB manager agent";
            var oldOfficeMode = existing?.McpModes?.GetValueOrDefault(McpIntegrations.Name) ??
                (McpIntegrations.IsProjectManaged(root) ? "direct" : "none");
            var oldJiraMode = existing?.McpModes?.GetValueOrDefault(McpIntegrations.JiraName) ??
                (McpIntegrations.IsJiraManaged(root) ? "direct" : "none");
            var officeImoInstalled = oldOfficeMode != "none" || McpIntegrations.IsProjectManaged(root);
            var jiraInstalled = oldJiraMode != "none" || McpIntegrations.IsJiraManaged(root);
            const string officeDirectChoice = "OfficeIMO · direct";
            const string officeCodeChoice = "OfficeIMO · code-mode";
            const string jiraDirectChoice = "Jira · direct";
            const string jiraCodeChoice = "Jira · code-mode";
            var title = officeImoInstalled || jiraInstalled
                ? "[bold]Devkit setup[/] · Choose direct and code-mode access for each MCP"
                : "[bold]Devkit setup[/] · Select features and MCP access modes";
            List<string> choices = [kbChoice, agentChoice, officeDirectChoice, officeCodeChoice, jiraDirectChoice, jiraCodeChoice];
            var chosen = new HashSet<string>(StringComparer.Ordinal);
            if (existing is null || existing.KnowledgeBase)
                chosen.Add(kbChoice);
            if (existing is null || existing.KbManagerAgent)
                chosen.Add(agentChoice);
            if (oldOfficeMode is "direct" or "both")
                chosen.Add(officeDirectChoice);
            if (oldOfficeMode is "codemode" or "both")
                chosen.Add(officeCodeChoice);
            if (oldJiraMode is "direct" or "both")
                chosen.Add(jiraDirectChoice);
            if (oldJiraMode is "codemode" or "both")
                chosen.Add(jiraCodeChoice);
            foreach (var (name, assets) in Bundles)
            {
                var choice = $"Bundle: {name}";
                choices.Add(choice);
                if (existing is not null && assets.Any(asset => existing.Assets.ContainsKey(asset.Target)))
                    chosen.Add(choice);
            }

            var row = 0;
            var officeImoRows = new[] { choices.IndexOf(officeDirectChoice), choices.IndexOf(officeCodeChoice) };
            string[]? savedFolders = null;
            List<string>? draft = null;
            var instructions = "Space: toggle access · Right on OfficeIMO: folders · Enter: continue";
            while (true)
            {
                var (key, focused) = InitMenu.Prompt(title, instructions, choices, row, ConsoleKey.RightArrow, chosen);
                row = focused;
                if (key == ConsoleKey.RightArrow)
                {
                    if (!officeImoRows.Contains(row))
                        continue;
                    draft ??= [.. LoadSavedFolders()];
                    EditOfficeImoFolders(root, draft, savedFolders!.Length == 0);
                    instructions = "Space: toggle access · Right on OfficeIMO: folders · Enter: continue";
                    continue;
                }

                var nextOfficeMode = ChosenMode(chosen.Contains(officeDirectChoice), chosen.Contains(officeCodeChoice));
                var nextJiraMode = ChosenMode(chosen.Contains(jiraDirectChoice), chosen.Contains(jiraCodeChoice));
                requestedMcpModes[McpIntegrations.Name] = nextOfficeMode;
                requestedMcpModes[McpIntegrations.JiraName] = nextJiraMode;
                removeOfficeImo = officeImoInstalled && nextOfficeMode == "none";
                includeOfficeImo = nextOfficeMode != "none" &&
                    (!officeImoInstalled || nextOfficeMode != oldOfficeMode ||
                     (draft is not null && !draft.SequenceEqual(savedFolders!)));
                if (includeOfficeImo)
                {
                    officeImoFolders = draft ?? [.. LoadSavedFolders()];
                    if (officeImoFolders.Count == 0)
                    {
                        instructions = "OfficeIMO needs a folder. Right: configure folders · Space: uncheck";
                        row = officeImoRows[0];
                        continue;
                    }
                }
                break;
            }

            includeKb = chosen.Contains(kbChoice);
            includeKbManager = chosen.Contains(agentChoice);
            var selectedJiraMode = requestedMcpModes[McpIntegrations.JiraName];
            includeJira = selectedJiraMode != "none" && (!jiraInstalled || selectedJiraMode != oldJiraMode);
            removeJira = jiraInstalled && selectedJiraMode == "none";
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
        else if (harnessFlagsSpecified)
        {
            foreach (var harness in savedHarnesses)
                if (!selectedHarnesses.Contains(harness) && !removedHarnesses.Contains(harness))
                    return InitUsage($"Current harness '{harness}' is not accounted for. Pass --harness {harness} to keep it or --remove-harness {harness} to remove it.");
            foreach (var harness in removedHarnesses)
                if (!savedHarnesses.Contains(harness, StringComparer.Ordinal))
                    return InitUsage($"Cannot remove harness '{harness}': it is not currently selected.");
            projectHarnesses = savedHarnesses
                .Concat(selectedHarnesses)
                .Where(harness => !removedHarnesses.Contains(harness))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (projectHarnesses.Length == 0)
                return InitUsage("A project must keep at least one harness selected.");
        }
        else
        {
            if (savedHarnesses.Length == 0)
                return InitUsage("Select at least one harness with --harness <opencode|claude|copilot>.");
            projectHarnesses = savedHarnesses;
        }
        if (requestedMcpModes.Values.Any(mode => mode is "codemode" or "both") &&
            !projectHarnesses.Contains(HarnessSupport.OpenCode, StringComparer.Ordinal))
            return InitUsage("MCP code-mode requires the OpenCode harness in the project.");
        var addingHarnesses = projectHarnesses.Except(savedHarnesses, StringComparer.Ordinal).ToArray();
        if (addingHarnesses.Length > 0)
        {
            if (!removeOfficeImo && !includeOfficeImo && McpIntegrations.IsProjectManaged(root))
            {
                var gitDirectory = gitRoot is null ? Path.Combine(root, ".git") : GitCommonDirectory(root);
                officeImoFolders = [.. (McpLocalSettings.Read(gitDirectory, McpIntegrations.Name).Paths
                    ?? McpIntegrations.LegacyProjectFolders(root))];
                if (officeImoFolders.Count == 0)
                    throw new IOException("Cannot add a harness to the existing OfficeIMO setup because its folder choices are missing. Re-run init with --mcp officeimo and explicit --root options.");
                includeOfficeImo = true;
            }
            if (!removeJira && McpIntegrations.IsJiraManaged(root))
                includeJira = true;
        }
        if (interactive)
            removedHarnesses.UnionWith(savedHarnesses.Except(projectHarnesses, StringComparer.Ordinal));
        foreach (var harness in removedHarnesses)
        {
            var retained = existing?.Assets.Keys
                .Where(target => HarnessSupport.TargetHarness(target) == harness ||
                    (target == ".mcp.json" && (harness is HarnessSupport.Claude or HarnessSupport.Copilot) &&
                     !projectHarnesses.Any(selected => selected is HarnessSupport.Claude or HarnessSupport.Copilot)))
                .Order(StringComparer.Ordinal)
                .ToArray() ?? [];
            if (retained.Length == 0)
                continue;
            Console.WriteLine($"Potentially unused setup retained for {HarnessLabel(harness)}:");
            foreach (var target in retained)
                Console.WriteLine($"  {target}");
        }

        var commonDirectory = includeOfficeImo
            ? gitRoot is null ? Path.Combine(root, ".git") : GitCommonDirectory(root)
            : null;

        var skipProjectOpenCodeAgent = projectHarnesses.Contains(HarnessSupport.OpenCode, StringComparer.Ordinal) &&
            (includeKbManager || existing?.KbManagerAgent == true) && GlobalAgents.IsInstalled(GlobalAgents.KbManager);
        if (skipProjectOpenCodeAgent)
        {
            var localFile = FileTarget(root, OpenCodeAgentTarget);
            Console.WriteLine(File.Exists(localFile) || existing?.Assets.ContainsKey(OpenCodeAgentTarget) == true
                ? $"Keep {OpenCodeAgentTarget}: {GlobalAgents.KbManager} is also installed globally."
                : $"Skip {OpenCodeAgentTarget}: {GlobalAgents.KbManager} is already installed globally.");
        }

        var original = existing ?? new Manifest(1, false, false, [], []);
        var mcpModes = original.McpModes is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(original.McpModes, StringComparer.Ordinal);
        if (includeOfficeImo && (!mcpModes.ContainsKey(McpIntegrations.Name) ||
            (mcpModes[McpIntegrations.Name] == "none" && !requestedMcpModes.ContainsKey(McpIntegrations.Name))))
            mcpModes[McpIntegrations.Name] = "direct";
        if (includeJira && (!mcpModes.ContainsKey(McpIntegrations.JiraName) ||
            (mcpModes[McpIntegrations.JiraName] == "none" && !requestedMcpModes.ContainsKey(McpIntegrations.JiraName))))
            mcpModes[McpIntegrations.JiraName] = "direct";
        foreach (var (name, mode) in requestedMcpModes)
            mcpModes[name] = mode;
        if (removeOfficeImo)
            mcpModes[McpIntegrations.Name] = "none";
        if (removeJira)
            mcpModes[McpIntegrations.JiraName] = "none";
        var next = original with
        {
            KnowledgeBase = original.KnowledgeBase || includeKb,
            KbManagerAgent = original.KbManagerAgent || includeKbManager,
            Harnesses = projectHarnesses,
            McpModes = mcpModes
        };
        var plan = new List<Change>();
        if (HasOfficeImoCodeMode(original.McpModes) && !HasOfficeImoCodeMode(next.McpModes))
            foreach (var asset in OfficeImoCodeModeAssets)
                PlanAssetRemoval(root, asset.Target, asset.ManagedBlock, original, plan);
        string? kbSummary = null;
        if (includeKb || (interactive && !original.KnowledgeBase))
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
            var ticketGuide = FileTarget(root, $"{kb}/tickets/README.md");
            if (!File.Exists(ticketGuide))
                plan.Add(new Change(ticketGuide, ReadAsset("templates/kb/tickets/README.md")));
            if (configured is null)
                plan.Add(new Change(FileTarget(root, KbSetting), kb + "\n"));
        }

        var changed = original.KnowledgeBase != next.KnowledgeBase ||
            original.KbManagerAgent != next.KbManagerAgent ||
            !(original.Harnesses ?? []).SequenceEqual(next.Harnesses ?? [], StringComparer.Ordinal) ||
            !ModesEqual(original.McpModes, next.McpModes);
        var selectedAssets = new List<Asset>();
        if (next.KnowledgeBase)
            selectedAssets.AddRange(KbAssetsFor(projectHarnesses));
        if (next.KbManagerAgent)
            selectedAssets.AddRange(AgentAssets.Where(asset =>
                projectHarnesses.Any(harness => asset.Target == HarnessSupport.AgentTarget(harness, GlobalAgents.KbManager))));
        if (HasOfficeImoCodeMode(next.McpModes))
            selectedAssets.AddRange(OfficeImoCodeModeAssets);
        foreach (var (name, assets) in Bundles)
            if (selectedBundles.Contains(name) || assets.Any(asset => original.Assets.ContainsKey(asset.Target)))
                selectedAssets.AddRange(assets.Where(asset => projectHarnesses.Any(harness =>
                    asset.Target.StartsWith(HarnessSupport.SkillRoot(harness) + "/", StringComparison.Ordinal))));
        if (skipProjectOpenCodeAgent)
            selectedAssets.RemoveAll(asset => asset.Target == OpenCodeAgentTarget);
        foreach (var asset in selectedAssets)
        {
            if (next.Assets.ContainsKey(asset.Target))
                continue;
            if ((asset.Target == KbSkillTarget || asset.Target.EndsWith("/kb-guide/SKILL.md", StringComparison.Ordinal)) &&
                Array.Exists(LegacyKbSkillTargets, next.Assets.ContainsKey))
            {
                Console.WriteLine($"Keep {asset.Target}: run devkit update to rename the installed KB skill to kb-guide.");
                continue;
            }
            var file = FileTarget(root, asset.Target);
            var template = AssetContent(asset.Source, asset.ManagedBlock, asset.Target);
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
            plan.AddRange(McpIntegrations.PlanProjectInstall(root, officeImoFolders, commonDirectory,
                hasGit: gitRoot is not null, harnesses: projectHarnesses,
                registerDirect: mcpModes.GetValueOrDefault(McpIntegrations.Name, "direct") is "direct" or "both"));
        if (removeOfficeImo)
            McpIntegrations.PlanProjectRemoval(root, plan);
        if (includeJira || removeJira)
            McpIntegrations.PlanJira(root, plan, projectHarnesses, remove: removeJira,
                registerDirect: mcpModes.GetValueOrDefault(McpIntegrations.JiraName, "direct") is "direct" or "both");
        if (projectHarnesses.Contains(HarnessSupport.OpenCode, StringComparer.Ordinal) || requestedMcpModes.Count > 0)
            CodeModeMcp.PlanRegistration(root, plan, mcpModes.Values.Any(mode => mode is "codemode" or "both"));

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

    internal static string[] SavedHarnesses(string root)
    {
        var (manifest, _) = ReadManifest<Manifest>(FileTarget(root, ManifestPath));
        if (manifest?.Harnesses is not { Length: > 0 } harnesses)
            throw new IOException("No saved harness selection found. Run devkit init with one or more --harness options first.");
        if (harnesses.Any(harness => !HarnessSupport.All.Contains(harness, StringComparer.Ordinal)))
            throw new IOException("The saved project harness selection is invalid. Rerun devkit init to repair it.");
        return harnesses;
    }

    internal static string[] CodeModeServers(string root)
    {
        var (manifest, _) = ReadManifest<Manifest>(FileTarget(root, ManifestPath));
        if (manifest?.McpModes is null)
            return [];
        return manifest.McpModes
            .Where(pair => pair.Value is "codemode" or "both")
            .Select(pair => pair.Key)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    internal static string McpMode(string root, string name)
    {
        var (manifest, _) = ReadManifest<Manifest>(FileTarget(root, ManifestPath));
        return manifest?.McpModes?.GetValueOrDefault(name) ?? "direct";
    }

    private static bool HasOfficeImoCodeMode(Dictionary<string, string>? modes) =>
        modes?.GetValueOrDefault(McpIntegrations.Name) is "codemode" or "both";

    internal static void PlanMcpModeRemoval(string root, List<Change> plan, IReadOnlyCollection<string> names)
    {
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        var stagedIndex = plan.FindIndex(change => change.File == manifestFile);
        if (stagedIndex >= 0)
        {
            var staged = plan[stagedIndex];
            if (staged.Content is null)
                return;
            manifest = JsonSerializer.Deserialize<Manifest>(staged.Content,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            manifestText = staged.Original;
        }
        if (manifest is null || manifest.McpModes is null)
            return;

        var modes = new Dictionary<string, string>(manifest.McpModes, StringComparer.Ordinal);
        foreach (var name in names)
            modes.Remove(name);
        if (ModesEqual(manifest.McpModes, modes))
            return;
        var updated = manifest with { McpModes = modes.Count == 0 ? null : modes };
        var change = ManifestChange(manifestFile, updated, manifestText);
        if (stagedIndex < 0)
            plan.Add(change);
        else
            plan[stagedIndex] = change;
        CodeModeMcp.PlanRegistration(root, plan, modes.Values.Any(mode => mode is "codemode" or "both"));
    }

    internal static void PlanMcpDirectInstall(string root, List<Change> plan, string name)
    {
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        var stagedIndex = plan.FindIndex(change => change.File == manifestFile);
        if (stagedIndex >= 0)
        {
            var staged = plan[stagedIndex];
            if (staged.Content is null)
                return;
            manifest = JsonSerializer.Deserialize<Manifest>(staged.Content,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            manifestText = staged.Original;
        }
        if (manifest is null || manifest.McpModes is null)
            return;

        var modes = new Dictionary<string, string>(manifest.McpModes, StringComparer.Ordinal);
        modes[name] = modes.GetValueOrDefault(name) switch
        {
            "codemode" => "both",
            "both" => "both",
            _ => "direct"
        };
        if (!ModesEqual(manifest.McpModes, modes))
        {
            var change = ManifestChange(manifestFile, manifest with { McpModes = modes }, manifestText);
            if (stagedIndex < 0)
                plan.Add(change);
            else
                plan[stagedIndex] = change;
        }
        CodeModeMcp.PlanRegistration(root, plan, modes.Values.Any(mode => mode is "codemode" or "both"));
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
        var assets = KbAssets.Concat(AgentAssets).Concat(OfficeImoCodeModeAssets)
            .Concat(Bundles.Values.SelectMany(bundle => bundle));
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

    private static Asset[] KbAssetsFor(IEnumerable<string> harnesses)
    {
        var assets = new List<Asset>();
        var selected = harnesses.ToArray();
        if (selected.Contains(HarnessSupport.OpenCode, StringComparer.Ordinal) ||
            selected.Contains(HarnessSupport.Copilot, StringComparer.Ordinal))
            assets.Add(new Asset("AGENTS.md", "templates/AGENTS.md", ManagedBlock: true));
        if (selected.Contains(HarnessSupport.Claude, StringComparer.Ordinal))
            assets.Add(new Asset("CLAUDE.md", "templates/AGENTS.md", ManagedBlock: true));
        foreach (var harness in selected)
        {
            assets.Add(new Asset(HarnessSupport.SkillTarget(harness, "kb-guide"), "skills/kb-guide/SKILL.md"));
            assets.Add(new Asset(HarnessSupport.SkillTarget(harness, "kb-grill"), "skills/kb-grill/SKILL.md"));
            assets.Add(new Asset(HarnessSupport.SkillTarget(harness, "kb-to-tickets"), "skills/kb-to-tickets/SKILL.md"));
            assets.Add(new Asset(HarnessSupport.SkillTarget(harness, "kb-wayfinder"), "skills/kb-wayfinder/SKILL.md"));
            assets.Add(new Asset(HarnessSupport.SkillTarget(harness, "kb-handoff"), "skills/kb-handoff/SKILL.md"));
        }
        return assets.ToArray();
    }

    private static Asset[] BundleAssetsFor(string name, params (string Skill, string Source)[] skills) =>
        HarnessSupport.All.SelectMany(harness => skills.SelectMany(skill =>
        {
            var assets = new List<Asset>
            {
                new(HarnessSupport.SkillTarget(harness, skill.Skill), skill.Source)
            };
            if (skill.Skill == name)
                assets.Add(new Asset(HarnessSupport.SkillLicenseTarget(harness, name), $"skills/{name}/LICENSE"));
            return assets;
        })).ToArray();

    private static string HarnessLabel(string harness) => HarnessSupport.DisplayName(harness);

    private static string ChosenMode(bool direct, bool codeMode) => (direct, codeMode) switch
    {
        (true, true) => "both",
        (true, false) => "direct",
        (false, true) => "codemode",
        _ => "none"
    };

    private static bool ModesEqual(Dictionary<string, string>? left, Dictionary<string, string>? right) =>
        (left ?? []).Count == (right ?? []).Count &&
        (left ?? []).All(pair => (right ?? []).TryGetValue(pair.Key, out var value) && value == pair.Value);

    private sealed record Asset(string Target, string Source, bool ManagedBlock = false);
    private sealed record Manifest(int Schema, bool KnowledgeBase, bool KbManagerAgent, Dictionary<string, string> Assets,
        string[]? Harnesses = null, Dictionary<string, string>? McpModes = null) : IManifest;
}
