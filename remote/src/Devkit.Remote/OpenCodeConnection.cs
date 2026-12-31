using System.ComponentModel;
using System.Diagnostics;
using System.Text;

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
            status = await WaitForServiceAsync();
        }
        else if (!IsServiceOrigin(status))
        {
            status = await WaitForServiceAsync();
        }

        var origin = LoopbackOrigin(status, "Devkit Remote could not find a loopback OpenCode service. Check `opencode service status`.");
        password = await ReadServiceAsync("get", "password");
        if (password.Length == 0)
            throw new InvalidOperationException("Devkit Remote could not obtain the OpenCode service password. Run it as the user who runs OpenCode.");

        return (origin, password);
    }

    private static async Task<string> WaitForServiceAsync()
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(10))
        {
            var status = await ReadServiceAsync("status");
            if (IsServiceOrigin(status))
                return status;
            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }

        throw new InvalidOperationException("Devkit Remote started the OpenCode service, but it did not become ready. Check `opencode service status`.");
    }

    private static bool IsServiceOrigin(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var origin) && origin.IsLoopback &&
        origin.Scheme is "http" or "https" && origin.PathAndQuery == "/" &&
        origin.UserInfo.Length == 0 && origin.Fragment.Length == 0;

    private static async Task StartServiceAsync()
    {
        var start = OpenCodeCli.CreateStartInfo("service", "start");
        try
        {
            var result = await OpenCodeCli.RunAsync(start, TimeSpan.FromSeconds(10));
            if (result.ExitCode != 0)
                throw new InvalidOperationException("Devkit Remote could not start the OpenCode service. Check `opencode service status`.");
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException("Devkit Remote could not run `opencode`. Install OpenCode V2 and make sure it is on PATH.");
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("Starting the OpenCode service timed out. Check `opencode service status`.");
        }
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
        var start = OpenCodeCli.CreateStartInfo(new[] { "service" }.Concat(arguments).ToArray());
        try
        {
            var result = await OpenCodeCli.RunAsync(start, TimeSpan.FromSeconds(5));
            if (result.ExitCode != 0)
                throw new InvalidOperationException("OpenCode service discovery failed. Check `opencode service status`.");
            return result.Output.TrimEnd('\r', '\n');
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException("Devkit Remote could not run `opencode`. Install OpenCode V2 and make sure it is on PATH.");
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("OpenCode service discovery timed out. Check `opencode service status`.");
        }
    }
}

internal static class OpenCodeCli
{
    internal sealed record ProcessResult(int ExitCode, string Output);

    internal static async Task<ProcessResult> RunAsync(ProcessStartInfo start, TimeSpan timeout)
    {
        using var process = new Process { StartInfo = start };
        process.Start();
        using var cancellation = new CancellationTokenSource(timeout);
        var output = ReadBoundedAsync(process.StandardOutput, 4096, cancellation.Token);
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellation.Token);
        try
        {
            await process.WaitForExitAsync(cancellation.Token);
            await Task.WhenAll(output, errors);
            return new ProcessResult(process.ExitCode, await output);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            KillProcessTree(process);
            await WaitForExitAfterKillAsync(process);
            await FinishDrainsAsync(output, errors);
            throw new TimeoutException();
        }
        finally
        {
            if (!HasExited(process))
            {
                KillProcessTree(process);
                await WaitForExitAfterKillAsync(process);
            }
            await FinishDrainsAsync(output, errors);
        }
    }

    internal static void KillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) when (HasExited(process)) { }
        catch (Win32Exception) when (HasExited(process)) { }
    }

    private static bool HasExited(Process process)
    {
        try { return process.HasExited; }
        catch (InvalidOperationException) { return true; }
    }

    private static async Task WaitForExitAfterKillAsync(Process process)
    {
        try { await process.WaitForExitAsync(); }
        catch (InvalidOperationException) when (HasExited(process)) { }
    }

    private static async Task FinishDrainsAsync(params Task[] drains)
    {
        try { await Task.WhenAll(drains); }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, int limit, CancellationToken token)
    {
        var buffer = new char[1024];
        var result = new StringBuilder();
        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(), token);
            if (count == 0) return result.ToString();
            if (result.Length < limit) result.Append(buffer, 0, Math.Min(count, limit - result.Length));
        }
    }

    internal static ProcessStartInfo CreateStartInfo(params string[] arguments)
        => CreateStartInfo(Resolve(Environment.GetEnvironmentVariable("PATH"), OperatingSystem.IsWindows()), arguments);

    internal static ProcessStartInfo CreateStartInfo((string File, string? Script) executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable.File)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (executable.Script is not null) start.ArgumentList.Add(executable.Script);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    internal static (string File, string? Script) Resolve(string? path, bool windows)
    {
        foreach (var directory in (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var native = Path.Combine(directory, windows ? "opencode.exe" : "opencode");
            if (File.Exists(native)) return (native, null);
            if (windows)
            {
                var shim = Path.Combine(directory, "opencode.cmd");
                var script = Path.Combine(directory, "opencode");
                if (File.Exists(shim) && File.Exists(script))
                {
                    var node = (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                        .Select(p => Path.Combine(p, "node.exe")).FirstOrDefault(File.Exists);
                    if (node is not null) return (node, script);
                }
            }
        }
        throw new InvalidOperationException("Devkit Remote could not find OpenCode on PATH. Install OpenCode V2 and make sure its executable is available.");
    }
}
