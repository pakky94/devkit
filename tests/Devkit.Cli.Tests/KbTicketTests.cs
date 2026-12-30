namespace Devkit.Cli.Tests;

public sealed class KbTicketTests
{
    [Fact]
    public async Task ListsOpenTicketsAfterTheirBlockersAreDone()
    {
        using var workspace = new CliWorkspace();
        var preview = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb", "--kb-dir", "project knowledge", "--dry-run");
        preview.AssertExitCode(0);
        Assert.Contains("Create project knowledge/tickets/README.md", preview.Output);
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb", "--kb-dir", "project knowledge")).AssertExitCode(0);
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".agents", "skills", "kb-to-tickets", "SKILL.md")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, ".agents", "skills", "kb-wayfinder", "SKILL.md")));
        var directory = Path.Combine(workspace.Root, "project knowledge", "tickets");
        var guide = Path.Combine(directory, "README.md");
        Assert.Contains("devkit kb tickets ready", File.ReadAllText(guide));
        (await workspace.Run(workspace.Root, "kb", "validate")).AssertExitCode(0);
        var empty = await workspace.Run(workspace.Root, "kb", "tickets", "ready");
        empty.AssertExitCode(0);
        Assert.Empty(empty.Output);
        Assert.Empty(empty.Error);

        Write(directory, "alpha.md", "---\nstatus: 'open'\n---\n# [First ticket][guide]\n\n[guide]: README.md");
        Write(directory, "epic/reporting/export.md", """
            ---
            status: open
            created: 2026-12-30
            updated: 2026-12-30
            blocked_by:
              - '../shared/choose format.md'
              - ../shared/confirm.md
            ---

            # Export **reports**

            See [the overview](../../README.md).
            """);
        Write(directory, "epic/shared/confirm.md", "---\nstatus: done\nblocked_by: []\n---\n# Confirm requirements");
        Write(directory, "epic/shared/choose format.md", "---\nstatus: in-progress\n---\n# Choose format");
        var nested = Path.Combine(directory, "epic", "reporting");

        var blocked = await workspace.Run(nested, "kb", "tickets", "ready");
        blocked.AssertExitCode(0);
        Assert.Equal(["project knowledge/tickets/alpha.md: First ticket"], Lines(blocked.Output));

        const string completed = "---\r\nstatus: done\r\n---\r\n# Choose format\r\n";
        Write(directory, "epic/shared/choose format.md", completed);
        var ready = await workspace.Run(nested, "kb", "tickets", "ready");
        ready.AssertExitCode(0);
        Assert.Empty(ready.Error);
        Assert.Equal(
            ["project knowledge/tickets/alpha.md: First ticket", "project knowledge/tickets/epic/reporting/export.md: Export reports"],
            Lines(ready.Output));
        Assert.Equal(completed, File.ReadAllText(Path.Combine(directory, "epic", "shared", "choose format.md")));
    }

    [Fact]
    public async Task ReinitializingAnExistingKbSeedsOnlyAMissingTicketGuide()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb")).AssertExitCode(0);
        var guide = Path.Combine(workspace.Root, "kb", "tickets", "README.md");
        File.Delete(guide);
        Directory.Delete(Path.GetDirectoryName(guide)!);

        var empty = await workspace.Run(workspace.Root, "kb", "tickets", "ready");
        empty.AssertExitCode(0);
        Assert.Empty(empty.Output);
        (await workspace.Run(workspace.Root, "init", "--kb")).AssertExitCode(0);
        Assert.Contains("devkit kb tickets ready", File.ReadAllText(guide));

        const string customGuide = "# Project ticket conventions\n";
        File.WriteAllText(guide, customGuide);
        (await workspace.Run(workspace.Root, "init", "--kb")).AssertExitCode(0);
        Assert.Equal(customGuide, File.ReadAllText(guide));
    }

    [Fact]
    public async Task DependencyErrorsDoNotHideUnrelatedReadyWork()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb")).AssertExitCode(0);
        var directory = Path.Combine(workspace.Root, "kb", "tickets");
        Write(directory, "ready.md", "---\nstatus: open\n---\n# Ready");
        Write(directory, "README.md", "# Overview");
        Write(directory, "missing.md", "---\nstatus: done\nblocked_by: [absent.md]\n---\n# Missing blocker");
        Write(directory, "dependent.md", "---\nstatus: open\nblocked_by: [missing.md]\n---\n# Depends on a broken ticket");
        Write(directory, "overview.md", "---\nstatus: open\nblocked_by: [README.md]\n---\n# Overview is not a ticket");
        Write(directory, "outside.md", "---\nstatus: open\nblocked_by: [../README.md]\n---\n# Outside the tracker");
        Write(directory, "cycle-a.md", "---\nstatus: open\nblocked_by: [cycle-b.md]\n---\n# A");
        Write(directory, "cycle-b.md", "---\nstatus: done\nblocked_by: [cycle-a.md]\n---\n# B");
        Write(directory, "invalid.md", "---\nstatus: open\nblocked_by: [\n---\n# Invalid YAML");
        Write(directory, "null.md", "---\nstatus: open\nblocked_by: null\n---\n# Invalid blocker list");

        var result = await workspace.Run(workspace.Root, "kb", "tickets", "ready");

        result.AssertExitCode(1);
        Assert.Equal(["kb/tickets/ready.md: Ready"], Lines(result.Output));
        Assert.Contains("kb/tickets/missing.md: blocked_by 'absent.md': target not found.", result.Error);
        Assert.Contains("kb/tickets/overview.md: blocked_by 'README.md': target is not a valid ticket", result.Error);
        Assert.Contains("kb/tickets/outside.md: blocked_by '../README.md': target is not a valid ticket", result.Error);
        Assert.Contains("kb/tickets/cycle-a.md: ticket is in a dependency cycle", result.Error);
        Assert.Contains("kb/tickets/cycle-b.md: ticket is in a dependency cycle", result.Error);
        Assert.Contains("kb/tickets/invalid.md:", result.Error);
        Assert.Contains("kb/tickets/null.md: blocked_by must be a list", result.Error);
    }

    [Fact]
    public async Task ScopedReadyFollowsExternalBlockersAndIgnoresUnrelatedTickets()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb", "--kb-dir", "project knowledge")).AssertExitCode(0);
        var directory = Path.Combine(workspace.Root, "project knowledge", "tickets");
        const string ready = "---\nstatus: open\n---\n# Ready";
        const string done = "---\nstatus: done\n---\n# Completed";
        Write(directory, "wayfinding/report import/README.md", "# Map");
        Write(directory, "wayfinding/report import/nested/ready.md", ready);
        Write(directory, "wayfinding/report import/decision.md",
            "---\nstatus: open\ntype: prototype\nblocked_by: [../../shared/inspect.md]\n---\n# Review the preview");
        Write(directory, "shared/inspect.md",
            "---\nstatus: done\nblocked_by: [input.md]\n---\n# Inspect the sample");
        Write(directory, "shared/input.md", done);
        Write(directory, "shared/ready.md", ready);
        Write(directory, "wayfinding/report imports/broken.md", "# Unrelated malformed ticket");
        var workingDirectory = Path.Combine(directory, "wayfinding", "report import", "nested");

        var scoped = await workspace.Run(workingDirectory, "kb", "tickets", "ready", "--under", "wayfinding/report import");
        scoped.AssertExitCode(0);
        Assert.Empty(scoped.Error);
        Assert.Equal(
            ["project knowledge/tickets/wayfinding/report import/decision.md: Review the preview",
             "project knowledge/tickets/wayfinding/report import/nested/ready.md: Ready"],
            Lines(scoped.Output));

        var global = await workspace.Run(workingDirectory, "kb", "tickets", "ready");
        global.AssertExitCode(1);
        Assert.Contains("shared/ready.md: Ready", global.Output);
        Assert.Contains("report import/decision.md: Review the preview", global.Output);
        Assert.Contains("report imports/broken.md", global.Error);

        Write(directory, "shared/input.md", "# Malformed transitive blocker");
        var broken = await workspace.Run(workingDirectory, "kb", "tickets", "ready", "--under", "wayfinding/report import");
        broken.AssertExitCode(1);
        Assert.Equal(["project knowledge/tickets/wayfinding/report import/nested/ready.md: Ready"], Lines(broken.Output));
        Assert.Contains("shared/input.md: expected YAML front matter", broken.Error);
        Assert.Contains("shared/inspect.md: blocked_by 'input.md'", broken.Error);
        Assert.DoesNotContain("report imports/broken.md", broken.Error);

        Write(directory, "shared/input.md",
            "---\nstatus: done\nblocked_by: [../wayfinding/report import/decision.md]\n---\n# Cyclic input");
        var cycle = await workspace.Run(workingDirectory, "kb", "tickets", "ready", "--under", "wayfinding/report import");
        cycle.AssertExitCode(1);
        Assert.Equal(broken.Output, cycle.Output);
        Assert.Contains("shared/input.md: ticket is in a dependency cycle", cycle.Error);
        Assert.Contains("report import/decision.md: ticket is in a dependency cycle", cycle.Error);
    }

    [Fact]
    public async Task ScopedAndGlobalQueriesUseTheFilesystemsBlockerCasing()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb")).AssertExitCode(0);
        var directory = Path.Combine(workspace.Root, "kb", "tickets");
        Write(directory, "Shared/Review.md", "---\nstatus: done\n---\n# Review");
        Write(directory, "Map/Decision.md",
            "---\nstatus: open\nblocked_by: [../shared/review.md, ../Shared/Review.md]\n---\n# Decide");

        var global = await workspace.Run(workspace.Root, "kb", "tickets", "ready");
        var ignoresCase = File.Exists(Path.Combine(directory, "shared", "review.md"));
        var scoped = await workspace.Run(workspace.Root, "kb", "tickets", "ready", "--under", ignoresCase ? "map" : "Map");

        global.AssertExitCode(ignoresCase ? 0 : 1);
        scoped.AssertExitCode(ignoresCase ? 0 : 1);
        Assert.Equal(global.Output, scoped.Output);
        Assert.Equal(global.Error, scoped.Error);
        if (ignoresCase)
            Assert.Equal(["kb/tickets/Map/Decision.md: Decide"], Lines(scoped.Output));
        else
            Assert.Contains("blocked_by '../shared/review.md': target not found.", scoped.Error);
    }

    [Fact]
    public async Task ScopedReadyRequiresAnExistingSubfolderOfTickets()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb")).AssertExitCode(0);
        Directory.CreateDirectory(Path.Combine(workspace.Root, "kb", "other"));

        foreach (var scope in new[] { "../other", ".", "README.md", "missing", Path.Combine(workspace.Root, "kb") })
        {
            var result = await workspace.Run(workspace.Root, "kb", "tickets", "ready", "--under", scope);
            result.AssertExitCode(1);
            Assert.Empty(result.Output);
            Assert.NotEmpty(result.Error);
        }

        var missingArgument = await workspace.Run(workspace.Root, "kb", "tickets", "ready", "--under");
        missingArgument.AssertExitCode(2);
        Assert.Contains("devkit kb tickets ready [--under <subfolder>]", missingArgument.Error);
    }

    private static void Write(string directory, string relative, string text)
    {
        var file = Path.Combine(directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private static string[] Lines(string text) => text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
}
