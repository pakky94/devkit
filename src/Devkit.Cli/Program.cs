using System.ComponentModel;
using System.Text.Json;
using Devkit.Jira;
using static ProjectFiles;

try
{
    return args switch
    {
        ["init", .. var options] => ProjectSetup.Init(options),
        ["features", "list", .. var options] => ProjectSetup.ListFeatures(options, showStatus: false),
        ["features", "status", .. var options] => ProjectSetup.ListFeatures(options, showStatus: true),
        ["remove", .. var options] => ProjectSetup.Remove(options),
        ["agents", "install", .. var options] => GlobalAgents.Install(options),
        ["mcp", "serve", "codemode"] => await CodeModeMcp.ServeAsync(),
        ["mcp", "serve", "officeimo"] => await McpIntegrations.ServeOfficeImoAsync(),
        ["mcp", "serve", "jira"] => await JiraMcp.ServeAsync(),
        ["mcp", "configure", "jira", .. var options] => await McpIntegrations.ConfigureJiraAsync(options),
        ["mcp", "describe", "jira", .. var options] => McpIntegrations.DescribeJira(options),
        ["mcp", "settings", "jira", .. var options] => McpIntegrations.PrintJiraSettings(options),
        ["mcp", "install" or "update", "jira", .. var options] => McpIntegrations.RunJira(args[1], options),
        ["mcp", "describe", .. var options] => McpIntegrations.Describe(options),
        ["mcp", "settings", .. var options] => McpIntegrations.PrintProjectSettings(options),
        ["mcp", "install" or "update", ..] => McpIntegrations.Run(args[1], args[2..]),
        ["restore"] => ProjectSetup.Restore(dryRun: false),
        ["remote", "pair"] => await RemotePairing.IssueCodeAsync(),
        ["restore", "--dry-run"] => ProjectSetup.Restore(dryRun: true),
        ["doctor"] => Doctor.Run(),
        ["update", "--global"] => GlobalAgents.Update(dryRun: false),
        ["update", "--global", "--dry-run"] or ["update", "--dry-run", "--global"] => GlobalAgents.Update(dryRun: true),
        ["update"] => ProjectSetup.Update(dryRun: false),
        ["update", "--dry-run"] => ProjectSetup.Update(dryRun: true),
        ["kb", "path"] => PrintKbPath(),
        ["kb", "search", var query] when !string.IsNullOrWhiteSpace(query) => Search(query),
        ["kb", "validate"] => KbLinkValidation.Run(),
        ["kb", "tickets", "ready"] => KbTickets.ListReady(),
        ["kb", "tickets", "ready", "--under", var subfolder] => KbTickets.ListReady(subfolder),
        [] or ["--help"] or ["-h"] => Usage(Console.Out, 0),
        _ => Usage(Console.Error, 2)
    };
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException or JsonException or JiraException)
{
    Console.Error.WriteLine($"devkit: {error.Message}");
    return 1;
}

static int PrintKbPath()
{
    var root = RequireGitRoot();
    Console.WriteLine(ConfiguredKbPath(root) ?? "kb");
    return 0;
}

static int Search(string query)
{
    var root = RequireGitRoot();
    foreach (var file in EnumerateKbMarkdown(root))
    {
        var lineNumber = 0;
        string? relativePath = null;
        foreach (var line in File.ReadLines(file))
        {
            ++lineNumber;
            if (line.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                relativePath ??= RelativePath(root, file);
                Console.WriteLine($"{relativePath}:{lineNumber}: {line.Trim()}");
            }
        }
    }
    return 0;
}

static int Usage(TextWriter output, int exitCode)
{
    output.WriteLine(ProjectSetup.Usage + "\n  " + ProjectSetup.ManagementUsage
        + "\n  " + GlobalAgents.InstallUsage + "\n  " + McpIntegrations.Usage
        + "\n  devkit restore [--dry-run]\n  devkit remote pair\n  devkit update [--global] [--dry-run]\n  devkit doctor\n  devkit kb path\n  devkit kb search <query>\n  devkit kb validate\n  devkit kb tickets ready [--under <subfolder>]");
    return exitCode;
}
