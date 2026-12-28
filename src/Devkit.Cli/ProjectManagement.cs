using System.Text.Json;
using static ManagedAssets;
using static ProjectFiles;

internal static partial class ProjectSetup
{
    internal const string ManagementUsage =
        "devkit features list [--json]\n"
        + "  devkit features status [--json]\n"
        + "  devkit remove [--kb] [--agent <name>]... [--bundle <name>]... [--mcp <name>]... [--dry-run]";

    private static IEnumerable<Feature> Features()
    {
        yield return new("--kb", null, "Markdown knowledge base guidance and skills", KbAssets);
        yield return new("--agent", GlobalAgents.KbManager, "KB manager agent for supported harnesses", AgentAssets);
        foreach (var (name, assets) in Bundles)
            yield return new("--bundle", name, $"{name} project bundle", assets);
        yield return new("--mcp", McpIntegrations.Name, "OfficeIMO document MCP server", OfficeImoCodeModeAssets);
        yield return new("--mcp", McpIntegrations.JiraName, "Read-only Jira MCP server", []);
    }

    internal static int ListFeatures(string[] options, bool showStatus)
    {
        if (options is not ([] or ["--json"]))
            return ManagementError("Pass only --json after features list or features status.");

        var features = Features().ToArray();
        if (!showStatus)
        {
            if (options.Length > 0)
                Console.WriteLine(JsonSerializer.Serialize(features.Select(feature => new
                {
                    id = feature.Id, description = feature.Description, initArguments = feature.Arguments
                })));
            else
                foreach (var feature in features)
                    Console.WriteLine($"{feature.Id}\t{feature.Description}\t{string.Join(' ', feature.Arguments)}");
            return 0;
        }

        var root = RequireGitRoot();
        var (manifest, _) = ReadManifest<Manifest>(FileTarget(root, ManifestPath));
        var status = features.Select(feature => new
        {
            id = feature.Id,
            installed = (feature.Option, feature.Name) switch
            {
                ("--mcp", McpIntegrations.Name) => McpIntegrations.IsProjectManaged(root) ||
                    ProjectSetup.McpMode(root, McpIntegrations.Name) is "codemode" or "both",
                ("--mcp", McpIntegrations.JiraName) => McpIntegrations.IsJiraManaged(root) ||
                    ProjectSetup.McpMode(root, McpIntegrations.JiraName) is "codemode" or "both",
                _ => IsManaged(feature, manifest)
            }
        }).ToArray();
        if (options.Length > 0)
            Console.WriteLine(JsonSerializer.Serialize(new { project = root, harnesses = manifest?.Harnesses ?? [], features = status }));
        else
        {
            Console.WriteLine($"Harnesses: {(manifest?.Harnesses is { Length: > 0 } harnesses ? string.Join(", ", harnesses) : "(none saved)")}");
            foreach (var feature in status)
                Console.WriteLine($"{feature.id}\t{(feature.installed ? "installed" : "not installed")}");
        }
        return 0;
    }

    internal static int Remove(string[] options)
    {
        var features = Features().ToArray();
        var selected = new List<Feature>();
        var dryRun = false;
        for (var i = 0; i < options.Length; i++)
        {
            var option = options[i];
            if (option == "--dry-run" && !dryRun)
            {
                dryRun = true;
                continue;
            }

            var name = (option is "--agent" or "--bundle" or "--mcp") && i + 1 < options.Length ? options[++i] : null;
            var feature = Array.Find(features, feature => feature.Option == option && feature.Name == name);
            if (feature is null || selected.Contains(feature))
                return ManagementError($"Unknown or repeated feature: {option} {name}".TrimEnd());
            selected.Add(feature);
        }
        if (selected.Count == 0)
            return ManagementError("Select at least one feature to remove.");

        var root = RequireGitRoot();
        var plan = new List<Change>();
        if (selected.Any(feature => feature.Assets.Length > 0))
            PlanGuidanceRemoval(root, selected, plan);
        if (selected.Any(feature => feature is { Option: "--mcp", Name: McpIntegrations.Name }))
            McpIntegrations.PlanProjectRemoval(root, plan);
        if (selected.Any(feature => feature is { Option: "--mcp", Name: McpIntegrations.JiraName }))
            McpIntegrations.PlanJira(root, plan, [], remove: true);
        var removedMcps = selected.Where(feature => feature.Option == "--mcp")
            .Select(feature => feature.Name!)
            .ToArray();
        if (removedMcps.Length > 0)
            PlanMcpModeRemoval(root, plan, removedMcps);

        if (plan.Count == 0)
            Console.WriteLine("None of the selected features are managed in this project.");
        ShowPlan(root, plan);
        if (!dryRun)
            Apply(plan, Path.Combine(root, ".devkit"));
        return 0;
    }

    private static void PlanGuidanceRemoval(string root, List<Feature> selected, List<Change> plan)
    {
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        if (manifest is null)
            return;
        var projectFeatures = selected.Where(feature => IsManaged(feature, manifest)).ToArray();
        if (projectFeatures.Length == 0)
            return;

        foreach (var feature in projectFeatures)
        {
            foreach (var asset in feature.Assets)
                PlanAssetRemoval(root, asset.Target, asset.ManagedBlock, manifest, plan);
            if (feature.Option == "--kb")
            {
                foreach (var target in LegacyKbSkillTargets)
                    PlanAssetRemoval(root, target, managedBlock: false, manifest, plan);
                manifest = manifest with { KnowledgeBase = false };
            }
            if (feature.Option == "--agent")
                manifest = manifest with { KbManagerAgent = false };
        }

        plan.Add(manifest is { KnowledgeBase: false, KbManagerAgent: false, Assets.Count: 0 }
            ? new Change(manifestFile, null, manifestText)
            : ManifestChange(manifestFile, manifest, manifestText));
    }

    private static bool IsManaged(Feature feature, Manifest? manifest) =>
        manifest is not null && (feature.Assets.Any(asset => manifest.Assets.ContainsKey(asset.Target))
            || (feature.Option == "--kb" && (manifest.KnowledgeBase || LegacyKbSkillTargets.Any(manifest.Assets.ContainsKey)))
            || (feature.Option == "--agent" && manifest.KbManagerAgent));

    private static void PlanAssetRemoval(string root, string target, bool managedBlock, Manifest manifest, List<Change> plan)
    {
        if (!manifest.Assets.TryGetValue(target, out var fingerprint))
            return;

        var file = FileTarget(root, target);
        if (!File.Exists(file))
            plan.Add(new Change(file, null, CheckOnly: true));
        else
        {
            var (current, start, length) = ReadInstalled(file, fingerprint, managedBlock);
            string? remaining = null;
            if (managedBlock)
            {
                var end = start + length;
                var suffix = current.Text.AsSpan(end);
                if (suffix.StartsWith("\r\n"))
                    end += 2;
                else if (suffix.StartsWith("\n"))
                    end++;
                var text = current.Text.Remove(start, end - start);
                if (text.Length > 0)
                    remaining = text;
            }
            plan.Add(new Change(file, remaining, current));
        }
        manifest.Assets.Remove(target);
    }

    private static int ManagementError(string message)
    {
        Console.Error.WriteLine(message);
        Console.Error.WriteLine("Usage:\n  " + ManagementUsage);
        return 2;
    }

    private sealed record Feature(string Option, string? Name, string Description, Asset[] Assets)
    {
        internal string Id => Name is null ? Option[2..] : $"{Option[2..]}:{Name}";
        internal string[] Arguments => Name is null ? [Option] : [Option, Name];
    }
}
