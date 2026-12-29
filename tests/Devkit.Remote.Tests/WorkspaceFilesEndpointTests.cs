using System.Net;
using System.Text.Json;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Runtime.Versioning;
using Devkit.Remote;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Devkit.Remote.Tests;

public sealed class WorkspaceFilesEndpointTests
{
    [Fact]
    public async Task ListsReadsAndWritesTextAndRejectsTraversalAndLargeOrBinaryFiles()
    {
        var token = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), $"devkit-files-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var catalog = Path.Combine(Path.GetTempPath(), $"devkit-catalog-{Guid.NewGuid():N}.json");
        await using var app = await StartAsync(root, catalog);
        using var client = Client(app);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "note.txt"), "hello", token);
            var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead |
                UnixFileMode.SetUser | UnixFileMode.SetGroup;
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) File.SetUnixFileMode(Path.Combine(root, "note.txt"), mode);
            await File.WriteAllBytesAsync(Path.Combine(root, "binary.bin"), [0, 1, 2], token);
            await File.WriteAllBytesAsync(Path.Combine(root, "large.txt"), new byte[1024 * 1024 + 1], token);
            var list = await client.GetAsync($"{Base(root)}&directory=", token);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{Base(root, "workspace-file")}&file=..%2Foutside.txt", token)).StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.GetAsync($"{Base(root, "workspace-file")}&file=binary.bin", token)).StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.GetAsync($"{Base(root, "workspace-file")}&file=large.txt", token)).StatusCode);
            var write = await client.PutAsJsonAsync("/remote/v1/workspace-file", new { workspacePath = root, file = "note.txt", content = "updated" }, token);
            Assert.Equal(HttpStatusCode.NoContent, write.StatusCode);
            Assert.Equal("updated", await File.ReadAllTextAsync(Path.Combine(root, "note.txt"), token));
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
                Assert.Equal(mode, File.GetUnixFileMode(Path.Combine(root, "note.txt")));
            var read = await client.GetAsync($"{Base(root, "workspace-file")}&file=note.txt", token);
            using var json = JsonDocument.Parse(await read.Content.ReadAsStringAsync(token));
            Assert.Equal("updated", json.RootElement.GetProperty("content").GetString());
            var exactLimit = await client.PutAsJsonAsync("/remote/v1/workspace-file",
                new { workspacePath = root, file = "note.txt", content = new string('<', 1024 * 1024) }, token);
            Assert.Equal(HttpStatusCode.NoContent, exactLimit.StatusCode);
            Assert.Equal(1024 * 1024, new FileInfo(Path.Combine(root, "note.txt")).Length);
            var overLimit = await client.PutAsJsonAsync("/remote/v1/workspace-file",
                new { workspacePath = root, file = "note.txt", content = new string('x', 1024 * 1024 + 1) }, token);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, overLimit.StatusCode);
            Assert.Equal(1024 * 1024, new FileInfo(Path.Combine(root, "note.txt")).Length);
        }
        finally { await app.StopAsync(token); Directory.Delete(root, true); if (File.Exists(catalog)) File.Delete(catalog); }
    }

    [Fact]
    public async Task RejectsSymlinkEscapeWhenSupported()
    {
        var token = TestContext.Current.CancellationToken;
        var parent = Path.Combine(Path.GetTempPath(), $"devkit-files-{Guid.NewGuid():N}");
        var root = Path.Combine(parent, "root"); var outside = Path.Combine(parent, "outside");
        Directory.CreateDirectory(root); Directory.CreateDirectory(outside);
        var catalog = Path.Combine(parent, "catalog.json");
        await File.WriteAllTextAsync(Path.Combine(outside, "secret.txt"), "secret", token);
        try { Directory.CreateSymbolicLink(Path.Combine(root, "escape"), outside); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException) { Directory.Delete(parent, true); return; }
        await using var app = await StartAsync(root, catalog);
        using var client = Client(app);
        try
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{Base(root)}&directory=escape", token)).StatusCode);
            Assert.NotEqual(HttpStatusCode.NoContent, (await client.PutAsJsonAsync("/remote/v1/workspace-file", new { workspacePath = root, file = "escape/secret.txt", content = "changed" }, token)).StatusCode);
        }
        finally { await app.StopAsync(token); Directory.Delete(parent, true); }
    }

    [Fact]
    public async Task DirectorySwapRaceNeverReadsOutsideTarget()
    {
        var token = TestContext.Current.CancellationToken;
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return;
        var parent = Path.Combine(Path.GetTempPath(), $"devkit-files-race-{Guid.NewGuid():N}");
        var root = Path.Combine(parent, "root"); var outside = Path.Combine(parent, "outside");
        var real = Path.Combine(root, "branch"); var parked = Path.Combine(root, "parked");
        Directory.CreateDirectory(real); Directory.CreateDirectory(outside);
        var catalog = Path.Combine(parent, "catalog.json");
        await File.WriteAllTextAsync(Path.Combine(real, "secret.txt"), "inside", token);
        await File.WriteAllTextAsync(Path.Combine(outside, "secret.txt"), "outside-secret", token);
        await using var app = await StartAsync(root, catalog);
        using var client = Client(app);
        using var stop = new CancellationTokenSource();
        var toggle = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (Directory.Exists(real)) Directory.Move(real, parked);
                    if (!Directory.Exists(real)) Directory.CreateSymbolicLink(real, outside);
                    await Task.Yield();
                    if ((File.GetAttributes(real) & FileAttributes.ReparsePoint) != 0) Directory.Delete(real);
                    if (Directory.Exists(parked)) Directory.Move(parked, real);
                }
                catch (IOException) { await Task.Yield(); }
            }
        }, token);
        try
        {
            for (var index = 0; index < 25; index++)
            {
                var response = await client.GetAsync($"{Base(root, "workspace-file")}&file=branch%2Fsecret.txt", token);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
                    Assert.Equal("inside", body.RootElement.GetProperty("content").GetString());
                }
                else Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
            }
        }
        finally
        {
            stop.Cancel();
            await toggle;
            await app.StopAsync(token);
            Directory.Delete(parent, true);
        }
    }

    [Fact]
    public async Task DirectorySwapRaceNeverWritesOutsideTarget()
    {
        var token = TestContext.Current.CancellationToken;
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return;
        var parent = Path.Combine(Path.GetTempPath(), $"devkit-files-write-race-{Guid.NewGuid():N}");
        var root = Path.Combine(parent, "root"); var outside = Path.Combine(parent, "outside");
        var real = Path.Combine(root, "branch"); var parked = Path.Combine(root, "parked");
        Directory.CreateDirectory(real); Directory.CreateDirectory(outside);
        var catalog = Path.Combine(parent, "catalog.json");
        await File.WriteAllTextAsync(Path.Combine(real, "secret.txt"), "inside", token);
        var outsideFile = Path.Combine(outside, "secret.txt");
        await File.WriteAllTextAsync(outsideFile, "outside-secret", token);
        await using var app = await StartAsync(root, catalog);
        using var client = Client(app);
        using var stop = new CancellationTokenSource();
        var toggle = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (Directory.Exists(real) && !Directory.Exists(parked)) Directory.Move(real, parked);
                    if (!Directory.Exists(real)) Directory.CreateSymbolicLink(real, outside);
                    await Task.Yield();
                    if ((File.GetAttributes(real) & FileAttributes.ReparsePoint) != 0) Directory.Delete(real);
                    if (Directory.Exists(parked)) Directory.Move(parked, real);
                }
                catch (IOException) { await Task.Yield(); }
            }
        }, token);
        try
        {
            for (var index = 0; index < 40; index++)
            {
                await client.PutAsJsonAsync("/remote/v1/workspace-file",
                    new { workspacePath = root, file = "branch/secret.txt", content = "changed" }, token);
                Assert.Equal("outside-secret", await File.ReadAllTextAsync(outsideFile, token));
                await Task.Yield();
            }
        }
        finally
        {
            stop.Cancel();
            await toggle;
            await app.StopAsync(token);
            Directory.Delete(parent, true);
        }
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task WindowsRejectsReparseEscapeAndWindowsPathSyntax()
    {
        var token = TestContext.Current.CancellationToken;
        if (!OperatingSystem.IsWindows()) return;
        var parent = Path.Combine(Path.GetTempPath(), $"devkit-files-win-{Guid.NewGuid():N}");
        var root = Path.Combine(parent, "root");
        var outside = Path.Combine(parent, "outside");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(outside);
        var catalog = Path.Combine(parent, "catalog.json");
        var secret = Path.Combine(outside, "secret.txt");
        await File.WriteAllTextAsync(secret, "outside-secret", token);
        try { Directory.CreateSymbolicLink(Path.Combine(root, "escape"), outside); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Directory.Delete(parent, true);
            return;
        }
        await using var app = await StartAsync(root, catalog);
        using var client = Client(app);
        try
        {
            Assert.NotEqual(HttpStatusCode.OK, (await client.GetAsync($"{Base(root, "workspace-file")}&file=escape%2Fsecret.txt", token)).StatusCode);
            var write = await client.PutAsJsonAsync("/remote/v1/workspace-file",
                new { workspacePath = root, file = "escape/secret.txt", content = "changed" }, token);
            Assert.NotEqual(HttpStatusCode.NoContent, write.StatusCode);
            var stream = await client.PutAsJsonAsync("/remote/v1/workspace-file",
                new { workspacePath = root, file = "note.txt:payload", content = "changed" }, token);
            Assert.Equal(HttpStatusCode.BadRequest, stream.StatusCode);
            Assert.Equal("outside-secret", await File.ReadAllTextAsync(secret, token));
        }
        finally { await app.StopAsync(token); Directory.Delete(parent, true); }
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task WindowsDirectorySwapRaceNeverReadsOrWritesOutsideTarget()
    {
        var token = TestContext.Current.CancellationToken;
        if (!OperatingSystem.IsWindows()) return;
        var parent = Path.Combine(Path.GetTempPath(), $"devkit-files-win-race-{Guid.NewGuid():N}");
        var root = Path.Combine(parent, "root");
        var outside = Path.Combine(parent, "outside");
        var branch = Path.Combine(root, "branch");
        var parked = Path.Combine(root, "parked");
        Directory.CreateDirectory(branch);
        Directory.CreateDirectory(outside);
        var catalog = Path.Combine(parent, "catalog.json");
        var insideFile = Path.Combine(branch, "secret.txt");
        var outsideFile = Path.Combine(outside, "secret.txt");
        await File.WriteAllTextAsync(insideFile, "inside", token);
        await File.WriteAllTextAsync(outsideFile, "outside-secret", token);
        await using var app = await StartAsync(root, catalog);
        using var client = Client(app);
        using var stop = new CancellationTokenSource();
        var toggle = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (Directory.Exists(branch) && !Directory.Exists(parked)) Directory.Move(branch, parked);
                    if (!Directory.Exists(branch)) Directory.CreateSymbolicLink(branch, outside);
                    await Task.Yield();
                    if ((File.GetAttributes(branch) & FileAttributes.ReparsePoint) != 0) Directory.Delete(branch);
                    if (Directory.Exists(parked) && !Directory.Exists(branch)) Directory.Move(parked, branch);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Yield(); }
            }
        }, token);
        try
        {
            for (var index = 0; index < 30; index++)
            {
                var response = await client.GetAsync($"{Base(root, "workspace-file")}&file=branch%2Fsecret.txt", token);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
                    Assert.Equal("inside", body.RootElement.GetProperty("content").GetString());
                }
                else Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
                await client.PutAsJsonAsync("/remote/v1/workspace-file",
                    new { workspacePath = root, file = "branch/secret.txt", content = "changed" }, token);
                Assert.Equal("outside-secret", await File.ReadAllTextAsync(outsideFile, token));
            }
        }
        finally
        {
            stop.Cancel();
            await toggle;
            await app.StopAsync(token);
            Directory.Delete(parent, true);
        }
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task WindowsCanceledAtomicWriteCleansTemporaryFile()
    {
        var token = TestContext.Current.CancellationToken;
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), $"devkit-files-win-cancel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(Path.Combine(root, "note.txt"), "original", token);
        using var parent = WindowsWorkspaceFileSystem.OpenDirectory(root, "");
        Assert.NotNull(parent);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                WindowsWorkspaceFileSystem.WriteAtomicAsync(parent!, "note.txt", new byte[1024 * 1024], canceled.Token));
            Assert.Equal(["note.txt"], Directory.GetFiles(root).Select(path => Path.GetFileName(path)!).ToArray());
            Assert.Equal("original", await File.ReadAllTextAsync(Path.Combine(root, "note.txt"), token));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ListingAndSavingFifoArePromptlyRejectedWithoutBlocking()
    {
        var token = TestContext.Current.CancellationToken;
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return;
        var root = Path.Combine(Path.GetTempPath(), $"devkit-files-fifo-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var catalog = Path.Combine(Path.GetTempPath(), $"devkit-catalog-{Guid.NewGuid():N}.json");
        Assert.Equal(0, mkfifo(Path.Combine(root, "pipe"), 0x180));
        await using var app = await StartAsync(root, catalog);
        using var client = Client(app);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            var listing = await client.GetAsync($"{Base(root)}&directory=", timeout.Token);
            Assert.Equal(HttpStatusCode.OK, listing.StatusCode);
            using var json = JsonDocument.Parse(await listing.Content.ReadAsStringAsync(timeout.Token));
            var pipe = json.RootElement.GetProperty("entries").EnumerateArray()
                .Single(entry => entry.GetProperty("name").GetString() == "pipe");
            Assert.False(pipe.GetProperty("readable").GetBoolean());
            var save = await client.PutAsJsonAsync("/remote/v1/workspace-file",
                new { workspacePath = root, file = "pipe", content = "should not replace special file" }, timeout.Token);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, save.StatusCode);
        }
        finally
        {
            await app.StopAsync(token);
            Directory.Delete(root, true);
            if (File.Exists(catalog)) File.Delete(catalog);
        }
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("macos")]
    public async Task AtomicWriteCancellationRemovesTemporaryFile()
    {
        var token = TestContext.Current.CancellationToken;
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return;
        var root = Path.Combine(Path.GetTempPath(), $"devkit-files-cancel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var existing = Path.Combine(root, "note.txt");
        await File.WriteAllTextAsync(existing, "original", token);
        var fd = open(root, OperatingSystem.IsMacOS() ? 0x100000 : 0x10000, 0);
        Assert.True(fd >= 0);
        using var parent = new SafeFileHandle((IntPtr)fd, ownsHandle: true);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                WorkspaceFilesEndpoints.WriteAtomicAsync(parent, "note.txt", new byte[1024 * 1024],
                    UnixFileMode.UserRead | UnixFileMode.UserWrite, canceled.Token));
            Assert.Equal(["note.txt"], Directory.GetFiles(root).Select(path => Path.GetFileName(path)!).ToArray());
            Assert.Equal("original", await File.ReadAllTextAsync(existing, token));
        }
        finally { Directory.Delete(root, true); }
    }

    [DllImport("libc", SetLastError = true, EntryPoint = "mkfifo")]
    private static extern int mkfifo(string pathname, uint mode);
    [DllImport("libc", SetLastError = true, EntryPoint = "open")]
    private static extern int open(string pathname, int flags, uint mode);

    private static string Base(string root, string route = "workspace-files") => $"/remote/v1/{route}?workspacePath={Uri.EscapeDataString(root)}";
    private static HttpClient Client(WebApplication app)
    {
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new HttpClient { BaseAddress = new Uri(address) };
    }
    private static async Task<WebApplication> StartAsync(string root, string catalogPath)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = 64 * 1024;
            options.Listen(IPAddress.Loopback, 0);
        });
        var catalog = new WorkspaceCatalog(catalogPath);
        catalog.RegisterProject(root);
        builder.Services.AddSingleton(catalog);
        var app = builder.Build(); WorkspaceFilesEndpoints.Map(app.MapGroup("/remote/v1")); await app.StartAsync(); return app;
    }
}
