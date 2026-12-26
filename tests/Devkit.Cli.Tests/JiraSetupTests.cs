using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Devkit.Cli.Tests;

public sealed class JiraSetupTests
{
    [Fact]
    public async Task BrowserSetupUsesSameOriginReferrerPolicyAndRequiresExactOrigin()
    {
        if (!OperatingSystem.IsLinux())
            return;

        using var workspace = new CliWorkspace();
        (await workspace.Run(workspace.Root, "init", "--harness", "opencode", "--kb")).AssertExitCode(0);
        File.WriteAllText(Path.Combine(workspace.Root, ".devkit", "jira-connections.json"), """["client-a",]""");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var shim = Path.Combine(workspace.Root, "xdg-open");
        File.WriteAllText(shim, """
            #!/bin/sh
            printf '%s' "$1" > "$HOME/setup-url.tmp"
            mv "$HOME/setup-url.tmp" "$HOME/setup-url"
            """);
        File.SetUnixFileMode(shim, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var launched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new FileSystemWatcher(workspace.Root, "setup-url");
        watcher.Renamed += (_, _) => launched.TrySetResult();
        watcher.EnableRaisingEvents = true;
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = workspace.Root,
            UseShellExecute = false,
            RedirectStandardOutput = true
        };
        start.Environment["HOME"] = workspace.Root;
        start.Environment["PATH"] = workspace.Root + Path.PathSeparator + start.Environment["PATH"];
        foreach (var argument in new[] { Path.Combine(AppContext.BaseDirectory, "cli/bin/devkit/devkit.dll"), "mcp", "configure", "jira" })
            start.ArgumentList.Add(argument);

        using var setup = Process.Start(start)!;
        try
        {
            await launched.Task.WaitAsync(timeout.Token);
            var url = new Uri(File.ReadAllText(Path.Combine(workspace.Root, "setup-url")));
            var origin = url.GetLeftPart(UriPartial.Authority);
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
            using var page = await client.GetAsync(url, timeout.Token);
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Equal("same-origin", Assert.Single(page.Headers.GetValues("Referrer-Policy")));
            var html = await page.Content.ReadAsStringAsync(timeout.Token);
            Assert.Contains("Ignoring .devkit/jira-connections.json", html);
            Assert.Contains("Remove checkout approval", html);

            foreach (var rejectedOrigin in new[] { null, "null", origin + ".invalid" })
            {
                using var rejected = await PostAsync(rejectedOrigin);
                Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
            }

            using var accepted = await PostAsync(origin);
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
            Assert.Contains("Jira setup cancelled.", await accepted.Content.ReadAsStringAsync(timeout.Token));
            await setup.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, setup.ExitCode);

            async Task<HttpResponseMessage> PostAsync(string? submittedOrigin)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new FormUrlEncodedContent([new("action", "cancel")])
                };
                if (submittedOrigin is not null)
                    request.Headers.Add("Origin", submittedOrigin);
                return await client.SendAsync(request, timeout.Token);
            }
        }
        finally
        {
            if (!setup.HasExited)
            {
                setup.Kill(entireProcessTree: true);
                await setup.WaitForExitAsync(TestContext.Current.CancellationToken);
            }
        }
    }

    [Fact]
    public async Task ExistingApprovalWithoutVerifiedAccountDoesNotGrantAccess()
    {
        if (!OperatingSystem.IsLinux())
            return;

        using var workspace = new CliWorkspace();
        using var git = Process.Start(new ProcessStartInfo("git", "init --quiet") { WorkingDirectory = workspace.Root })!;
        await git.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, git.ExitCode);
        var gitDirectory = Path.Combine(workspace.Root, ".git");
        var checkoutId = Guid.NewGuid().ToString("N");
        var markerDirectory = Directory.CreateDirectory(Path.Combine(gitDirectory, "devkit"));
        File.WriteAllText(Path.Combine(markerDirectory.FullName, "jira-checkout"), checkoutId + "\n");
        var checkoutKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{gitDirectory}\n{checkoutId}")));
        var legacyId = Guid.NewGuid();
        var verifiedId = Guid.NewGuid();
        var directory = Directory.CreateDirectory(Path.Combine(workspace.Root, ".devkit", "jira"));
        var settings = Path.Combine(directory.FullName, "settings.json");
        var content = JsonSerializer.Serialize(new
        {
            connections = new object[]
            {
                new { name = "legacy", baseUrl = "https://legacy.example/", id = legacyId, credential = Guid.NewGuid() },
                new
                {
                    name = "verified", baseUrl = "https://verified.example/", id = verifiedId,
                    credential = Guid.NewGuid(), accountFingerprint = new string('A', 64)
                }
            },
            approvals = new Dictionary<string, Guid[]> { [checkoutKey] = [legacyId, verifiedId] }
        });
        File.WriteAllText(settings, content);
        File.WriteAllText(Path.Combine(workspace.Root, ".devkit", "jira-connections.json"), """{"name":"client-a"}""");

        var result = await workspace.Run(workspace.Root, "mcp", "settings", "jira", "--json");
        result.AssertExitCode(0);
        Assert.Contains("Ignoring .devkit/jira-connections.json", result.Error);
        using var response = JsonDocument.Parse(result.Output);
        Assert.Equal("verified", Assert.Single(response.RootElement.GetProperty("approved").EnumerateArray()).GetString());
        Assert.Empty(response.RootElement.GetProperty("expected").EnumerateArray());
        Assert.Equal(content, File.ReadAllText(settings));
    }
}
