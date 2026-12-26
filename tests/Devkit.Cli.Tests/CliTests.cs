namespace Devkit.Cli.Tests;

public sealed class CliTests
{
    [Fact]
    public async Task DoctorReportsCleanProjectAndTrackedFileChanges()
    {
        using var workspace = new CliWorkspace();
        var install = await workspace.Run(workspace.Root, "init", "--kb");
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

    [Fact]
    public async Task InitPreviewsThenCreatesASearchableKb()
    {
        using var workspace = new CliWorkspace();
        var preview = await workspace.Run(workspace.Root, "init", "--kb", "--kb-dir", "project knowledge", "--dry-run");
        preview.AssertExitCode(0);
        Assert.Contains("Create project knowledge/README.md", preview.Output);
        Assert.Empty(Directory.EnumerateFileSystemEntries(workspace.Root));

        var install = await workspace.Run(workspace.Root, "init", "--kb", "--kb-dir", "project knowledge");
        install.AssertExitCode(0);
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".devkit", "project.json")));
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

        var install = await workspace.Run(workspace.Root, "init", "--bundle", "ponytail");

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
        var install = await workspace.Run(workspace.Root, "init", "--bundle", "ponytail");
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
        var installProject = await workspace.Run(workspace.Root, "init", "--opencode");
        installProject.AssertExitCode(0);
        var projectAgent = Path.Combine(workspace.Root, ".opencode", "agents", "kb-manager.md");
        var originalAgent = File.ReadAllText(projectAgent);
        var projectManifest = Path.Combine(workspace.Root, ".devkit", "project.json");
        var originalManifest = File.ReadAllText(projectManifest);

        var installGlobal = await workspace.Run(workspace.Root, "agents", "install", "kb-manager");
        installGlobal.AssertExitCode(0);
        var globalAgent = Path.Combine(workspace.OpenCodeConfig, "agents", "kb-manager.md");
        Assert.Equal(originalAgent, File.ReadAllText(globalAgent));

        var reinitialize = await workspace.Run(workspace.Root, "init", "--opencode");

        reinitialize.AssertExitCode(0);
        Assert.Equal(originalAgent, File.ReadAllText(projectAgent));
        Assert.Equal(originalManifest, File.ReadAllText(projectManifest));
    }
}
