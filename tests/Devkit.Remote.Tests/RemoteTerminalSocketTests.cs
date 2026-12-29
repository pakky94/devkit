using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class RemoteTerminalSocketTests
{
    [WindowsFact]
    public async Task Windows_ConPTY_shell_receives_unicode_environment_values()
    {
        const string variable = "DEVKIT_CONPTY_UNICODE_TEST";
        const string expected = "window-value-雪-🧪-fin";
        var commandProcessor = Environment.GetEnvironmentVariable("COMSPEC") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
        var environment = Environment.GetEnvironmentVariables()
            .Cast<System.Collections.DictionaryEntry>()
            .Where(item => item.Key is string && item.Value is string)
            .ToDictionary(item => (string)item.Key, item => (string)item.Value!, StringComparer.OrdinalIgnoreCase);
        environment[variable] = expected;
        using var backend = new WindowsConPtyBackend(
            commandProcessor,
            Environment.CurrentDirectory,
            environment);

        await backend.Writer.WriteAsync(Encoding.UTF8.GetBytes($"echo %{variable}%\r"));
        var output = new byte[4096];
        using var captured = new MemoryStream();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            int count;
            try { count = await backend.Reader.ReadAsync(output, timeout.Token).AsTask().WaitAsync(timeout.Token); }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { break; }
            if (count == 0) break;
            captured.Write(output, 0, count);
            if (Encoding.UTF8.GetString(captured.ToArray()).Contains(expected, StringComparison.Ordinal))
                return;
        }

        Assert.Fail($"ConPTY output did not contain the Unicode environment value before timeout. Output: {Encoding.UTF8.GetString(captured.ToArray())}");
    }

    [Fact]
    public void Windows_shell_resolution_searches_path_and_falls_back_to_command_processor()
    {
        var directory = Path.Combine(Path.GetTempPath(), "devkit-shell-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var shell = Path.Combine(directory, "pwsh.exe");
            File.WriteAllText(shell, "");
            Assert.Equal(shell, TerminalSocket.ResolveWindowsShellExecutable(
                "pwsh", directory, ".exe;.cmd", null, directory));
            Assert.Equal(shell, TerminalSocket.ResolveWindowsShellExecutable(
                shell, "", ".EXE", null, directory));
            Assert.Equal(Path.Combine(directory, "cmd.exe"), TerminalSocket.ResolveWindowsShellExecutable(
                "missing-shell", "", ".EXE", null, directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Windows_environment_block_sorts_entries_and_ends_with_double_nul()
    {
        var block = WindowsConPtyBackend.BuildEnvironmentBlock(new Dictionary<string, string>
        {
            ["Z_LAST"] = "last",
            ["DEVKIT_TEST_OVERRIDE"] = "overridden",
            ["DEVKIT_TEST_ADDED"] = "added"
        });

        Assert.Equal(
            "DEVKIT_TEST_ADDED=added\0DEVKIT_TEST_OVERRIDE=overridden\0Z_LAST=last\0\0",
            block);
        Assert.Equal("\0\0", WindowsConPtyBackend.BuildEnvironmentBlock(
            new Dictionary<string, string>()));
    }

    [Fact]
    public void Terminal_platform_dispatch_matches_available_native_backend()
    {
        Assert.Equal(
            OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows(),
            TerminalPlatform.IsSupported);
        if (!OperatingSystem.IsWindows()) return;

        using var backend = TerminalPlatform.Create(
            TerminalSocket.ResolveShellExecutable(null),
            Environment.CurrentDirectory,
            new Dictionary<string, string>());
        backend.Resize(35, 100);
        Assert.True(backend.Reader.CanRead);
        Assert.True(backend.Writer.CanWrite);
    }

    [Fact]
    public async Task Unsupported_platform_returns_actionable_501_without_websocket_validation()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var app = builder.Build();
        app.MapGet("/remote/v1/terminal", (HttpContext context, IHostApplicationLifetime host) =>
            TerminalSocket.RunAsync(context, host, terminalSupported: false));
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient();

        using var response = await client.GetAsync(address + "/remote/v1/terminal",
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
        Assert.Contains("Windows 10 version 1809", await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public void Terminal_uses_the_configured_executable_shell_when_it_is_available()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(Environment.GetEnvironmentVariable("COMSPEC") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"),
                TerminalSocket.ResolveShellExecutable(null));
            Assert.Equal(Environment.GetEnvironmentVariable("COMSPEC") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"),
                TerminalSocket.ResolveShellExecutable("/missing/shell"));
        }
        else
        {
            var expected = OperatingSystem.IsMacOS() ? "/bin/zsh" : "/bin/bash";
            var candidate = OperatingSystem.IsLinux() && File.Exists("/usr/bin/bash") ? "/usr/bin/bash" : expected;
            Assert.Equal(candidate, TerminalSocket.ResolveShellExecutable(candidate));
            Assert.Equal(expected, TerminalSocket.ResolveShellExecutable("bash"));
            Assert.Equal(expected, TerminalSocket.ResolveShellExecutable("/missing/shell"));
            Assert.Equal(expected, TerminalSocket.ResolveShellExecutable(null));
        }
    }

    [Fact]
    public async Task Terminal_socket_forwards_input_to_the_attached_shell()
    {
        var testToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var app = builder.Build();
        app.UseWebSockets();
        app.MapTerminalSocket();
        await app.StartAsync(testToken);

        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var socket = new ClientWebSocket();
        socket.Options.AddSubProtocol("devkit.remote.v1");
        socket.Options.SetRequestHeader("Origin", address);
        var uri = new Uri(address.Replace("http://", "ws://", StringComparison.Ordinal) +
            "/remote/v1/terminal?cwd=" + Uri.EscapeDataString(Environment.CurrentDirectory));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await socket.ConnectAsync(uri, timeout.Token);
        await socket.SendAsync(
            Encoding.UTF8.GetBytes("""{"type":"attach"}"""),
            WebSocketMessageType.Text,
            true,
            timeout.Token);

        var attached = await ReceiveUntilAsync(socket, frame =>
            frame.TryGetProperty("type", out var type) && type.GetString() == "attached", timeout.Token);
        Assert.Equal("attached", attached.GetProperty("type").GetString());

        var homeCommand = OperatingSystem.IsWindows()
            ? "echo devkit-home-check=%USERPROFILE%\r"
            : "printf 'devkit-home-check=%s\\n' \"$HOME\"\r";
        await socket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(new { type = "input", data = homeCommand }),
            WebSocketMessageType.Text,
            true,
            timeout.Token);
        var expectedHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        await ReceiveOutputAsync(socket, $"devkit-home-check={expectedHome}", timeout.Token);

        var markerCommand = OperatingSystem.IsWindows()
            ? "echo devkit-terminal-input-ok\r"
            : "printf 'devkit-terminal-input-ok\\n'\r";
        await socket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(new { type = "input", data = markerCommand }),
            WebSocketMessageType.Text,
            true,
            timeout.Token);
        await ReceiveOutputAsync(socket, "devkit-terminal-input-ok", timeout.Token);
    }

    private static async Task ReceiveOutputAsync(WebSocket socket, string expected, CancellationToken token)
    {
        var output = new StringBuilder();
        try
        {
            await ReceiveUntilAsync(socket, frame =>
            {
                if (frame.TryGetProperty("data", out var data)) output.Append(data.GetString());
                return output.ToString().Contains(expected, StringComparison.Ordinal);
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Assert.Fail($"Terminal did not emit {expected}. Output: {JsonSerializer.Serialize(output.ToString())}");
        }
    }

    private static async Task<JsonElement> ReceiveUntilAsync(
        WebSocket socket,
        Func<JsonElement, bool> predicate,
        CancellationToken token)
    {
        var buffer = new byte[8192];
        using var message = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, token);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new WebSocketException("Terminal socket closed before the expected frame arrived.");
            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;

            using var document = JsonDocument.Parse(message.ToArray());
            var frame = document.RootElement.Clone();
            message.SetLength(0);
            if (predicate(frame)) return frame;
        }
    }
}

public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = 0)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!OperatingSystem.IsWindows())
            Skip = "ConPTY integration tests require Windows.";
    }
}
