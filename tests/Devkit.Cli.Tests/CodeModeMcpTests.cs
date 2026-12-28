using System.Text.Json;
using System.Runtime.InteropServices;

namespace Devkit.Cli.Tests;

public sealed class CodeModeMcpTests
{
    [Fact]
    public async Task OfficeImoCodeModeInstallsAndRemovesItsProjectSkill()
    {
        using var workspace = new CliWorkspace();
        var skillPath = Path.Combine(workspace.Root, ".agents", "skills", "officeimo", "SKILL.md");

        var install = await workspace.Run(workspace.Root, "init", workspace.Root,
            "--harness", "opencode", "--mcp", "officeimo", "--root", ".",
            "--mcp-mode", "officeimo", "codemode");
        install.AssertExitCode(0);
        Assert.True(File.Exists(skillPath));
        Assert.Contains("codemode_execute", await File.ReadAllTextAsync(skillPath, TestContext.Current.CancellationToken));
        Assert.Contains(".agents/skills/officeimo/SKILL.md",
            await File.ReadAllTextAsync(Path.Combine(workspace.Root, ".devkit", "project.json"),
                TestContext.Current.CancellationToken));

        var update = await workspace.Run(workspace.Root, "update");
        update.AssertExitCode(0);

        var switchToDirect = await workspace.Run(workspace.Root, "init", workspace.Root,
            "--harness", "opencode", "--mcp-mode", "officeimo", "direct");
        switchToDirect.AssertExitCode(0);
        Assert.False(File.Exists(skillPath));

        var switchBackToCodeMode = await workspace.Run(workspace.Root, "init", workspace.Root,
            "--harness", "opencode", "--mcp-mode", "officeimo", "codemode");
        switchBackToCodeMode.AssertExitCode(0);
        Assert.True(File.Exists(skillPath));

        var remove = await workspace.Run(workspace.Root, "remove", "--mcp", "officeimo");
        remove.AssertExitCode(0);
        Assert.False(File.Exists(skillPath));
    }

    [Fact]
    public async Task ProjectInitCanRegisterJiraForCodeModeWithoutDirectExposure()
    {
        using var workspace = new CliWorkspace();
        var init = await workspace.Run(workspace.Root, "init", workspace.Root,
            "--harness", "opencode", "--mcp", "officeimo", "--root", ".",
            "--mcp", "jira", "--mcp-mode", "jira", "codemode");
        init.AssertExitCode(0);

        var config = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(workspace.Root, ".opencode", "opencode.jsonc"),
            TestContext.Current.CancellationToken));
        Assert.False(config.RootElement.GetProperty("mcp").GetProperty("servers").TryGetProperty("jira", out _));
        Assert.False(config.RootElement.GetProperty("mcp").GetProperty("servers")
            .GetProperty("codemode").GetProperty("codemode").GetBoolean());

        var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(workspace.Root, ".devkit", "project.json"),
            TestContext.Current.CancellationToken));
        Assert.Equal("codemode", manifest.RootElement.GetProperty("mcpModes").GetProperty("jira").GetString());
        var doctor = await workspace.Run(workspace.Root, "doctor");
        doctor.AssertExitCode(0);

        var both = await workspace.Run(workspace.Root, "init", workspace.Root,
            "--harness", "opencode", "--mcp-mode", "jira", "both");
        both.AssertExitCode(0);
        var bothConfig = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(workspace.Root, ".opencode", "opencode.jsonc"), TestContext.Current.CancellationToken));
        var bothServers = bothConfig.RootElement.GetProperty("mcp").GetProperty("servers");
        Assert.True(bothServers.TryGetProperty("jira", out _));
        Assert.False(bothServers.GetProperty("codemode").GetProperty("codemode").GetBoolean());
        var update = await workspace.Run(workspace.Root, "mcp", "update", "jira");
        update.AssertExitCode(0);

        var remove = await workspace.Run(workspace.Root, "remove", "--mcp", "jira");
        remove.AssertExitCode(0);
        var removedConfig = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(workspace.Root, ".opencode", "opencode.jsonc"), TestContext.Current.CancellationToken));
        Assert.False(removedConfig.RootElement.GetProperty("mcp").GetProperty("servers").TryGetProperty("codemode", out _));
    }

    [Fact]
    public async Task OfficeImoCodeModeKeepsOnlyItsLocalRootsAndRestoresThem()
    {
        using var workspace = new CliWorkspace();
        var init = await workspace.Run(workspace.Root, "init", workspace.Root,
            "--harness", "opencode", "--mcp", "officeimo", "--root", ".",
            "--mcp-mode", "officeimo", "codemode");
        init.AssertExitCode(0);

        var config = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(workspace.Root, ".opencode", "opencode.jsonc"), TestContext.Current.CancellationToken));
        var servers = config.RootElement.GetProperty("mcp").GetProperty("servers");
        Assert.False(servers.TryGetProperty("officeimo", out _));
        Assert.True(servers.TryGetProperty("codemode", out _));

        var roots = Path.Combine(workspace.Root, ".devkit", "officeimo", "roots");
        Assert.Equal(CanonicalPath(workspace.Root),
            (await File.ReadAllTextAsync(roots, TestContext.Current.CancellationToken)).Trim());
        File.Delete(roots);
        var restore = await workspace.Run(workspace.Root, "restore");
        restore.AssertExitCode(0);
        Assert.Equal(CanonicalPath(workspace.Root),
            (await File.ReadAllTextAsync(roots, TestContext.Current.CancellationToken)).Trim());
    }

    [Fact]
    public async Task CodeModeDiscoversOnlyConfiguredToolsAndExecutesJavaScript()
    {
        using var workspace = new CliWorkspace();
        var init = await workspace.Run(workspace.Root, "init", workspace.Root,
            "--harness", "opencode", "--mcp", "officeimo", "--root", ".",
            "--mcp", "jira", "--mcp-mode", "jira", "codemode");
        init.AssertExitCode(0);

        using var process = workspace.Start(workspace.Root, "mcp", "serve", "codemode");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var initialization = await CallAsync(1, "initialize", new
            {
                protocolVersion = "2025-11-25",
                capabilities = new { },
                clientInfo = new { name = "devkit-test", version = "1" }
            });
            await SendAsync(new { jsonrpc = "2.0", method = "notifications/initialized" });

            using var list = await CallAsync(2, "tools/list", new { });
            var execute = list.RootElement.GetProperty("result").GetProperty("tools")
                .EnumerateArray().Single(tool => tool.GetProperty("name").GetString() == "execute");
            Assert.Equal(["code", "timeoutSeconds"],
                execute.GetProperty("inputSchema").GetProperty("properties").EnumerateObject()
                    .Select(property => property.Name).Order(StringComparer.Ordinal).ToArray());

            using var result = await CallAsync(3, "tools/call", new
            {
                name = "execute",
                arguments = new { code = "return tools.list().map(x => x.server + ':' + x.name);" }
            });
            var resultText = result.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
            Assert.True(resultText?.Contains("jira:get_issue", StringComparison.Ordinal), resultText);
            Assert.Contains("jira:search_issues", resultText);
            Assert.DoesNotContain("officeimo:", resultText);

            using var ergonomicResult = await CallAsync(4, "tools/call", new
            {
                name = "execute",
                arguments = new
                {
                    code = "const found = tools.list({server: 'jira', query: 'issue'}); const detailed = tools.list({server: 'jira', query: 'get_issue', includeSchema: true}); console.log('Discovering Jira issue tools:', found.map(x => x.name)); return {names: found.map(x => x.name), hasSchema: !!detailed[0].inputSchema};"
                }
            });
            var ergonomicText = ergonomicResult.RootElement.GetProperty("result").GetProperty("content")[0]
                .GetProperty("text").GetString();
            Assert.Contains("get_issue", ergonomicText);
            Assert.Contains("search_issues", ergonomicText);
            Assert.Contains("Discovering Jira issue tools", ergonomicText);
            Assert.Contains("\"hasSchema\":true", ergonomicText);

            using var callResult = await CallAsync(5, "tools/call", new
            {
                name = "execute",
                arguments = new { code = "return tools.jira.get_issue({key: 'OPS-42'});" }
            });
            var callText = callResult.RootElement.GetProperty("result").GetProperty("content")[0]
                .GetProperty("text").GetString();
            Assert.Contains("No Jira connections are approved", callText);

            using var sandboxResult = await CallAsync(6, "tools/call", new
            {
                name = "execute",
                arguments = new { code = "return [typeof process, typeof require, typeof System, typeof fetch];" }
            });
            var sandboxText = sandboxResult.RootElement.GetProperty("result").GetProperty("content")[0]
                .GetProperty("text").GetString();
            Assert.Contains("[\"undefined\",\"undefined\",\"undefined\",\"undefined\"]", sandboxText);

            using var timeoutResult = await CallAsync(7, "tools/call", new
            {
                name = "execute",
                // Leave headroom for the MCP request/response transport itself. A one-second
                // tool deadline can race the client's request deadline and cancel the RPC.
                arguments = new { code = "while (true) {}", timeoutSeconds = 3 }
            });
            var timeoutText = timeoutResult.RootElement.GetProperty("result").GetProperty("content")[0]
                .GetProperty("text").GetString();
            Assert.True(timeoutText?.Contains("timeout", StringComparison.OrdinalIgnoreCase), timeoutText);

            using var invalidTimeout = await CallAsync(8, "tools/call", new
            {
                name = "execute",
                arguments = new { code = "return 1;", timeoutSeconds = 3601 }
            });
            Assert.Contains("between 1 and 3600", invalidTimeout.RootElement.GetProperty("result")
                .GetProperty("content")[0].GetProperty("text").GetString());
        }
        finally
        {
            process.StandardInput.Close();
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await process.WaitForExitAsync(shutdown.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            }
        }

        async Task<JsonDocument> CallAsync(int id, string method, object parameters)
        {
            await SendAsync(new { jsonrpc = "2.0", id, method, @params = parameters });
            var line = await process.StandardOutput.ReadLineAsync(timeout.Token);
            Assert.NotNull(line);
            return JsonDocument.Parse(line);
        }

        async Task SendAsync(object message)
        {
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
        }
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
}
