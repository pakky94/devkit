using System.Diagnostics;
using System.Text.Json;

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
        Assert.Equal(["kb", "opencode", "bundle:ponytail", "mcp:officeimo", "mcp:jira"],
            available.RootElement.EnumerateArray().Select(feature => feature.GetProperty("id").GetString()!).ToArray());
        var bundle = available.RootElement.EnumerateArray().Single(feature => feature.GetProperty("id").GetString() == "bundle:ponytail");
        Assert.Equal(["--bundle", "ponytail"], bundle.GetProperty("initArguments").Deserialize<string[]>()!);

        var init = await workspace.Run(workspace.Root, "init", "--bundle", "ponytail");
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
        var init = await workspace.Run(workspace.Root, "init", "--kb", "--kb-dir", "knowledge", "--opencode", "--bundle", "ponytail");
        init.AssertExitCode(0);
        var installedInstructions = File.ReadAllText(instructions);
        var prefix = installedInstructions[..installedInstructions.IndexOf("<!-- devkit:kb:start -->", StringComparison.Ordinal)];
        const string suffix = "More project instructions\r\n";
        File.AppendAllText(instructions, suffix);
        var page = Path.Combine(workspace.Root, "knowledge", "README.md");
        File.WriteAllText(page, "# Project-owned knowledge\n");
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
        Assert.False(File.Exists(Path.Combine(workspace.Root, ".agents", "skills", "kb-guide", "SKILL.md")));
        Assert.False(File.Exists(Path.Combine(workspace.Root, ".agents", "skills", "ponytail", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".opencode", "agents", "kb-manager.md")));
        Assert.Equal(["opencode"], await ReadInstalledFeatures(workspace, workspace.Root));
        var kbPath = await workspace.Run(workspace.Root, "kb", "path");
        kbPath.AssertExitCode(0);
        Assert.Equal("knowledge", kbPath.Output.TrimEnd());

        (await workspace.Run(workspace.Root, "remove", "--opencode")).AssertExitCode(0);
        Assert.False(File.Exists(Path.Combine(workspace.Root, ".opencode", "agents", "kb-manager.md")));
        Assert.False(File.Exists(manifest));
        (await workspace.Run(workspace.Root, "remove", "--opencode")).AssertExitCode(0);
    }

    [Fact]
    public async Task EditedAssetBlocksTheEntireRemoval()
    {
        using var workspace = new CliWorkspace();
        var init = await workspace.Run(workspace.Root, "init", "--kb", "--bundle", "ponytail");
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
        var args = new[] { "init", "--mcp", "officeimo", "--root", ".", "--mcp", "jira" };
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
    }

    [Fact]
    public async Task JiraUsesGlobalRegistrationWhenProjectConfigIsTracked()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--mcp", "officeimo", "--root", ".")).AssertExitCode(0);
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
        var init = await workspace.Run(workspace.Root, "init", "--mcp", "officeimo", "--root", ".");
        init.AssertExitCode(0);
        Assert.Equal(["."], await ReadFolders(workspace));

        Directory.CreateDirectory(Path.Combine(workspace.Root, "docs"));
        var edit = await workspace.Run(workspace.Root, "mcp", "install", "officeimo", "--root", "docs", "--root", "~/Downloads");
        edit.AssertExitCode(0);
        Assert.Equal(["docs", "~/Downloads"], await ReadFolders(workspace));
        Assert.Equal(["mcp:officeimo"], await ReadInstalledFeatures(workspace, workspace.Root));
        var rootsFile = Path.Combine(workspace.Root, ".devkit", "officeimo", "roots");
        Assert.StartsWith(Path.Combine(workspace.Root, "docs") + Path.PathSeparator, File.ReadAllText(rootsFile));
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
