using System.Diagnostics;

namespace Devkit.Cli.Tests;

internal sealed class CliWorkspace : IDisposable
{
    private readonly DirectoryInfo workspace = Directory.CreateTempSubdirectory("devkit-cli-");
    internal string Root => workspace.FullName;
    internal string OpenCodeConfig => Path.Combine(Root, "opencode-user");

    internal async Task<CommandResult> Run(string workingDirectory, params string[] arguments)
    {
        using var process = Start(workingDirectory, arguments);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw new TimeoutException($"Command timed out: devkit {string.Join(' ', arguments)}");
        }
        return new CommandResult(process.ExitCode, await output, await error);
    }

    internal Process Start(string workingDirectory, params string[] arguments)
    {
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        var startInfo = new ProcessStartInfo(dotnet)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "cli", "bin", "devkit", "devkit.dll"));
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        foreach (var key in startInfo.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
            startInfo.Environment.Remove(key);
        startInfo.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        startInfo.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(Root, "gitconfig");
        startInfo.Environment["OPENCODE_CONFIG_DIR"] = OpenCodeConfig;
        startInfo.Environment[OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME"] = Root;

        return Process.Start(startInfo)!;
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (var file in workspace.EnumerateFiles("*", SearchOption.AllDirectories))
                file.Attributes &= ~FileAttributes.ReadOnly;
        }
        workspace.Delete(recursive: true);
    }
}

internal sealed record CommandResult(int ExitCode, string Output, string Error)
{
    internal void AssertExitCode(int expected) =>
        Assert.True(ExitCode == expected, $"Expected exit code {expected}, got {ExitCode}.\nstdout:\n{Output}\nstderr:\n{Error}");
}
