using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

try
{
    var homeVariable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
    var home = Environment.GetEnvironmentVariable(homeVariable);
    if (string.IsNullOrWhiteSpace(home) || !Path.IsPathFullyQualified(home))
        throw new IOException($"Set {homeVariable} to your absolute home directory.");

    var configPath = Path.Combine(home, ".devkit", "launcher.json");
    LauncherConfig? config;
    try
    {
        using var configFile = File.OpenRead(configPath);
        config = JsonSerializer.Deserialize<LauncherConfig>(configFile);
    }
    catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
    {
        throw new IOException($"Create '{configPath}' with a 'repoPath' field pointing to the absolute path of your devkit clone.", error);
    }
    catch (JsonException error)
    {
        throw new IOException($"Invalid JSON in '{configPath}': {error.Message}", error);
    }
    if (string.IsNullOrWhiteSpace(config?.RepoPath) || !Path.IsPathFullyQualified(config.RepoPath))
        throw new IOException($"Set 'repoPath' in '{configPath}' to the absolute path of your devkit clone.");

    var executable = Path.Combine(config.RepoPath, "bin", "devkit", OperatingSystem.IsWindows() ? "devkit.exe" : "devkit");
    if (!File.Exists(executable))
        throw new IOException($"Devkit executable not found at '{executable}'. In the clone, run dotnet publish src/Devkit.Cli/Devkit.csproj.");

    var command = new ProcessStartInfo(executable) { UseShellExecute = false };
    foreach (var argument in args)
        command.ArgumentList.Add(argument);

    // Both processes share the terminal. Let the child handle Ctrl+C and return its exit code.
    ConsoleCancelEventHandler waitForChild = (_, eventArgs) => eventArgs.Cancel = true;
    Console.CancelKeyPress += waitForChild;
    try
    {
        using var child = Process.Start(command)!;
        child.WaitForExit();
        return child.ExitCode;
    }
    finally
    {
        Console.CancelKeyPress -= waitForChild;
    }
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException)
{
    Console.Error.WriteLine($"devkit launcher: {error.Message}");
    return 1;
}

internal sealed record LauncherConfig([property: JsonPropertyName("repoPath")] string? RepoPath);
