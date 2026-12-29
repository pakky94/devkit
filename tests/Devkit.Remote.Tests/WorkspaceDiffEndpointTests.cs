using System.Text;
using System.Text.Json;
using System.Diagnostics;
using System.Net;
using Devkit.Remote;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Devkit.Remote.Tests;

public sealed class WorkspaceDiffEndpointTests
{
    [Fact]
    public async Task GetWorkspaceDiffListsAndReturnsStagedUnstagedAndUntrackedDiffs()
    {
        var token = TestContext.Current.CancellationToken;
        var root = CreateTempDirectory();
        var catalogPath = GetCatalogPath(root);
        await using var app = await StartEndpointAsync(root, catalogPath, token);
        using var client = CreateClient(app);
        try
        {
            await InitializeRepositoryAsync(root, token);
            await File.WriteAllTextAsync(Path.Combine(root, "staged.txt"), "staged base\n", token);
            await File.WriteAllTextAsync(Path.Combine(root, "unstaged.txt"), "unstaged base\n", token);
            await GitAsync(root, token, "add", "staged.txt", "unstaged.txt");
            await GitAsync(root, token, "commit", "-m", "baseline");
            await File.WriteAllTextAsync(Path.Combine(root, "staged.txt"), "staged changed\n", token);
            await GitAsync(root, token, "add", "staged.txt");
            await File.WriteAllTextAsync(Path.Combine(root, "unstaged.txt"), "unstaged changed\n", token);
            await File.WriteAllTextAsync(Path.Combine(root, "untracked.txt"), "brand new\n\nanother line\n", token);

            var listResponse = await client.GetAsync(DiffUrl(root), token);
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
            using var list = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync(token));
            var files = list.RootElement.GetProperty("files").EnumerateArray()
                .ToDictionary(file => file.GetProperty("path").GetString()!, file => file);
            Assert.True(files["staged.txt"].GetProperty("staged").GetBoolean());
            Assert.False(files["staged.txt"].GetProperty("unstaged").GetBoolean());
            Assert.True(files["unstaged.txt"].GetProperty("unstaged").GetBoolean());
            Assert.True(files["untracked.txt"].GetProperty("untracked").GetBoolean());

            Assert.Contains("+staged changed", await ReadDiffAsync(client, root, "staged.txt", token));
            Assert.Contains("+unstaged changed", await ReadDiffAsync(client, root, "unstaged.txt", token));
            var untrackedDiff = await ReadDiffAsync(client, root, "untracked.txt", token);
            Assert.Contains("--- /dev/null", untrackedDiff);
            Assert.EndsWith("@@ -0,0 +1,3 @@\n+brand new\n+\n+another line\n", untrackedDiff);
        }
        finally
        {
            await app.StopAsync(token);
            DeleteTestDirectory(root);
            if (File.Exists(catalogPath)) File.Delete(catalogPath);
        }
    }

    [Fact]
    public async Task GetWorkspaceDiffRejectsUnregisteredWorkspaceAndUnlistedFile()
    {
        var token = TestContext.Current.CancellationToken;
        var root = CreateTempDirectory();
        var registered = Path.Combine(root, "registered");
        var unregistered = Path.Combine(root, "unregistered");
        Directory.CreateDirectory(registered);
        Directory.CreateDirectory(unregistered);
        await InitializeRepositoryAsync(registered, token);
        await File.WriteAllTextAsync(Path.Combine(registered, "tracked.txt"), "base\n", token);
        await GitAsync(registered, token, "add", "tracked.txt");
        await GitAsync(registered, token, "commit", "-m", "baseline");
        await File.WriteAllTextAsync(Path.Combine(registered, "tracked.txt"), "changed\n", token);
        await using var app = await StartEndpointAsync(registered, Path.Combine(root, "catalog.json"), token);
        using var client = CreateClient(app);
        try
        {
            var unregisteredResponse = await client.GetAsync(DiffUrl(unregistered), token);
            Assert.Equal(HttpStatusCode.NotFound, unregisteredResponse.StatusCode);

            var unlistedResponse = await client.GetAsync(DiffUrl(registered, "not-changed.txt"), token);
            Assert.Equal(HttpStatusCode.BadRequest, unlistedResponse.StatusCode);
        }
        finally
        {
            await app.StopAsync(token);
            DeleteTestDirectory(root);
        }
    }

    [Fact]
    public async Task WorkspaceResolutionAllowsRegisteredPathAndRejectsUnregisteredPath()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devkit-diff-{Guid.NewGuid():N}");
        var registered = Path.Combine(root, "registered");
        var unregistered = Path.Combine(root, "unregistered");
        Directory.CreateDirectory(registered);
        Directory.CreateDirectory(unregistered);
        try
        {
            var catalog = new WorkspaceCatalog(Path.Combine(root, "catalog.json"));
            Assert.True(catalog.RegisterProject(registered));

            var allowed = await WorkspaceDiffEndpoints.ResolveWorkspacePathAsync(registered, catalog, CancellationToken.None);
            Assert.Equal(registered, allowed.Path);
            Assert.Null(allowed.Error);

            var denied = await WorkspaceDiffEndpoints.ResolveWorkspacePathAsync(unregistered, catalog, CancellationToken.None);
            Assert.Null(denied.Path);
            Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<IStatusCodeHttpResult>(denied.Error).StatusCode);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task GitStderrCaptureIsBoundedAndStillDrainsTheStream()
    {
        const int cap = 64;
        var content = new string('e', cap * 4);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        using var reader = new StreamReader(stream);

        var captured = await WorkspaceDiffEndpoints.ReadBoundedErrorAsync(reader, cap, CancellationToken.None);

        Assert.True(captured.Length <= cap);
        Assert.Contains("[stderr truncated]", captured);
        Assert.Equal(stream.Length, stream.Position);
    }

    [Fact]
    public async Task GitStdoutCaptureRejectsOutputAboveItsByteLimit()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("too much output"));
        using var reader = new StreamReader(stream);

        await Assert.ThrowsAsync<WorkspaceDiffEndpoints.DiffTooLargeException>(
            () => WorkspaceDiffEndpoints.ReadBoundedAsync(reader, 4, CancellationToken.None));
    }

    [Fact]
    public async Task GitOutputReaderHonorsCancellationUsedByTheRuntimeLimit()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("output"));
        using var reader = new StreamReader(stream);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => WorkspaceDiffEndpoints.ReadBoundedAsync(reader, 1024, canceled.Token));
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"devkit-diff-api-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteTestDirectory(string path)
    {
        if (OperatingSystem.IsWindows() && Directory.Exists(path))
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        Directory.Delete(path, recursive: true);
    }

    private static string GetCatalogPath(string path) =>
        Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileName(path)}.catalog.json");

    private static async Task<WebApplication> StartEndpointAsync(
        string path, string? catalogPath, CancellationToken token)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var catalog = new WorkspaceCatalog(catalogPath ??
            Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileName(path)}.catalog.json"));
        Assert.True(catalog.RegisterProject(path));
        builder.Services.AddSingleton(catalog);
        var app = builder.Build();
        WorkspaceDiffEndpoints.Map(app.MapGroup("/remote/v1"));
        await app.StartAsync(token);
        return app;
    }

    private static HttpClient CreateClient(WebApplication app)
    {
        var address = app.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Single();
        return new HttpClient { BaseAddress = new Uri(address) };
    }

    private static string DiffUrl(string workspacePath, string? file = null)
    {
        var url = $"/remote/v1/workspace-diff?workspacePath={Uri.EscapeDataString(workspacePath)}";
        return file is null ? url : $"{url}&file={Uri.EscapeDataString(file)}";
    }

    private static async Task<string> ReadDiffAsync(
        HttpClient client, string path, string file, CancellationToken token)
    {
        var response = await client.GetAsync(DiffUrl(path, file), token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        return body.RootElement.GetProperty("diff").GetString()!;
    }

    private static async Task InitializeRepositoryAsync(string path, CancellationToken token)
    {
        await GitAsync(path, token, "init");
        await GitAsync(path, token, "config", "user.name", "Devkit Tests");
        await GitAsync(path, token, "config", "user.email", "devkit-tests@example.invalid");
    }

    private static async Task GitAsync(string path, CancellationToken token, params string[] args)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("git")
            {
                WorkingDirectory = path,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            }
        };
        foreach (var arg in args) process.StartInfo.ArgumentList.Add(arg);
        process.Start();
        var stdout = process.StandardOutput.ReadToEndAsync(token);
        var stderr = process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        var error = await stderr;
        await stdout;
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', args)} failed: {error}");
    }
}
