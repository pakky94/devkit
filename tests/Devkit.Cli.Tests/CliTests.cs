using System.Text.Json;

namespace Devkit.Cli.Tests;

public sealed class CliTests
{
    [Fact]
    public async Task DoctorReportsCleanProjectAndTrackedFileChanges()
    {
        using var workspace = new CliWorkspace();
        var install = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb");
        install.AssertExitCode(0);

        var clean = await workspace.Run(workspace.Root, "doctor");
        clean.AssertExitCode(0);
        Assert.Contains("no Devkit project problems", clean.Output);

        var skill = Path.Combine(workspace.Root, ".agents", "skills", "kb-guide", "SKILL.md");
        File.WriteAllText(skill, "local edits\n");
        var diagnosed = await workspace.Run(workspace.Root, "doctor");
        diagnosed.AssertExitCode(1);
        Assert.Contains(".agents/skills/kb-guide/SKILL.md: tracked file has local edits", diagnosed.Output);
    }

    [Theory]
    [InlineData("direct")]
    [InlineData("codemode")]
    public async Task DoctorChecksEnabledOfficeImoRoots(string mode)
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode",
            "--mcp", "officeimo", "--root", ".", "--mcp-mode", "officeimo", mode)).AssertExitCode(0);

        var roots = Path.Combine(workspace.Root, ".devkit", "officeimo", "roots");
        File.Delete(roots);
        var missing = await workspace.Run(workspace.Root, "doctor");
        missing.AssertExitCode(1);
        Assert.Contains(".devkit/officeimo/roots: runtime folder list is missing", missing.Output);

        (await workspace.Run(workspace.Root, "restore")).AssertExitCode(0);
        await File.WriteAllTextAsync(roots, Path.Combine(workspace.Root, "wrong-folder") + "\n",
            TestContext.Current.CancellationToken);
        var misaligned = await workspace.Run(workspace.Root, "doctor");
        misaligned.AssertExitCode(1);
        Assert.Contains(".devkit/officeimo/roots: does not match the saved OfficeIMO folder choices", misaligned.Output);
    }

    [Fact]
    public async Task InitPreviewsThenCreatesASearchableKb()
    {
        using var workspace = new CliWorkspace();
        var preview = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb", "--kb-dir", "project knowledge", "--dry-run");
        preview.AssertExitCode(0);
        Assert.Contains("Create project knowledge/README.md", preview.Output);
        Assert.Contains("Create .agents/skills/kb-handoff/SKILL.md", preview.Output);
        Assert.Empty(Directory.EnumerateFileSystemEntries(workspace.Root));

        var install = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb", "--kb-dir", "project knowledge");
        install.AssertExitCode(0);
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".devkit", "project.json")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".agents", "skills", "kb-handoff", "SKILL.md")));
        var kb = Path.Combine(workspace.Root, "project knowledge");
        File.WriteAllText(Path.Combine(kb, "retries.md"), "# Retries\nUse bounded Retries.\n");
        File.WriteAllText(Path.Combine(kb, "ignored.txt"), "bounded retries\n");

        var configuredPath = await workspace.Run(kb, "kb", "path");
        configuredPath.AssertExitCode(0);
        Assert.Equal("project knowledge", configuredPath.Output.TrimEnd());

        var search = await workspace.Run(kb, "kb", "search", "bounded retries");
        search.AssertExitCode(0);
        Assert.Equal("project knowledge/retries.md:2: Use bounded Retries.", search.Output.TrimEnd());
    }

    [Fact]
    public async Task BundleConflictLeavesTheProjectUntouched()
    {
        using var workspace = new CliWorkspace();
        var existing = Path.Combine(workspace.Root, ".agents", "skills", "ponytail-audit", "SKILL.md");
        Directory.CreateDirectory(Path.GetDirectoryName(existing)!);
        File.WriteAllText(existing, "My own audit skill\n");

        var install = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--bundle", "ponytail");

        install.AssertExitCode(1);
        Assert.Contains("Unmanaged file already exists: .agents/skills/ponytail-audit/SKILL.md", install.Error);
        Assert.Equal(existing, Assert.Single(Directory.EnumerateFiles(workspace.Root, "*", SearchOption.AllDirectories)));
        Assert.Equal("My own audit skill\n", File.ReadAllText(existing));
        Assert.False(Directory.Exists(Path.Combine(workspace.Root, ".git")));
    }

    [Fact]
    public async Task UpdateReportsAndPreservesAnEditedBundleMember()
    {
        using var workspace = new CliWorkspace();
        var install = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--bundle", "ponytail");
        install.AssertExitCode(0);
        var skill = Path.Combine(workspace.Root, ".agents", "skills", "ponytail", "SKILL.md");
        Assert.True(File.Exists(skill));
        File.WriteAllText(skill, "My local changes\n");
        var manifest = Path.Combine(workspace.Root, ".devkit", "project.json");
        var originalManifest = File.ReadAllText(manifest);

        var update = await workspace.Run(workspace.Root, "update");

        update.AssertExitCode(1);
        Assert.Contains("Locally edited since installation", update.Error);
        Assert.Equal("My local changes\n", File.ReadAllText(skill));
        Assert.Equal(originalManifest, File.ReadAllText(manifest));
    }

    [Fact]
    public async Task GlobalAgentInstallKeepsAnExistingProjectCopy()
    {
        using var workspace = new CliWorkspace();
        var installProject = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--agent", "kb-manager");
        installProject.AssertExitCode(0);
        var projectAgent = Path.Combine(workspace.Root, ".opencode", "agents", "kb-manager.md");
        var originalAgent = File.ReadAllText(projectAgent);
        var projectManifest = Path.Combine(workspace.Root, ".devkit", "project.json");
        var originalManifest = File.ReadAllText(projectManifest);

        var installGlobal = await workspace.Run(workspace.Root, "agents", "install", "kb-manager");
        installGlobal.AssertExitCode(0);
        var globalAgent = Path.Combine(workspace.OpenCodeConfig, "agents", "kb-manager.md");
        Assert.Equal(originalAgent, File.ReadAllText(globalAgent));

        var reinitialize = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--agent", "kb-manager");

        reinitialize.AssertExitCode(0);
        Assert.Equal(originalAgent, File.ReadAllText(projectAgent));
        Assert.Equal(originalManifest, File.ReadAllText(projectManifest));
    }

    [Fact]
    public async Task FeaturesInstallInEverySelectedHarness()
    {
        using var workspace = new CliWorkspace();

        var install = await workspace.Run(workspace.Root, "init", "--harness", "claude", "--harness", "copilot",
            "--kb", "--agent", "kb-manager", "--bundle", "ponytail");

        install.AssertExitCode(0);
        Assert.True(File.Exists(Path.Combine(workspace.Root, "CLAUDE.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, "AGENTS.md")));
        Assert.Contains(".claude/skills/kb-guide/SKILL.md", File.ReadAllText(Path.Combine(workspace.Root, "CLAUDE.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".claude", "skills", "kb-guide", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".github", "skills", "kb-guide", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".claude", "skills", "kb-to-tickets", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".github", "skills", "kb-to-tickets", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".claude", "skills", "kb-wayfinder", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".github", "skills", "kb-wayfinder", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".claude", "skills", "kb-handoff", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".github", "skills", "kb-handoff", "SKILL.md")));
        var claudeAgent = File.ReadAllText(Path.Combine(workspace.Root, ".claude", "agents", "kb-manager.md"));
        Assert.Contains("name: kb-manager", claudeAgent);
        Assert.DoesNotContain("mode: primary", claudeAgent);
        var copilotAgent = File.ReadAllText(Path.Combine(workspace.Root, ".github", "agents", "kb-manager.agent.md"));
        Assert.Contains("name: kb-manager", copilotAgent);
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".claude", "skills", "ponytail-review", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".github", "skills", "ponytail-review", "SKILL.md")));
        using var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(workspace.Root, ".devkit", "project.json")));
        Assert.Equal(["claude", "copilot"], manifest.RootElement.GetProperty("harnesses").Deserialize<string[]>()!);
    }

    [Fact]
    public async Task HarnessChangesRequireExplicitCoverageAndRetainDeselectedSetup()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb", "--agent", "kb-manager")).AssertExitCode(0);
        var originalSkill = Path.Combine(workspace.Root, ".agents", "skills", "kb-guide", "SKILL.md");

        var unsafeChange = await workspace.Run(workspace.Root, "init", "--harness", "copilot");

        unsafeChange.AssertExitCode(2);
        Assert.Contains("Current harness 'opencode' is not accounted for", unsafeChange.Error);
        Assert.True(File.Exists(originalSkill));

        var change = await workspace.Run(workspace.Root, "init", "--harness", "copilot", "--remove-harness", "opencode");

        change.AssertExitCode(0);
        Assert.Contains("Potentially unused setup retained for OpenCode", change.Output);
        Assert.True(File.Exists(originalSkill));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".github", "skills", "kb-guide", "SKILL.md")));
        var doctor = await workspace.Run(workspace.Root, "doctor");
        doctor.AssertExitCode(0);
        Assert.Contains("WARN: .agents/skills/kb-guide/SKILL.md: retained setup may be unused", doctor.Output);
    }
}
