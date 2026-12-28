using System.Diagnostics;
using System.ComponentModel;
using System.Text;

namespace Devkit.Remote;

internal static class WorkspaceDiffEndpoints
{
    private const int MaxDiffBytes = 1024 * 1024;
    internal const int MaxGitErrorChars = 16 * 1024;
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(5);

    internal static void Map(RouteGroupBuilder api) =>
        api.MapGet("/workspace-diff", GetAsync);

    private static async Task<IResult> GetAsync(
        string? workspacePath, string? file, WorkspaceCatalog catalog, CancellationToken token)
    {
        var resolved = await ResolveWorkspacePathAsync(workspacePath, catalog, token);
        if (resolved.Error is not null) return resolved.Error;
        var root = resolved.Path!;
        var isGit = await RunGitAsync(root, ["rev-parse", "--show-toplevel"], token);
        if (isGit.ExitCode != 0)
            return Results.Conflict(new { error = "Workspace is not a Git repository." });

        var staged = await ReadPathsAsync(root, ["diff", "--cached", "--name-only", "-z", "--"], token);
        var unstaged = await ReadPathsAsync(root, ["diff", "--name-only", "-z", "--"], token);
        var untracked = await ReadPathsAsync(root, ["ls-files", "--others", "--exclude-standard", "-z"], token);
        if (staged.Error is not null || unstaged.Error is not null || untracked.Error is not null)
            return Results.Problem("Could not read Git changes for this workspace.", statusCode: 502);

        var stagedSet = staged.Paths!.ToHashSet(StringComparer.Ordinal);
        var unstagedSet = unstaged.Paths!.ToHashSet(StringComparer.Ordinal);
        var untrackedSet = untracked.Paths!.ToHashSet(StringComparer.Ordinal);
        var names = stagedSet.Concat(unstagedSet).Concat(untrackedSet).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray();
        if (file is null)
            return Results.Ok(new DiffResponse(names.Select(path => new ChangedFile(path,
                stagedSet.Contains(path), unstagedSet.Contains(path), untrackedSet.Contains(path))).ToArray(), null));
        if (file.Length > 4096 || !names.Contains(file, StringComparer.Ordinal))
            return Results.BadRequest(new { error = "Select a file from this workspace's changed-file list." });

        var diff = new StringBuilder();
        var hasUntracked = untrackedSet.Contains(file);
        if (stagedSet.Contains(file))
        {
            var result = await RunGitAsync(root,
                ["diff", "--cached", "--no-ext-diff", "--no-textconv", "--no-color", "--unified=3", "--", file], token);
            if (result.Error is not null) return DiffFailure(result.Error);
            if (result.Output.Contains("Binary files ", StringComparison.Ordinal))
                return Results.Ok(new DiffResponse(null, "Binary file; text diff is unavailable."));
            diff.Append(result.Output);
        }
        if (unstagedSet.Contains(file))
        {
            var result = await RunGitAsync(root,
                ["diff", "--no-ext-diff", "--no-textconv", "--no-color", "--unified=3", "--", file], token);
            if (result.Error is not null) return DiffFailure(result.Error);
            if (result.Output.Contains("Binary files ", StringComparison.Ordinal))
                return Results.Ok(new DiffResponse(null, "Binary file; text diff is unavailable."));
            diff.Append(result.Output);
        }
        if (hasUntracked)
        {
            var full = Path.GetFullPath(Path.Combine(root, file));
            byte[]? bytes;
            try
            {
                if (!IsWithin(root, full) || !File.Exists(full) || HasReparsePoint(root, full))
                    return Results.Problem("Untracked file is not a readable regular file.", statusCode: 422);
                bytes = await ReadFileBoundedAsync(full, token);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            { return Results.Problem("Untracked file could not be read.", statusCode: 422); }
            if (bytes is null) return TooLarge();
            if (bytes.AsSpan().Contains((byte)0)) return Results.Ok(new DiffResponse(null, "Binary file; text diff is unavailable."));
            string text;
            try { text = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { return Results.Ok(new DiffResponse(null, "File is not valid UTF-8; text diff is unavailable.")); }
            diff.Append("--- /dev/null\n+++ b/").Append(file).Append('\n').Append("@@ -0,0 +1,")
                .Append(text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith('\n') ? 0 : 1))
                .Append(" @@\n");
            foreach (var line in text.Length == 0 ? [] : text.Split('\n'))
            {
                if (line.Length == 0 && text.EndsWith('\n')) break;
                diff.Append('+').Append(line).Append('\n');
            }
        }
        if (Encoding.UTF8.GetByteCount(diff.ToString()) > MaxDiffBytes) return TooLarge();
        return Results.Ok(new DiffResponse(null, diff.ToString()));
    }

    private static IResult DiffFailure(string error) =>
        error == "Git output exceeded the 1 MiB diff limit."
            ? TooLarge()
            : Results.Problem("Git could not produce this diff.", statusCode: 502);

    private static IResult TooLarge() =>
        Results.Ok(new DiffResponse(null, "Diff exceeds the 1 MiB display limit."));

    private static async Task<(string[]? Paths, string? Error)> ReadPathsAsync(
        string root, string[] args, CancellationToken token)
    {
        var result = await RunGitAsync(root, args, token, 4 * 1024 * 1024);
        if (result.Error is not null || result.ExitCode != 0) return (null, result.Error ?? "Git failed.");
        return (result.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries), null);
    }

    private static async Task<GitResult> RunGitAsync(
        string root, string[] args, CancellationToken token, int maxBytes = MaxDiffBytes)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        start.Environment["GIT_PAGER"] = "cat";
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(GitTimeout);
        try
        {
            process.Start();
            var outputTask = ReadBoundedAsync(process.StandardOutput, maxBytes, timeout.Token);
            var errorTask = ReadBoundedErrorAsync(process.StandardError, MaxGitErrorChars, timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return new GitResult(process.ExitCode, await outputTask, await errorTask, null);
        }
        catch (DiffTooLargeException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            return new GitResult(-1, "", "", "Git output exceeded the 1 MiB diff limit.");
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            return new GitResult(-1, "", "", token.IsCancellationRequested ? "Cancelled." : "Git timed out or output was too large.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        { return new GitResult(-1, "", "", error.Message); }
    }

    internal static async Task<string> ReadBoundedAsync(StreamReader reader, int maxBytes, CancellationToken token)
    {
        var buffer = new char[8192];
        var output = new StringBuilder();
        var byteCount = 0;
        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(), token);
            if (count == 0) return output.ToString();
            byteCount += Encoding.UTF8.GetByteCount(buffer, 0, count);
            if (byteCount > maxBytes)
                throw new DiffTooLargeException();
            output.Append(buffer, 0, count);
        }
    }

    internal static async Task<string> ReadBoundedErrorAsync(
        StreamReader reader, int maxChars, CancellationToken token)
    {
        var buffer = new char[8192];
        var output = new StringBuilder(Math.Min(maxChars, 8192));
        var truncated = false;
        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(), token);
            if (count == 0) break;
            var remaining = maxChars - output.Length;
            if (remaining > 0) output.Append(buffer, 0, Math.Min(remaining, count));
            if (count > remaining) truncated = true;
        }
        if (truncated)
        {
            const string marker = " [stderr truncated]";
            if (output.Length + marker.Length > maxChars)
                output.Length = Math.Max(0, maxChars - marker.Length);
            output.Append(marker.AsSpan(0, Math.Min(marker.Length, maxChars)));
        }
        return output.ToString();
    }

    private static async Task<byte[]?> ReadFileBoundedAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length > MaxDiffBytes) return null;
        using var buffer = new MemoryStream((int)stream.Length);
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(), token);
            if (read == 0) return buffer.ToArray();
            if (buffer.Length + read > MaxDiffBytes) return null;
            buffer.Write(chunk, 0, read);
        }
    }

    internal sealed class DiffTooLargeException : Exception { }

    internal static async Task<(string? Path, IResult? Error)> ResolveWorkspacePathAsync(
        string? input, WorkspaceCatalog catalog, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(input)) return (null, Results.BadRequest(new { error = "A workspace path is required." }));
        string path;
        try { path = Path.GetFullPath(input); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        { return (null, Results.BadRequest(new { error = "Invalid workspace path." })); }
        if (!Directory.Exists(path)) return (null, Results.NotFound(new { error = "Workspace does not exist." }));
        foreach (var project in catalog.Projects)
        {
            if (string.Equals(project.Path, path, StringComparison.Ordinal)) return (path, null);
            if (!ProjectEndpoints.IsGitRepository(project.Path)) continue;
            var worktrees = await ProjectEndpoints.ListWorktreesAsync(project.Path, token);
            if (worktrees.Items.Any(worktree => string.Equals(worktree.Path, path, StringComparison.Ordinal)))
                return (path, null);
        }
        return (null, Results.NotFound(new { error = "Workspace is not registered." }));
    }

    private static bool IsWithin(string root, string candidate)
    {
        var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(candidate).StartsWith(prefix, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static bool HasReparsePoint(string root, string candidate)
    {
        var current = candidate;
        while (IsWithin(root, current))
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true;
            current = Path.GetDirectoryName(current)!;
            if (string.Equals(current, root, OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                return (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0;
        }
        return true;
    }

    private sealed record GitResult(int ExitCode, string Output, string ErrorOutput, string? Error);
    private sealed record ChangedFile(string Path, bool Staged, bool Unstaged, bool Untracked);
    private sealed record DiffResponse(ChangedFile[]? Files, string? Diff);
}
