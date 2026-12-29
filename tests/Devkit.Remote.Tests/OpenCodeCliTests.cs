using Devkit.Remote;
using System.Diagnostics;
using System.Net;

namespace Devkit.Remote.Tests;

public sealed class OpenCodeCliTests
{
    [Fact]
    public async Task Connection_is_resolved_only_when_the_first_harness_request_is_sent()
    {
        var resolved = 0;
        using var handler = new OpenCodeConnectionHandler(() =>
        {
            resolved++;
            return Task.FromResult((new Uri("http://127.0.0.1:49374/"), (string?)"secret"));
        })
        {
            InnerHandler = new CaptureRequestHandler()
        };
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://devkit.remote/") };

        Assert.Equal(0, resolved);
        using var response = await client.GetAsync("/api/model", TestContext.Current.CancellationToken);

        Assert.Equal(1, resolved);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(false, "opencode", null)]
    [InlineData(true, "opencode.exe", null)]
    [InlineData(true, "node.exe", "opencode")]
    public void Resolver_supports_unix_windows_exe_and_npm_cmd_shim(bool windows, string executable, string? script)
    {
        var root = Path.Combine(Path.GetTempPath(), "devkit-opencode-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            if (windows && executable == "node.exe")
            {
                File.WriteAllText(Path.Combine(root, "opencode.cmd"), "not executed");
                File.WriteAllText(Path.Combine(root, "opencode"), "module.exports = {};");
                File.WriteAllText(Path.Combine(root, executable), "");
            }
            else File.WriteAllText(Path.Combine(root, executable), "");
            var resolved = OpenCodeCli.Resolve(root, windows);
            Assert.Equal(Path.Combine(root, executable), resolved.File);
            Assert.Equal(script is null ? null : Path.Combine(root, script), resolved.Script);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Invocation_keeps_arguments_separate_and_disables_shell()
    {
        var dir = Path.Combine(Path.GetTempPath(), "devkit-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var cli = Path.Combine(dir, OperatingSystem.IsWindows() ? "opencode.exe" : "opencode");
            var start = OpenCodeCli.CreateStartInfo((cli, null), "service", "get", "password with spaces; &");
            Assert.False(start.UseShellExecute);
            Assert.Equal(new[] { "service", "get", "password with spaces; &" }, start.ArgumentList);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Npm_cmd_shim_uses_node_script_and_preserves_metacharacters_as_arguments()
    {
        var root = Path.Combine(Path.GetTempPath(), "devkit-opencode-shim-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var node = Path.Combine(root, "node.exe");
            var script = Path.Combine(root, "opencode");
            File.WriteAllText(node, "");
            File.WriteAllText(script, "");
            File.WriteAllText(Path.Combine(root, "opencode.cmd"), "@echo off");

            var resolved = OpenCodeCli.Resolve(root, windows: true);
            Assert.Equal(node, resolved.File);
            Assert.Equal(script, resolved.Script);

            const string tricky = "value with spaces; & | $() ` \"quoted\"";
            var start = OpenCodeCli.CreateStartInfo(resolved, "service", "get", tricky);
            Assert.Equal(node, start.FileName);
            Assert.False(start.UseShellExecute);
            Assert.Equal(new[] { script, "service", "get", tricky }, start.ArgumentList);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Kill_process_tree_is_safe_when_process_exits_before_kill()
    {
        using var process = Process.Start(new ProcessStartInfo("dotnet", "--version")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        });
        Assert.NotNull(process);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        OpenCodeCli.KillProcessTree(process);
        Assert.True(process.HasExited);
    }

    [Fact]
    public async Task Timed_out_cli_run_kills_process_tree_and_finishes_stream_drains()
    {
        var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        if (OperatingSystem.IsWindows())
        {
            start.ArgumentList.Add("/d");
            start.ArgumentList.Add("/c");
            start.ArgumentList.Add("ping -n 30 127.0.0.1 > nul");
        }
        else
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("sleep 30 & wait");
        }

        var elapsed = Stopwatch.StartNew();
        await Assert.ThrowsAsync<TimeoutException>(() => OpenCodeCli.RunAsync(start, TimeSpan.FromMilliseconds(150)));
        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(5), $"Timed-out process took {elapsed.Elapsed} to clean up.");
    }
}

internal sealed class CaptureRequestHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Assert.Equal(new Uri("http://127.0.0.1:49374/api/model"), request.RequestUri);
        Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }
}
