using System.Diagnostics;

namespace Devkit.Cli.Tests;

public sealed class KbLinkValidationTests
{
    [Fact]
    public async Task ValidatesLocalLinksFromTheConfiguredKb()
    {
        using var workspace = new CliWorkspace();
        var install = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb", "--kb-dir", "project knowledge");
        install.AssertExitCode(0);

        var nested = Directory.CreateDirectory(Path.Combine(workspace.Root, "project knowledge", "nested")).FullName;
        var target = Path.Combine(workspace.Root, "Release notes (v1).MD");
        File.WriteAllText(target, """
            # Build & test

            Build & test
            ============

            # Déploiement
            """);
        File.WriteAllText(Path.Combine(workspace.Root, "code.cs"), "[outside KB](missing.md)");
        File.WriteAllText(Path.Combine(workspace.Root, "README.md"), "[outside KB](missing.md)");
        File.WriteAllText(Path.Combine(nested, "links.MD"), """
            # In this page

            [same page](#in-this-page)
            [reference][release]
            [same heading again](../../Release%20notes%20(v1).MD#build--test-1)
            [percent-encoded fragment](/Release%20notes%20(v1).MD#d%C3%A9ploiement)
            [non-Markdown](/code.cs#L2)
            [directory](../)
            [checkout](/)
            [external](https://example.invalid/missing.md)
            [protocol-relative](//example.invalid/missing.md)
            [email](mailto:dev@example.invalid)
            ![image](missing.png)
            <a href="missing.md">HTML link</a>
            `[example](missing.md)`

            ```md
            [example](missing.md)
            ```

            [release]: </Release notes (v1).MD?view=full#build--test> "Title"
            [unused]: missing.md
            """);

        var result = await workspace.Run(nested, "kb", "validate");

        result.AssertExitCode(0);
        Assert.Empty(result.Error);
    }

    [Fact]
    public async Task IgnoresTicketFrontMatterButStillValidatesLinksInTheBody()
    {
        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb")).AssertExitCode(0);
        var tickets = Path.Combine(workspace.Root, "kb", "tickets");
        File.WriteAllText(Path.Combine(tickets, "[report](notes).md"), "---\nstatus: done\n---\n# Report");
        var ticket = Path.Combine(tickets, "review.md");
        File.WriteAllText(ticket, """
            ---
            status: open
            blocked_by: ["[report](notes).md"]
            ---

            # Review the report

            [Body link](README.md#tickets)
            """ + "\n");

        (await workspace.Run(workspace.Root, "kb", "tickets", "ready")).AssertExitCode(0);
        (await workspace.Run(workspace.Root, "kb", "validate")).AssertExitCode(0);

        File.AppendAllText(ticket, "\n[Broken body link](missing.md)\n");
        var broken = await workspace.Run(workspace.Root, "kb", "validate");
        broken.AssertExitCode(1);
        Assert.Equal("kb/tickets/review.md:10: missing.md: target not found.", broken.Error.TrimEnd());
    }

    [Fact]
    public async Task ReportsEveryBrokenLinkAtItsUseAndRejectsEscapingPaths()
    {
        using var workspace = new CliWorkspace();
        var install = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb");
        install.AssertExitCode(0);
        var kb = Path.Combine(workspace.Root, "kb");
        File.WriteAllText(Path.Combine(workspace.Root, "README.md"), "# Renamed\n");
        File.WriteAllText(Path.Combine(kb, "links.md"), """
            # Links

            [missing][ref]
            [old heading](../README.md#build-and-test)
            [same page missing](#missing)
            [outside](../../)
            [encoded outside](/%2e%2e/)
            [file used as a directory](../README.md/)

            [ref]: missing.md
            """);

        var result = await workspace.Run(kb, "kb", "validate");

        result.AssertExitCode(1);
        Assert.Equal(
            [
                "kb/links.md:3: missing.md: target not found.",
                "kb/links.md:4: ../README.md#build-and-test: heading anchor '#build-and-test' not found.",
                "kb/links.md:5: #missing: heading anchor '#missing' not found.",
                "kb/links.md:6: ../../: target is outside the checkout.",
                "kb/links.md:7: /%2e%2e/: target is outside the checkout.",
                "kb/links.md:8: ../README.md/: target not found."
            ],
            result.Error.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task UsesTheDefaultKbAndFailsWhenItIsMissing()
    {
        using var workspace = new CliWorkspace();
        var install = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb");
        install.AssertExitCode(0);
        File.Delete(Path.Combine(workspace.Root, ".devkit", "kb-path"));

        var clean = await workspace.Run(workspace.Root, "kb", "validate");
        clean.AssertExitCode(0);

        Directory.Move(Path.Combine(workspace.Root, "kb"), Path.Combine(workspace.Root, "renamed"));
        var missing = await workspace.Run(workspace.Root, "kb", "validate");
        missing.AssertExitCode(1);
        Assert.Contains("KB directory 'kb' not found.", missing.Error);
    }

    [Fact]
    public async Task ChecksSymlinkTargetsWithoutTraversingOutsideTheCheckout()
    {
        if (OperatingSystem.IsWindows())
            return;

        using var workspace = new CliWorkspace();
        var install = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb");
        install.AssertExitCode(0);
        var kb = Path.Combine(workspace.Root, "kb");
        File.WriteAllText(Path.Combine(workspace.Root, "README.md"), "# Heading\n");
        File.CreateSymbolicLink(Path.Combine(kb, "alias.md"), "../README.md");
        File.CreateSymbolicLink(Path.Combine(kb, "dangling.md"), "../README.md/");
        Directory.CreateDirectory(Path.Combine(workspace.Root, "docs", "nested"));
        File.WriteAllText(Path.Combine(workspace.Root, "docs", "notes.md"), "# Notes\n");
        Directory.CreateSymbolicLink(Path.Combine(kb, "nested"), "../docs/nested");
        Directory.CreateSymbolicLink(Path.Combine(kb, "outside"), "../..");
        File.WriteAllText(Path.Combine(kb, "links.md"), """
            # Here
            [inside](alias.md#heading)
            [outside](outside/any.md)
            [outside before parent](outside/../links.md#here)
            [parent of linked directory](nested/../notes.md#notes)
            [dangling alias](dangling.md#heading)
            """);

        var result = await workspace.Run(kb, "kb", "validate");

        result.AssertExitCode(1);
        Assert.Equal(
            [
                "kb/links.md:3: outside/any.md: target is outside the checkout.",
                "kb/links.md:4: outside/../links.md#here: target is outside the checkout.",
                "kb/links.md:6: dangling.md#heading: target not found."
            ],
            result.Error.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task RejectsNamedPipesAsMarkdownSourcesAndFragmentTargets()
    {
        if (OperatingSystem.IsWindows())
            return;

        using var workspace = new CliWorkspace();
        var install = await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb");
        install.AssertExitCode(0);
        var kb = Path.Combine(workspace.Root, "kb");
        var createPipes = new ProcessStartInfo("mkfifo") { WorkingDirectory = workspace.Root };
        createPipes.ArgumentList.Add("kb/source.md");
        createPipes.ArgumentList.Add("target.md");
        using var process = Process.Start(createPipes)!;
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, process.ExitCode);
        File.WriteAllText(Path.Combine(kb, "links.md"), "[pipe](../target.md#heading)\n");

        var result = await workspace.Run(kb, "kb", "validate");

        result.AssertExitCode(1);
        Assert.Equal(
            [
                "kb/links.md:1: ../target.md#heading: Markdown input is not a regular file.",
                "kb/source.md: Markdown input is not a regular file."
            ],
            result.Error.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }
}
