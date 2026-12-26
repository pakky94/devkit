using Spectre.Console;
using static ManagedAssets;
using static ProjectFiles;

internal static class GlobalAgents
{
    internal const string InstallUsage = "devkit agents install [<agent> ...] [--dry-run]";
    internal const string KbManager = "kb-manager";
    internal const string KbManagerSource = "agents/" + KbManager + ".md";
    private const string ManifestPath = ".devkit/agents.json";
    private static readonly Dictionary<string, string> Sources = new(StringComparer.Ordinal)
    {
        [KbManager] = KbManagerSource
    };

    internal static int Install(string[] options)
    {
        var dryRun = false;
        var selected = new List<string>();
        foreach (var option in options)
        {
            if (option == "--dry-run" && !dryRun)
                dryRun = true;
            else if (Sources.ContainsKey(option) && !selected.Contains(option))
                selected.Add(option);
            else
                return ShowUsage($"Unknown or repeated argument: {option}");
        }

        var interactive = selected.Count == 0;
        if (interactive)
        {
            if (Console.IsInputRedirected || Console.IsOutputRedirected)
                return ShowUsage("Without an interactive terminal, name the agents to install.");
            selected = AnsiConsole.Prompt(new MultiSelectionPrompt<string>()
                .Title("[bold]Select OpenCode agents to install globally[/]")
                .InstructionsText("[grey]Space toggles; Enter continues[/]")
                .NotRequired()
                .AddChoices(Sources.Keys));
            if (selected.Count == 0)
                return 0;
        }

        var root = ConfigRoot();
        var manifestFile = FileTarget(root, ManifestPath);
        var (existing, manifestText) = ReadManifest<Manifest>(manifestFile);
        var manifest = existing ?? new Manifest(1, []);
        var project = FindGitRoot(Environment.CurrentDirectory);
        var plan = new List<Change>();
        var conflicts = false;
        Console.WriteLine($"Global OpenCode configuration: {root}");
        foreach (var name in selected)
        {
            var target = Target(name);
            try
            {
                var file = FileTarget(root, target);
                if (manifest.Assets.TryGetValue(target, out var fingerprint))
                {
                    ReadInstalled(file, fingerprint);
                    Console.WriteLine($"Already installed: {name}. Run devkit update --global to refresh it.");
                }
                else
                {
                    if (File.Exists(file))
                        throw new IOException("unmanaged file already exists");
                    var content = ReadAsset(Sources[name]);
                    plan.Add(new Change(file, content));
                    manifest.Assets.Add(target, Fingerprint(content));
                }
                if (project is not null && File.Exists(Path.Combine(project, ".opencode", target)))
                    Console.WriteLine($"Keep .opencode/{target}: this checkout already has a project copy.");
            }
            catch (IOException error)
            {
                Console.Error.WriteLine($"Skip {target}: {error.Message}");
                conflicts = true;
            }
        }
        if (plan.Count == 0)
            return conflicts ? 1 : 0;
        plan.Add(ManifestChange(manifestFile, manifest, manifestText));
        ShowPlan(root, plan);
        if (!dryRun && (!interactive || AnsiConsole.Confirm("Apply these changes?", defaultValue: false)))
            Apply(plan);
        return conflicts ? 1 : 0;
    }

    internal static int Update(bool dryRun)
    {
        var root = ConfigRoot();
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        if (manifest is null)
            throw new IOException("No global devkit agent manifest found. Run devkit agents install first.");
        Console.WriteLine($"Global OpenCode configuration: {root}");
        return Refresh(root, manifestFile, manifest, manifestText, dryRun, target =>
        {
            foreach (var (name, source) in Sources)
                if (Target(name) == target)
                    return (source, false);
            throw new IOException("no longer provided by this clone");
        });
    }

    internal static bool IsInstalled(string name)
    {
        var root = ConfigRoot();
        var target = Target(name);
        var (manifest, _) = ReadManifest<Manifest>(FileTarget(root, ManifestPath));
        return manifest?.Assets.ContainsKey(target) == true && File.Exists(FileTarget(root, target));
    }

    private static string Target(string name) => $"agents/{name}.md";

    internal static string ConfigRoot()
    {
        var overridePath = Environment.GetEnvironmentVariable("OPENCODE_CONFIG_DIR");
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            if (!Path.IsPathFullyQualified(overridePath))
                throw new IOException("Set OPENCODE_CONFIG_DIR to an absolute directory.");
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(overridePath));
        }
        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (configHome is null || !Path.IsPathFullyQualified(configHome))
            configHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.GetFullPath(Path.Combine(configHome, "opencode"));
    }

    private static int ShowUsage(string error)
    {
        Console.Error.WriteLine(error);
        Console.Error.WriteLine($"Usage: {InstallUsage}");
        Console.Error.WriteLine($"Available agents: {string.Join(", ", Sources.Keys)}");
        return 2;
    }

    private sealed record Manifest(int Schema, Dictionary<string, string> Assets) : IManifest;
}
