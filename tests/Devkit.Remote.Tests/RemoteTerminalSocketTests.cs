using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class RemoteTerminalSocketTests
{
    [Fact]
    public void Terminal_uses_the_configured_executable_shell_when_it_is_available()
    {
        var expected = OperatingSystem.IsLinux() && File.Exists("/usr/bin/bash") ? "/usr/bin/bash" : "/bin/bash";
        Assert.Equal(expected, TerminalSocket.ResolveShellExecutable("/usr/bin/bash"));
        Assert.Equal("/bin/bash", TerminalSocket.ResolveShellExecutable("bash"));
        Assert.Equal("/bin/bash", TerminalSocket.ResolveShellExecutable("/missing/shell"));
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

        await socket.SendAsync(
            Encoding.UTF8.GetBytes("""{"type":"input","data":"printf 'devkit-home-check=%s\\n' \"$HOME\"\r"}"""),
            WebSocketMessageType.Text,
            true,
            timeout.Token);
        var expectedHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var homeOutput = await ReceiveUntilAsync(socket, frame =>
            frame.TryGetProperty("data", out var data) && data.GetString()?.Contains(
                $"devkit-home-check={expectedHome}", StringComparison.Ordinal) == true,
            timeout.Token);
        Assert.Contains(
            $"devkit-home-check={expectedHome}",
            homeOutput.GetProperty("data").GetString(),
            StringComparison.Ordinal);

        await socket.SendAsync(
            Encoding.UTF8.GetBytes("""{"type":"input","data":"printf 'devkit-terminal-input-ok\\n'\r"}"""),
            WebSocketMessageType.Text,
            true,
            timeout.Token);
        var output = await ReceiveUntilAsync(socket, frame =>
            frame.TryGetProperty("data", out var data) && data.GetString()?.Contains(
                "devkit-terminal-input-ok", StringComparison.Ordinal) == true,
            timeout.Token);

        Assert.Contains("devkit-terminal-input-ok", output.GetProperty("data").GetString(), StringComparison.Ordinal);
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
