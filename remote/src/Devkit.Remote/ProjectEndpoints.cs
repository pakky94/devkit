using System.Diagnostics;

namespace Devkit.Remote;

internal static partial class ProjectEndpoints
{
    internal static void MapProjectEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/remote/v1").AddEndpointFilter(async (context, next) =>
        {
            if (!BrowserOrigin.IsSameOriginMutation(context.HttpContext.Request))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            return await next(context);
        });

        api.MapGet("/projects/root", () => Results.Ok(new { path = DefaultProjectRoot() }));
        api.MapGet("/projects", (string? path, bool? browse) =>
        {
            var root = ResolveDirectory(path ?? DefaultProjectRoot(), allowMissing: false);
            if (root.Error is not null) return root.Error;
            try
            {
                var directories = Directory.GetDirectories(root.Path!)
                    .OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
                if (browse == true)
                    return Results.Ok(new
                    {
                        path = root.Path,
                        parentPath = Directory.GetParent(root.Path!)?.FullName,
                        folders = directories.Select(x => new { name = Path.GetFileName(x), path = x }),
                    });
                return Results.Ok(directories.Select(x => new { name = Path.GetFileName(x), path = x, isGit = IsGitRepository(x) }));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Results.Problem("Could not read this folder.", statusCode: StatusCodes.Status400BadRequest);
            }
        });

        api.MapPost("/projects", (CreateProject request) =>
        {
            if (!ValidName(request.Name)) return Results.BadRequest(new { error = "Folder name must be a single safe directory name." });
            var parent = ResolveDirectory(request.ParentPath, allowMissing: false);
            if (parent.Error is not null) return parent.Error;
            var destination = Path.GetFullPath(Path.Combine(parent.Path!, request.Name));
            if (!IsWithin(parent.Path!, destination)) return Results.BadRequest(new { error = "Project path is outside its parent directory." });
            if (Directory.Exists(destination) || File.Exists(destination)) return Results.Conflict(new { error = "Folder already exists." });
            try { Directory.CreateDirectory(destination); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest); }
            return Results.Created($"/remote/v1/projects?path={Uri.EscapeDataString(parent.Path!)}", new { name = request.Name, path = destination, isGit = false });
        });

        api.MapGet("/worktrees", async (string? projectPath, CancellationToken token) =>
        {
            var project = ResolveGitProject(projectPath);
            if (project.Error is not null) return project.Error;
            var worktrees = await ListWorktreesAsync(project.Path!, token);
            return worktrees.Error is not null ? worktrees.Error : Results.Ok(worktrees.Items);
        });

        api.MapPost("/worktrees", async (CreateWorktree request, CancellationToken token) =>
        {
            var project = ResolveGitProject(request.ProjectPath);
            if (project.Error is not null) return project.Error;
            if (!ValidName(request.Name) || string.IsNullOrWhiteSpace(request.Branch) ||
                request.Branch.Length > 200 || request.Branch.StartsWith('-'))
                return Results.BadRequest(new { error = "Worktree name or branch is invalid." });
            var branchCheck = await RunGit(project.Path!, ["check-ref-format", "--branch", request.Branch], token);
            if (branchCheck.ExitCode != 0)
                return Results.BadRequest(new { error = "Invalid Git branch name.", detail = branchCheck.Error.Trim() });
            var parentResult = request.ParentPath is null ? (project.Path, (IResult?)null) : ResolveDirectory(request.ParentPath, false);
            if (parentResult.Item2 is not null) return parentResult.Item2;
            var parent = parentResult.Item1!;
            var destination = Path.GetFullPath(Path.Combine(parent, request.Name));
            return await AddWorktreeAsync(project.Path!, destination, request.Branch,
                BuildWorktreeArguments(request, destination), createParent: false, token);
        });

        MapWorktreeCreation(api);
    }

    private static string DefaultProjectRoot()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var projects = Path.Combine(home, "Projects");
        return Directory.Exists(projects) ? projects : home;
    }

    internal static IReadOnlyList<WorktreeInfo> ParseWorktrees(string output)
    {
        var worktrees = new List<WorktreeInfo>();
        string? path = null, branch = null;
        var nulTerminated = output.Contains('\0');
        foreach (var rawLine in output.Split(nulTerminated ? '\0' : '\n'))
        {
            var line = nulTerminated ? rawLine : rawLine.TrimEnd('\r');
            if (line.StartsWith("worktree ", StringComparison.Ordinal)) path = line[9..];
            else if (line.StartsWith("branch ", StringComparison.Ordinal)) branch = line[7..];
            else if (line.Length == 0)
            {
                if (path is not null) worktrees.Add(new WorktreeInfo(path, branch));
                path = branch = null;
            }
        }
        if (path is not null) worktrees.Add(new WorktreeInfo(path, branch));
        return worktrees;
    }

    internal static async Task<(IReadOnlyList<WorktreeInfo> Items, IResult? Error)> ListWorktreesAsync(
        string projectPath, CancellationToken token)
    {
        var result = await RunGit(projectPath, ["worktree", "list", "--porcelain", "-z"], token);
        return result.ExitCode == 0
            ? (ParseWorktrees(result.Output).Select(item => item with { Path = Path.GetFullPath(item.Path) }).ToArray(), null)
            : ([], GitError(result));
    }

    internal static async Task<string?> GitRootAsync(string path, CancellationToken token)
    {
        var result = await RunGit(path, ["rev-parse", "--show-toplevel"], token);
        if (result.ExitCode != 0) return null;
        // Remove Git's line terminator without changing significant whitespace in the folder name.
        var root = result.Output.EndsWith('\n') ? result.Output[..^1] : result.Output;
        if (OperatingSystem.IsWindows()) root = root.TrimEnd('\r');
        return Path.GetFullPath(root);
    }

    internal static IReadOnlyList<string> BuildWorktreeArguments(CreateWorktree request, string destination)
    {
        var args = new List<string> { "worktree", "add" };
        if (request.CreateBranch) { args.Add("-b"); args.Add(request.Branch); }
        args.Add(destination);
        if (!request.CreateBranch) args.Add(request.Branch);
        return args;
    }

    private static (string? Path, IResult? Error) ResolveGitProject(string? path)
    {
        var resolved = ResolveDirectory(path, false);
        if (resolved.Error is not null) return resolved;
        if (!IsGitRepository(resolved.Path!)) return (null, Results.BadRequest(new { error = "Project must be a Git repository." }));
        return resolved;
    }

    private static (string? Path, IResult? Error) ResolveDirectory(string? input, bool allowMissing)
    {
        if (string.IsNullOrWhiteSpace(input)) return (null, Results.BadRequest(new { error = "A local directory path is required." }));
        string full;
        try { full = Path.GetFullPath(input); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        { return (null, Results.BadRequest(new { error = "Invalid directory path." })); }
        if (!allowMissing && !Directory.Exists(full)) return (null, Results.NotFound(new { error = "Directory does not exist." }));
        return (full, null);
    }

    internal static bool IsGitRepository(string path)
    {
        try
        {
            var result = RunGit(path, ["rev-parse", "--show-toplevel"], CancellationToken.None).GetAwaiter().GetResult();
            return result.ExitCode == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { return false; }
    }

    private static async Task<GitResult> RunGit(string cwd, IEnumerable<string> args, CancellationToken token, TimeSpan? maxDuration = null)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(maxDuration ?? TimeSpan.FromSeconds(10));
        try
        {
            process.Start();
            var outputTask = ReadBoundedAsync(process.StandardOutput, timeout);
            var errorTask = ReadBoundedAsync(process.StandardError, timeout);
            await process.WaitForExitAsync(timeout.Token);
            return new GitResult(process.ExitCode, await outputTask, await errorTask);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            try { await process.WaitForExitAsync(CancellationToken.None); } catch (InvalidOperationException) { }
            return new GitResult(-1, "", token.IsCancellationRequested ? "Git command cancelled." : "Git command exceeded its time or 64 KiB output limit.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        { return new GitResult(-1, "", ex.Message); }
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, CancellationTokenSource timeout)
    {
        const int maxCharacters = 64 * 1024;
        var buffer = new char[4096];
        var output = new System.Text.StringBuilder();
        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(), timeout.Token);
            if (count == 0) return output.ToString();
            if (output.Length + count > maxCharacters)
            {
                timeout.Cancel();
                throw new OperationCanceledException("Git output limit exceeded.", timeout.Token);
            }
            output.Append(buffer, 0, count);
        }
    }

    private static IResult GitError(GitResult result) =>
        Results.Problem(string.IsNullOrWhiteSpace(result.Error) ? "Git command failed." : result.Error.Trim(), statusCode: StatusCodes.Status400BadRequest);
    private static bool ValidName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name is not ("." or "..") && name.Length <= 100 &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Contains('/') && !name.Contains('\\');
    internal static bool IsWithin(string root, string candidate)
    {
        var trimmedRoot = Path.TrimEndingDirectorySeparator(root);
        var prefix = Path.EndsInDirectorySeparator(trimmedRoot)
            ? trimmedRoot
            : trimmedRoot + Path.DirectorySeparatorChar;
        return candidate.Length > prefix.Length &&
            candidate.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
    private sealed record GitResult(int ExitCode, string Output, string Error);
    internal sealed record WorktreeInfo(string Path, string? Branch);
    internal sealed record CreateProject(string? ParentPath, string Name);
    internal sealed record CreateWorktree(string? ProjectPath, string Name, string Branch, bool CreateBranch = false, string? ParentPath = null);
}
