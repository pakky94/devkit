using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Devkit.Remote;

internal static partial class ProjectEndpoints
{
    private const string LocalRefPrefix = "refs/heads/";
    private const string RemoteRefPrefix = "refs/remotes/";
    private static readonly SemaphoreSlim WorktreeCreationGate = new(1, 1);
    private static readonly StringComparison HostPathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static void MapWorktreeCreation(RouteGroupBuilder api)
    {
        api.MapGet("/worktree-settings", (WorkspaceCatalog catalog) => Results.Ok(GetWorktreeSettings(catalog)));
        api.MapPut("/worktree-settings", SaveWorktreeSettings);
        api.MapGet("/worktrees/options", GetWorktreeOptionsAsync);
        api.MapGet("/worktrees/destination", PreviewWorktreeDestinationAsync);
        api.MapPost("/worktrees/create", CreatePlannedWorktreeAsync);
        api.MapDelete("/worktrees", RemoveWorktreeAsync);
    }

    private static async Task<IResult> RemoveWorktreeAsync(
        string? projectPath, string? worktreePath, bool deleteFolder, WorkspaceCatalog catalog, CancellationToken token)
    {
        var (project, error) = ResolveRegisteredGitProject(projectPath, catalog);
        if (error is not null) return error;
        var target = ResolveAbsolutePath(worktreePath);
        if (target.Error is not null) return target.Error;
        if (string.Equals(target.Path, project, HostPathComparison))
            return Results.BadRequest(new { error = "The registered project workspace cannot be removed as a worktree." });
        var worktrees = await ListWorktreesAsync(project!, token);
        if (worktrees.Error is not null) return worktrees.Error;
        if (!worktrees.Items.Any(item => string.Equals(Path.GetFullPath(item.Path), target.Path, HostPathComparison)))
            return Results.NotFound(new { error = "This path is not a linked worktree of the registered project." });

        if (deleteFolder)
        {
            var result = await RunGit(project!, ["worktree", "remove", "--", target.Path!], token, TimeSpan.FromMinutes(2));
            if (result.ExitCode != 0) return GitError(result);
            RemoveEmptyManagedProjectFolder(project!, target.Path!, catalog);
            return Results.NoContent();
        }

        var marker = Path.Combine(target.Path!, ".git");
        if (!File.Exists(marker))
            return Results.Conflict(new { error = "The worktree metadata is unavailable; the folder was left unchanged." });
        try { File.Delete(marker); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return Results.Problem("Could not detach the worktree folder.", statusCode: StatusCodes.Status400BadRequest); }
        var prune = await RunGit(project!, ["worktree", "prune", "--expire=now"], token);
        return prune.ExitCode == 0 ? Results.NoContent() : GitError(prune);
    }

    private static WorktreeSettings GetWorktreeSettings(WorkspaceCatalog catalog)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
        return new WorktreeSettings(Path.Combine(home, ".devkit", "worktrees"), catalog.WorktreeBase);
    }

    private static IResult SaveWorktreeSettings(WorktreeSettingsRequest request, WorkspaceCatalog catalog)
    {
        string? path = null;
        if (request.BasePath is not null)
        {
            var folder = ResolveAbsolutePath(request.BasePath);
            if (folder.Error is not null) return folder.Error;
            path = folder.Path;
            if (!Directory.Exists(path))
                return Results.NotFound(new { error = "The custom worktree base folder does not exist on this host." });
        }

        try { catalog.SaveWorktreeBase(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Results.Problem("Could not save worktree settings on this host.");
        }
        return Results.Ok(GetWorktreeSettings(catalog));
    }

    private static async Task<IResult> GetWorktreeOptionsAsync(string projectPath, WorkspaceCatalog catalog, CancellationToken token)
    {
        var (path, error) = ResolveRegisteredGitProject(projectPath, catalog);
        if (error is not null) return error;
        var result = await RunGit(path!, [
            "for-each-ref", "--sort=refname", "--format=%(refname)%09%(symref)%09%(HEAD)", LocalRefPrefix, RemoteRefPrefix,
        ], token);
        if (result.ExitCode != 0) return GitError(result);

        var branches = new List<WorktreeBranch>();
        string? currentBranchRef = null;
        foreach (var line in result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length != 3 || fields[1].Length != 0) continue;
            var reference = fields[0];
            var local = reference.StartsWith(LocalRefPrefix, StringComparison.Ordinal);
            var prefix = local ? LocalRefPrefix : RemoteRefPrefix;
            branches.Add(new WorktreeBranch(reference[prefix.Length..], reference, local));
            if (local && fields[2] == "*") currentBranchRef = reference;
        }
        return Results.Ok(new { branches, currentBranchRef });
    }

    private static async Task<IResult> PreviewWorktreeDestinationAsync(
        string projectPath, string branch, string? destination, WorkspaceCatalog catalog, CancellationToken token)
    {
        var (path, error) = ResolveRegisteredGitProject(projectPath, catalog);
        if (error is not null) return error;
        var branchError = await ValidateBranchNameAsync(path!, branch, token);
        if (branchError is not null) return branchError;
        var plan = PlanWorktreeDestination(path!, branch, destination, catalog);
        if (plan.Error is not null) return plan.Error;
        try { return Results.Ok(new { path = plan.Path, occupied = PathIsOccupied(plan.Path!) }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Results.BadRequest(new { error = "Could not check the worktree destination on this host." });
        }
    }

    private static async Task<IResult> CreatePlannedWorktreeAsync(
        PlannedWorktreeRequest request, WorkspaceCatalog catalog, CancellationToken token)
    {
        var (path, error) = ResolveRegisteredGitProject(request.ProjectPath, catalog);
        if (error is not null) return error;
        var branchError = await ValidateBranchNameAsync(path!, request.Branch, token);
        if (branchError is not null) return branchError;
        var branch = request.Branch!;
        var plan = PlanWorktreeDestination(path!, branch, request.Destination, catalog);
        if (plan.Error is not null) return plan.Error;
        if (!string.Equals(plan.Path, request.PreviewPath, HostPathComparison))
            return Results.Conflict(new { error = "The worktree destination changed. Review the updated path before creating it." });

        var reference = request.UseExistingBranch ? LocalRefPrefix + branch : request.StartFrom;
        if (reference is null ||
            !(reference.StartsWith(LocalRefPrefix, StringComparison.Ordinal) || reference.StartsWith(RemoteRefPrefix, StringComparison.Ordinal)))
            return Results.BadRequest(new { error = "Choose a starting branch from this repository." });
        var resolved = await RunGit(path!, ["show-ref", "--verify", "--hash", "--", reference], token);
        if (resolved.ExitCode != 0)
            return Results.BadRequest(new { error = request.UseExistingBranch
                ? "That local branch no longer exists. Reopen this dialog to refresh the branch list."
                : "The starting branch no longer exists. Reopen this dialog to refresh the branch list." });

        string[] args = request.UseExistingBranch
            ? ["worktree", "add", "--no-guess-remote", "--", plan.Path!, branch]
            : ["worktree", "add", "-b", branch, "--", plan.Path!, resolved.Output.Trim()];
        return await AddWorktreeAsync(path!, plan.Path!, branch, args, request.Destination is null, token);
    }

    private static (string? Path, IResult? Error) ResolveRegisteredGitProject(string? input, WorkspaceCatalog catalog)
    {
        var path = ResolveAbsolutePath(input);
        if (path.Error is not null) return path;
        var project = catalog.Projects.FirstOrDefault(project => string.Equals(project.Path, path.Path, HostPathComparison));
        if (project is null)
            return (null, Results.NotFound(new { error = "This project is no longer registered on the host." }));
        return ResolveGitProject(project.Path);
    }

    private static async Task<IResult?> ValidateBranchNameAsync(string project, string? branch, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch.Length > 200 || branch.StartsWith('-') || branch == "HEAD")
            return Results.BadRequest(new { error = "Enter a valid Git branch name." });
        var result = await RunGit(project, ["check-ref-format", LocalRefPrefix + branch], token);
        return result.ExitCode == 0 ? null : Results.BadRequest(new { error = "Enter a valid Git branch name." });
    }

    private static (string? Path, IResult? Error) PlanWorktreeDestination(
        string project, string branch, string? destination, WorkspaceCatalog catalog)
    {
        if (destination is not null)
        {
            var full = ResolveAbsolutePath(destination);
            if (full.Error is not null) return full;
            var leaf = Path.GetFileName(full.Path);
            if (string.IsNullOrEmpty(leaf))
                return (null, Results.BadRequest(new { error = "Enter the full destination path, including the new folder name." }));
            if (!Directory.Exists(Path.GetDirectoryName(full.Path)))
                return (null, Results.NotFound(new { error = "The destination’s parent folder does not exist on this host." }));
            return full;
        }

        var settings = GetWorktreeSettings(catalog);
        if (settings.BasePath is not null && !Directory.Exists(settings.BasePath))
            return (null, Results.NotFound(new { error = "The custom worktree base no longer exists. Check Worktree settings or enter a destination override." }));
        var root = settings.BasePath ?? settings.DefaultBasePath;
        if (!Path.IsPathFullyQualified(root))
            return (null, Results.BadRequest(new { error = "The host home folder is unavailable. Set a custom base in Worktree settings." }));
        return (Path.Combine(root, ManagedProjectFolderName(project), WorktreeFolderName(branch, "worktree")), null);
    }

    private static string ManagedProjectFolderName(string project)
    {
        var projectPath = Path.TrimEndingDirectorySeparator(project);
        var identity = OperatingSystem.IsWindows() ? projectPath.ToUpperInvariant() : projectPath;
        var suffix = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16];
        return $"{WorktreeFolderName(Path.GetFileName(projectPath), "project")}-{suffix}";
    }

    private static void RemoveEmptyManagedProjectFolder(string project, string worktreePath, WorkspaceCatalog catalog)
    {
        try
        {
            var settings = GetWorktreeSettings(catalog);
            var expectedParent = Path.GetFullPath(Path.Combine(
                settings.BasePath ?? settings.DefaultBasePath, ManagedProjectFolderName(project)));
            var actualParent = Path.GetFullPath(Path.GetDirectoryName(worktreePath)!);
            if (!string.Equals(expectedParent, actualParent, HostPathComparison) || !Directory.Exists(actualParent))
                return;
            if (!Directory.EnumerateFileSystemEntries(actualParent).Any())
                Directory.Delete(actualParent);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Worktree removal already succeeded; parent cleanup is best-effort.
        }
    }

    private static string WorktreeFolderName(string value, string fallback)
    {
        var name = Regex.Replace(value, @"[^\p{L}\p{Nd}_.-]+", "-");
        // Keep the derived component well below Git's and the filesystem's byte limits.
        if (name.Length > 60) name = name[..60];
        name = name.Trim('.', '-');
        if (name.Length == 0) name = fallback;
        if (Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            name = $"_{name}";
        return name;
    }

    private static (string? Path, IResult? Error) ResolveAbsolutePath(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || !Path.IsPathFullyQualified(input))
            return (null, Results.BadRequest(new { error = "Enter an absolute path on this host." }));
        var result = ResolveDirectory(input, allowMissing: true);
        return result.Error is not null ? result : (Path.TrimEndingDirectorySeparator(result.Path!), null);
    }

    private static bool PathIsOccupied(string path)
    {
        // Unlike Directory.Exists/File.Exists, this also detects dangling symbolic links.
        try { _ = File.GetAttributes(path); return true; }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    private static async Task<IResult> AddWorktreeAsync(
        string project, string destination, string branch, IReadOnlyList<string> args, bool createParent, CancellationToken token)
    {
        await WorktreeCreationGate.WaitAsync(token);
        try
        {
            try
            {
                if (PathIsOccupied(destination))
                    return Results.Conflict(new { error = "The worktree destination already exists. Choose a different destination." });
                var parent = Path.GetDirectoryName(destination)!;
                if (createParent) Directory.CreateDirectory(parent);
                else if (!Directory.Exists(parent))
                    return Results.NotFound(new { error = "The destination’s parent folder no longer exists on this host." });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return Results.BadRequest(new { error = "Could not prepare the worktree destination on this host." });
            }

            var result = await RunGit(project, args, token, TimeSpan.FromMinutes(2));
            if (result.ExitCode != 0) return GitError(result);
            var workspace = await GitRootAsync(destination, token) ?? destination;
            return Results.Created($"/remote/v1/worktrees?projectPath={Uri.EscapeDataString(project)}", new { path = workspace, branch });
        }
        finally { WorktreeCreationGate.Release(); }
    }

    private sealed record WorktreeSettings(string DefaultBasePath, string? BasePath);
    private sealed record WorktreeSettingsRequest(string? BasePath);
    private sealed record WorktreeBranch(string Name, string Ref, bool Local);
    private sealed record PlannedWorktreeRequest(
        string? ProjectPath, string? Branch, string? StartFrom, bool UseExistingBranch, string? Destination, string? PreviewPath);
}
