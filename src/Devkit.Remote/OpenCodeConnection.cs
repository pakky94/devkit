using System.ComponentModel;
using System.Diagnostics;

namespace Devkit.Remote;

internal static class OpenCodeConnection
{
    internal static async Task<(Uri Origin, string? Password)> ResolveAsync(IConfiguration configuration)
    {
        var address = configuration["DEVKIT_REMOTE_OPENCODE_URL"];
        var password = configuration["DEVKIT_REMOTE_OPENCODE_PASSWORD"];
        if (!string.IsNullOrEmpty(address) || !string.IsNullOrEmpty(password))
        {
            return (LoopbackOrigin(
                string.IsNullOrEmpty(address) ? "http://127.0.0.1:49374/" : address,
                "Set DEVKIT_REMOTE_OPENCODE_URL to the origin of a loopback OpenCode V2 service."), password);
        }

        var status = await ReadServiceAsync("status");
        if (status == "stopped")
        {
            await StartServiceAsync();
            status = await ReadServiceAsync("status");
            if (status == "stopped")
                throw new InvalidOperationException("Devkit Remote started the OpenCode service, but it is still stopped. Check `opencode service status`.");
        }

        var origin = LoopbackOrigin(status, "Devkit Remote could not find a loopback OpenCode service. Check `opencode service status`.");
        password = await ReadServiceAsync("get", "password");
        if (password.Length == 0)
            throw new InvalidOperationException("Devkit Remote could not obtain the OpenCode service password. Run it as the user who runs OpenCode.");

        return (origin, password);
    }

    private static async Task StartServiceAsync()
    {
        var start = new ProcessStartInfo("opencode")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("service");
        start.ArgumentList.Add("start");

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException("Devkit Remote could not run `opencode`. Install OpenCode V2 and make sure it is on PATH.");
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
        var output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
        try
        {
            await Task.WhenAll(errors, output, process.WaitForExitAsync(timeout.Token));
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            if (!process.HasExited)
                process.Kill();
            throw new InvalidOperationException("Starting the OpenCode service timed out. Check `opencode service status`.");
        }

        if (process.ExitCode != 0)
            throw new InvalidOperationException("Devkit Remote could not start the OpenCode service. Check `opencode service status`.");
    }

    private static Uri LoopbackOrigin(string address, string error)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var origin) || !origin.IsLoopback ||
            origin.Scheme is not ("http" or "https") || origin.PathAndQuery != "/" ||
            origin.UserInfo.Length != 0 || origin.Fragment.Length != 0)
            throw new InvalidOperationException(error);
        return origin;
    }

    private static async Task<string> ReadServiceAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo("opencode")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("service");
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException("Devkit Remote could not run `opencode`. Install OpenCode V2 and make sure it is on PATH.");
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
        try
        {
            await Task.WhenAll(output, errors, process.WaitForExitAsync(timeout.Token));
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            if (!process.HasExited)
                process.Kill();
            throw new InvalidOperationException("OpenCode service discovery timed out. Check `opencode service status`.");
        }

        if (process.ExitCode != 0)
            throw new InvalidOperationException("OpenCode service discovery failed. Check `opencode service status`.");
        return (await output).TrimEnd('\r', '\n');
    }
}
