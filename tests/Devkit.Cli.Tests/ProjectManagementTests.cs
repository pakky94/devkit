using System.Diagnostics;
using System.Text.Json;
using System.Runtime.InteropServices;

namespace Devkit.Cli.Tests;

public sealed class ProjectManagementTests
{
    [Fact]
    public async Task McpDescriptionAdvertisesSettingsBeforeInstallationAndOutsideGit()
    {
        using var workspace = new CliWorkspace();
        var describe = await workspace.Run(workspace.Root, "mcp", "describe", "officeimo", "--json");
        describe.AssertExitCode(0);

        using var result = JsonDocument.Parse(describe.Output);
        var integration = result.RootElement;
        Assert.Equal("officeimo", integration.GetProperty("name").GetString());
        Assert.Equal(["mcp", "install", "officeimo"], integration.GetProperty("installArguments").Deserialize<string[]>()!);
        Assert.Equal(["mcp", "settings", "officeimo"], integration.GetProperty("projectSettingsArguments").Deserialize<string[]>()!);
        var setting = Assert.Single(integration.GetProperty("settings").EnumerateArray());
        Assert.Equal("paths", setting.GetProperty("key").GetString());
        Assert.Equal("--root", setting.GetProperty("option").GetString());
        Assert.Equal("folder", setting.GetProperty("valueType").GetString());
        Assert.True(setting.GetProperty("required").GetBoolean());
        Assert.True(setting.GetProperty("repeatable").GetBoolean());
        Assert.Empty(Directory.EnumerateFileSystemEntries(workspace.Root));
    }

    [Fact]
    public async Task FeatureCatalogWorksOutsideGitAndStatusShowsManagedProjectFeatures()
    {
        using var workspace = new CliWorkspace();
        var catalog = await workspace.Run(workspace.Root, "features", "list", "--json");
        catalog.AssertExitCode(0);
        using var available = JsonDocument.Parse(catalog.Output);
        Assert.Equal(["kb", "agent:kb-manager", "bundle:ponytail", "mcp:officeimo", "mcp:jira"],
            available.RootElement.EnumerateArray().Select(feature => feature.GetProperty("id").GetString()!).ToArray());
        var agent = available.RootElement.EnumerateArray().Single(feature => feature.GetProperty("id").GetString() == "agent:kb-manager");
        Assert.Equal(["--agent", "kb-manager"], agent.GetProperty("initArguments").Deserialize<string[]>()!);
        var bundle = available.RootElement.EnumerateArray().Single(feature => feature.GetProperty("id").GetString() == "bundle:ponytail");
        Assert.Equal(["--bundle", "ponytail"], bundle.GetProperty("initArguments").Deserialize<string[]>()!);

        (await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--opencode")).AssertExitCode(2);
        var init = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--bundle", "ponytail");
        init.AssertExitCode(0);
        var status = await ReadInstalledFeatures(workspace, Path.Combine(workspace.Root, ".agents"));
        Assert.Equal(["bundle:ponytail"], status);
    }

    [Fact]
    public async Task RemovePreviewsAndThenRemovesOnlySelectedGuidance()
    {
        using var workspace = new CliWorkspace();
        var instructions = Path.Combine(workspace.Root, "AGENTS.md");
        File.WriteAllText(instructions, "# Project instructions\r\n\r\n");
        var init = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb", "--kb-dir", "knowledge",
            "--agent", "kb-manager", "--bundle", "ponytail");
        init.AssertExitCode(0);
        var installedInstructions = File.ReadAllText(instructions);
        var prefix = installedInstructions[..installedInstructions.IndexOf("<!-- devkit:kb:start -->", StringComparison.Ordinal)];
        const string suffix = "More project instructions\r\n";
        File.AppendAllText(instructions, suffix);
        var page = Path.Combine(workspace.Root, "knowledge", "README.md");
        File.WriteAllText(page, "# Project-owned knowledge\n");
        var tickets = Directory.CreateDirectory(Path.Combine(workspace.Root, "knowledge", "tickets"));
        var ticket = Path.Combine(tickets.FullName, "task.md");
        const string task = "---\nstatus: open\n---\n# Project-owned ticket\n";
        File.WriteAllText(ticket, task);
        var manifest = Path.Combine(workspace.Root, ".devkit", "project.json");
        var originalManifest = File.ReadAllText(manifest);

        var preview = await workspace.Run(workspace.Root, "remove", "--kb", "--bundle", "ponytail", "--dry-run");
        preview.AssertExitCode(0);
        Assert.Contains("Update AGENTS.md", preview.Output);
        Assert.Contains("Remove .agents/skills/ponytail/SKILL.md", preview.Output);
        Assert.Equal(originalManifest, File.ReadAllText(manifest));
        Assert.Contains("devkit:kb:start", File.ReadAllText(instructions));

        var remove = await workspace.Run(workspace.Root, "remove", "--kb", "--bundle", "ponytail");
        remove.AssertExitCode(0);
        Assert.Equal(prefix + suffix, File.ReadAllText(instructions));
        Assert.Equal("# Project-owned knowledge\n", File.ReadAllText(page));
        Assert.Equal(task, File.ReadAllText(ticket));
        Assert.False(File.Exists(Path.Combine(workspace.Root, ".agents", "skills", "kb-guide", "SKILL.md")));
        Assert.False(File.Exists(Path.Combine(workspace.Root, ".agents", "skills", "kb-to-tickets", "SKILL.md")));
        Assert.False(File.Exists(Path.Combine(workspace.Root, ".agents", "skills", "ponytail", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".opencode", "agents", "kb-manager.md")));
        Assert.Equal(["agent:kb-manager"], await ReadInstalledFeatures(workspace, workspace.Root));
        var kbPath = await workspace.Run(workspace.Root, "kb", "path");
        kbPath.AssertExitCode(0);
        Assert.Equal("knowledge", kbPath.Output.TrimEnd());

        (await workspace.Run(workspace.Root, "remove", "--agent", "kb-manager")).AssertExitCode(0);
        Assert.False(File.Exists(Path.Combine(workspace.Root, ".opencode", "agents", "kb-manager.md")));
        Assert.False(File.Exists(manifest));
        (await workspace.Run(workspace.Root, "remove", "--agent", "kb-manager")).AssertExitCode(0);
    }

    [Fact]
    public async Task EditedAssetBlocksTheEntireRemoval()
    {
        using var workspace = new CliWorkspace();
        var init = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb", "--bundle", "ponytail");
        init.AssertExitCode(0);
        var edited = Path.Combine(workspace.Root, ".agents", "skills", "ponytail-audit", "SKILL.md");
        var clean = Path.Combine(workspace.Root, ".agents", "skills", "ponytail", "SKILL.md");
        File.WriteAllText(edited, "Local edits\n");

        var remove = await workspace.Run(workspace.Root, "remove", "--kb", "--bundle", "ponytail");

        remove.AssertExitCode(1);
        Assert.Contains("Locally edited since installation", remove.Error);
        Assert.Equal("Local edits\n", File.ReadAllText(edited));
        Assert.True(File.Exists(clean));
        Assert.Contains("devkit:kb:start", File.ReadAllText(Path.Combine(workspace.Root, "AGENTS.md")));
        Assert.Equal(["kb", "bundle:ponytail"], await ReadInstalledFeatures(workspace, workspace.Root));
    }

    [Fact]
    public async Task JiraAndOfficeImoCanShareOneManagedOpenCodeConfig()
    {
        using var workspace = new CliWorkspace();
        var config = Path.Combine(workspace.Root, ".opencode", "opencode.jsonc");
        var args = new[] { "init", "--harness", "opencode", "--mcp", "officeimo", "--root", ".", "--mcp", "jira" };
        (await workspace.Run(workspace.Root, [.. args, "--dry-run"])).AssertExitCode(0);
        Assert.False(File.Exists(config));

        (await workspace.Run(workspace.Root, args)).AssertExitCode(0);
        Assert.Equal(["mcp:officeimo", "mcp:jira"], await ReadInstalledFeatures(workspace, workspace.Root));
        using (var json = JsonDocument.Parse(File.ReadAllText(config)))
        {
            var servers = json.RootElement.GetProperty("mcp").GetProperty("servers");
            Assert.Equal("local", servers.GetProperty("officeimo").GetProperty("type").GetString());
            var command = servers.GetProperty("jira").GetProperty("command").Deserialize<string[]>()!;
            Assert.Equal(["mcp", "serve", "jira"], command[^3..]);
        }

        var settings = await workspace.Run(workspace.Root, "mcp", "settings", "jira", "--json");
        settings.AssertExitCode(0);
        using (var json = JsonDocument.Parse(settings.Output))
            Assert.Empty(json.RootElement.GetProperty("approved").EnumerateArray());

        (await workspace.Run(workspace.Root, "remove", "--mcp", "jira", "--mcp", "officeimo")).AssertExitCode(0);
        Assert.DoesNotContain("\"jira\"", File.ReadAllText(config));
        Assert.DoesNotContain("\"officeimo\"", File.ReadAllText(config));
        Assert.Empty(await ReadInstalledFeatures(workspace, workspace.Root));
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(workspace.Root, ".devkit", "project.json")));
        Assert.True(!manifest.RootElement.TryGetProperty("mcpModes", out var modes) ||
            modes.ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task InitMcpInstallRestoresDirectModeAfterExplicitlyDisablingIt()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode")).AssertExitCode(0);
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode",
            "--mcp-mode", "jira", "none")).AssertExitCode(0);

        var install = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--mcp", "jira");

        install.AssertExitCode(0);
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(workspace.Root, ".opencode", "opencode.jsonc")));
        Assert.True(config.RootElement.GetProperty("mcp").GetProperty("servers").TryGetProperty("jira", out _));
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(workspace.Root, ".devkit", "project.json")));
        Assert.Equal("direct", manifest.RootElement.GetProperty("mcpModes").GetProperty("jira").GetString());
    }

    [Fact]
    public async Task JiraAndOfficeImoCanShareAClaudeAndCopilotMcpConfig()
    {
        using var workspace = new CliWorkspace();
        var init = await workspace.Run(workspace.Root, "init", "--harness", "claude", "--harness", "copilot",
            "--mcp", "officeimo", "--root", ".", "--mcp", "jira");
        init.AssertExitCode(0);
        (await workspace.Run(workspace.Root, "doctor")).AssertExitCode(0);
        (await workspace.Run(workspace.Root, "mcp", "update", "officeimo")).AssertExitCode(0);
        (await workspace.Run(workspace.Root, "mcp", "update", "jira")).AssertExitCode(0);

        var config = Path.Combine(workspace.Root, ".mcp.json");
        using (var json = JsonDocument.Parse(File.ReadAllText(config)))
        {
            var servers = json.RootElement.GetProperty("mcpServers");
            Assert.Equal("devkit", servers.GetProperty("officeimo").GetProperty("command").GetString());
            Assert.Equal(["mcp", "serve", "officeimo"],
                servers.GetProperty("officeimo").GetProperty("args").Deserialize<string[]>()!);
            Assert.Equal("devkit", servers.GetProperty("jira").GetProperty("command").GetString());
            Assert.Equal(["mcp", "serve", "jira"],
                servers.GetProperty("jira").GetProperty("args").Deserialize<string[]>()!);
        }

        (await workspace.Run(workspace.Root, "remove", "--mcp", "jira", "--mcp", "officeimo")).AssertExitCode(0);
        Assert.DoesNotContain("\"officeimo\"", File.ReadAllText(config));
        Assert.DoesNotContain("\"jira\"", File.ReadAllText(config));
        Assert.False(File.Exists(Path.Combine(workspace.Root, ".devkit", "mcp.json")));
        Assert.False(File.Exists(Path.Combine(workspace.Root, ".devkit", "jira-mcp.json")));
    }

    [Fact]
    public async Task AddingAHarnessCopiesPreviouslyInstalledMcpFeatures()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode",
            "--mcp", "officeimo", "--root", ".", "--mcp", "jira")).AssertExitCode(0);

        var addHarness = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--harness", "claude");

        addHarness.AssertExitCode(0);
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(workspace.Root, ".mcp.json")));
        var servers = json.RootElement.GetProperty("mcpServers");
        Assert.True(servers.TryGetProperty("officeimo", out _));
        Assert.True(servers.TryGetProperty("jira", out _));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".opencode", "opencode.jsonc")));
    }

    [Fact]
    public async Task RestoreRebuildsOfficeImoRootsForNonOpenCodeHarnesses()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "claude",
            "--mcp", "officeimo", "--root", ".")).AssertExitCode(0);
        var roots = Path.Combine(workspace.Root, ".devkit", "officeimo", "roots");
        File.Delete(roots);

        var restore = await workspace.Run(workspace.Root, "restore");

        restore.AssertExitCode(0);
        Assert.True(File.Exists(roots));
        Assert.Equal(CanonicalPath(workspace.Root) + "\n", File.ReadAllText(roots));
    }

    [Fact]
    public async Task StandaloneMcpUpdatesRequireASavedProjectHarnessSelection()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode")).AssertExitCode(0);
        File.WriteAllText(Path.Combine(workspace.Root, ".devkit", "project.json"),
            """{"schema":1,"knowledgeBase":false,"openCodeAgent":false,"assets":{}}""");

        var officeImo = await workspace.Run(workspace.Root, "mcp", "update", "officeimo");
        var jira = await workspace.Run(workspace.Root, "mcp", "update", "jira");

        officeImo.AssertExitCode(1);
        jira.AssertExitCode(1);
        Assert.Contains("No saved harness selection found", officeImo.Error);
        Assert.Contains("No saved harness selection found", jira.Error);
    }

    [Fact]
    public async Task JiraUsesGlobalRegistrationWhenProjectConfigIsTracked()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--mcp", "officeimo", "--root", ".")).AssertExitCode(0);
        const string relativeConfig = ".opencode/opencode.jsonc";
        var config = Path.Combine(workspace.Root, relativeConfig);
        var original = File.ReadAllText(config);
        var git = new ProcessStartInfo("git") { WorkingDirectory = workspace.Root };
        foreach (var argument in new[] { "add", "--", relativeConfig })
            git.ArgumentList.Add(argument);
        using var gitProcess = Process.Start(git)!;
        await gitProcess.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, gitProcess.ExitCode);

        var project = await workspace.Run(workspace.Root, "mcp", "install", "jira");
        project.AssertExitCode(1);
        Assert.Contains("devkit mcp install jira --global", project.Error);
        Assert.False(File.Exists(Path.Combine(workspace.Root, ".devkit", "jira-mcp.json")));

        (await workspace.Run(workspace.Root, "mcp", "install", "jira", "--global")).AssertExitCode(0);
        Assert.Equal(original, File.ReadAllText(config));
        using var global = JsonDocument.Parse(File.ReadAllText(Path.Combine(workspace.OpenCodeConfig, "opencode.jsonc")));
        var server = global.RootElement.GetProperty("mcp").GetProperty("servers").GetProperty("jira");
        Assert.Equal("local", server.GetProperty("type").GetString());
    }

    [Fact]
    public async Task OfficeImoFolderChoicesCanBeReadReplacedAndRetainedAfterRemoval()
    {
        using var workspace = new CliWorkspace();
        var config = Path.Combine(workspace.Root, ".opencode", "opencode.jsonc");
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllText(config, """
            {
              // Keep this setting
              "model": "unchanged"
            }
            """);
        var init = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--mcp", "officeimo", "--root", ".");
        init.AssertExitCode(0);
        Assert.Equal(["."], await ReadFolders(workspace));

        Directory.CreateDirectory(Path.Combine(workspace.Root, "docs"));
        var edit = await workspace.Run(workspace.Root, "mcp", "install", "officeimo", "--root", "docs", "--root", "~/Downloads");
        edit.AssertExitCode(0);
        Assert.Equal(["docs", "~/Downloads"], await ReadFolders(workspace));
        Assert.Equal(["mcp:officeimo"], await ReadInstalledFeatures(workspace, workspace.Root));
        var rootsFile = Path.Combine(workspace.Root, ".devkit", "officeimo", "roots");
        Assert.StartsWith(CanonicalPath(Path.Combine(workspace.Root, "docs")) + Path.PathSeparator,
            File.ReadAllText(rootsFile));
        var installedConfig = File.ReadAllText(config);

        var preview = await workspace.Run(workspace.Root, "remove", "--mcp", "officeimo", "--dry-run");
        preview.AssertExitCode(0);
        Assert.Equal(installedConfig, File.ReadAllText(config));
        var remove = await workspace.Run(workspace.Root, "remove", "--mcp", "officeimo");
        remove.AssertExitCode(0);
        Assert.DoesNotContain("\"officeimo\"", File.ReadAllText(config));
        Assert.Contains("// Keep this setting", File.ReadAllText(config));
        Assert.Contains("\"model\": \"unchanged\"", File.ReadAllText(config));
        Assert.Empty(await ReadInstalledFeatures(workspace, workspace.Root));
        Assert.Equal(["docs", "~/Downloads"], await ReadFolders(workspace));

        File.WriteAllText(config, installedConfig);
        var removeUnmanaged = await workspace.Run(workspace.Root, "remove", "--mcp", "officeimo");
        removeUnmanaged.AssertExitCode(1);
        Assert.Contains("unmanaged", removeUnmanaged.Error);
        Assert.Equal(installedConfig, File.ReadAllText(config));
    }

    private static string CanonicalPath(string path)
    {
        if (!OperatingSystem.IsMacOS()) return Path.GetFullPath(path);
        var resolved = realpath(path, IntPtr.Zero);
        if (resolved == IntPtr.Zero) return Path.GetFullPath(path);
        try { return Marshal.PtrToStringUTF8(resolved)!; }
        finally { free(resolved); }
    }

    [DllImport("libc", SetLastError = true)]
    private static extern IntPtr realpath(string path, IntPtr resolvedPath);

    [DllImport("libc")]
    private static extern void free(IntPtr pointer);

    private static async Task<string[]> ReadInstalledFeatures(CliWorkspace workspace, string directory)
    {
        var status = await workspace.Run(directory, "features", "status", "--json");
        status.AssertExitCode(0);
        using var result = JsonDocument.Parse(status.Output);
        return result.RootElement.GetProperty("features").EnumerateArray()
            .Where(feature => feature.GetProperty("installed").GetBoolean())
            .Select(feature => feature.GetProperty("id").GetString()!)
            .ToArray();
    }

    private static async Task<string[]> ReadFolders(CliWorkspace workspace)
    {
        var settings = await workspace.Run(workspace.Root, "mcp", "settings", "officeimo", "--json");
        settings.AssertExitCode(0);
        using var result = JsonDocument.Parse(settings.Output);
        return result.RootElement.GetProperty("paths").Deserialize<string[]>()!;
    }
}
