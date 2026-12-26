using System.Text.Json;
using Devkit.Jira;
using static ManagedAssets;
using static ProjectFiles;

internal static partial class McpIntegrations
{
    internal const string JiraName = "jira";
    private const string JiraManifestPath = ".devkit/jira-mcp.json";
    private static readonly string[] JiraServerPath = ["mcp", "servers", JiraName];

    internal static int RunJira(string action, string[] options)
    {
        if (options.Distinct().Count() != options.Length || options.Any(option => option is not ("--global" or "--dry-run")))
            return ShowUsage();
        var global = options.Contains("--global");
        var root = global ? GlobalAgents.ConfigRoot() : RequireGitRoot();
        var plan = new List<Change>();
        PlanJira(root, plan, global, requireInstalled: action == "update");
        ShowPlan(root, plan);
        if (!options.Contains("--dry-run"))
            Apply(plan, Path.Combine(root, ".devkit"));
        return 0;
    }

    internal static void PlanJira(string root, List<Change> plan, bool global = false, bool remove = false, bool requireInstalled = false)
    {
        var manifestFile = FileTarget(root, JiraManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        var (config, original, source, entry) = ReadRegistration(root, global, manifest, JiraName, JiraManifestPath);
        var target = RelativePath(root, config);
        var stagedIndex = plan.FindIndex(change => change.File == config);
        if (stagedIndex >= 0)
            source = plan[stagedIndex].Content!;

        if (remove)
        {
            if (manifest is null)
                return;
            if (entry is not null)
                StageConfig(OpenCodeJson.Remove(source, JiraServerPath));
            plan.Add(new Change(manifestFile, null, manifestText));
            return;
        }

        if (requireInstalled && (manifest is null || entry is null))
            throw new IOException("Jira is not registered in this scope. Run devkit mcp install jira.");
        if (!global && FindGitRoot(root) is not null && IsTracked(root, target))
            throw new IOException($"Jira's command contains a machine-specific path. {target} is tracked by Git; run devkit mcp install jira --global instead.");

        var assembly = typeof(McpIntegrations).Assembly.Location;
        var appHost = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "devkit.exe" : "devkit");
        string[] command = File.Exists(appHost)
            ? [appHost, "mcp", "serve", JiraName]
            : ["dotnet", assembly, "mcp", "serve", JiraName];
        var server = JsonSerializer.Serialize(new { type = "local", command });
        var fingerprint = EntryFingerprint(server);
        if (entry is not null && fingerprint == EntryFingerprint(entry))
            return;
        StageConfig(OpenCodeJson.Set(source, JiraServerPath, server, original?.Newline ?? "\n"));
        plan.Add(ManifestChange(manifestFile, new Manifest(1, new() { [target] = fingerprint }), manifestText));

        void StageConfig(string content)
        {
            var change = new Change(config, content, original);
            if (stagedIndex < 0)
                plan.Add(change);
            else
                plan[stagedIndex] = change;
        }
    }

    internal static bool IsJiraManaged(string root) =>
        ReadManifest<Manifest>(FileTarget(root, JiraManifestPath)).Manifest is not null;

    internal static int DescribeJira(string[] options)
    {
        if (options is not ([] or ["--json"]))
            return ShowUsage();
        if (options.Length == 0)
        {
            Console.WriteLine("jira: Read-only self-hosted Jira tools for OpenCode.");
            Console.WriteLine("Install for the OpenCode user: devkit mcp install jira --global [--dry-run]");
            Console.WriteLine("Install for this checkout if its OpenCode config is untracked: devkit mcp install jira [--dry-run]");
            Console.WriteLine("Configure in your browser: devkit mcp configure jira [--name <name>] [--url <https-url>]");
            Console.WriteLine("Read checkout settings: devkit mcp settings jira [--json]");
        }
        else
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                name = JiraName,
                description = "Read-only self-hosted Jira tools for OpenCode.",
                installArguments = new[] { "mcp", "install", JiraName },
                globalOption = "--global",
                configureArguments = new[] { "mcp", "configure", JiraName },
                projectSettingsArguments = new[] { "mcp", "settings", JiraName },
                settings = new[]
                {
                    new { key = "name", option = "--name", valueType = "string", required = false, repeatable = false, description = "Draft a connection name in the browser." },
                    new { key = "baseUrl", option = "--url", valueType = "url", required = false, repeatable = false, description = "Draft an HTTPS Jira base URL in the browser." }
                }
            }));
        return 0;
    }

    internal static int PrintJiraSettings(string[] options)
    {
        if (options is not ([] or ["--json"]))
            return ShowUsage();
        var settings = new JiraSettings(RequireGitRoot());
        var (state, _) = settings.Read();
        var approvedIds = settings.Approved(state);
        var approved = state.Connections.Where(connection => approvedIds.Contains(connection.Id)).Select(connection => connection.Name).ToArray();
        var (expected, warning) = settings.ReadExpected();
        if (warning is not null)
            Console.Error.WriteLine($"devkit: {warning}");
        if (options.Length > 0)
            Console.WriteLine(JsonSerializer.Serialize(new { approved, expected }));
        else
        {
            Console.WriteLine($"Approved Jira connections: {(approved.Length == 0 ? "(none)" : string.Join(", ", approved))}");
            Console.WriteLine($"Expected Jira connections: {(expected.Length == 0 ? "(none)" : string.Join(", ", expected))}");
        }
        return 0;
    }

    internal static async Task<int> ConfigureJiraAsync(string[] options)
    {
        string? name = null;
        string? url = null;
        for (var index = 0; index < options.Length; index += 2)
        {
            if (index + 1 == options.Length || options[index + 1].StartsWith("--", StringComparison.Ordinal))
                return ShowUsage();
            switch (options[index])
            {
                case "--name" when name is null: name = options[index + 1]; break;
                case "--url" when url is null: url = options[index + 1]; break;
                default: return ShowUsage();
            }
        }
        var settings = new JiraSettings(FindGitRoot(Environment.CurrentDirectory));
        Console.WriteLine(await JiraSetupPage.OpenAsync(settings, name, url, null, CancellationToken.None));
        return 0;
    }
}
