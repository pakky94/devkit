using System.Text.Json;

namespace Devkit.Remote;

internal static class WorkspaceEndpoints
{
    internal static void MapWorkspaceEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/remote/v1").AddEndpointFilter(async (context, next) =>
        {
            if (!BrowserOrigin.IsSameOriginMutation(context.HttpContext.Request))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            return await next(context);
        });

        api.MapGet("/registered-projects", GetProjectsAsync);
        api.MapGet("/workspace-sessions", SearchWorkspaceSessionsAsync);
        api.MapPost("/workspace-sessions", (CreateWorkspaceSessionRequest request, WorkspaceCatalog catalog,
            OpenCodeAdapter adapter, CancellationToken token) =>
            CreateWorkspaceSessionAsync(request.WorkspacePath, null, catalog, adapter, token));
        api.MapPost("/workspace-draft-session", CreateDraftSessionAsync);
        api.MapGet("/workspace-composer-options", ReadComposerOptionsAsync);
        api.MapGet("/workspace-composer-suggestions", ReadComposerSuggestionsAsync);
        api.MapPost("/registered-projects", RegisterProjectAsync);
        api.MapPatch("/registered-projects", RenameProject);
        api.MapDelete("/registered-projects", UnregisterProject);
        api.MapGet("/workspace-layout", GetLayoutAsync);
        api.MapPut("/workspace-layout", SaveLayoutAsync);
        WorkspaceDiffEndpoints.Map(api);
        WorkspaceFilesEndpoints.Map(api);
    }

    private static Task<IResult> CreateDraftSessionAsync(
        CreateDraftSessionRequest request, WorkspaceCatalog catalog, OpenCodeAdapter adapter, CancellationToken token)
    {
        if (request.SessionId is not { } id ||
            !id.StartsWith("ses_draft", StringComparison.Ordinal) || !Guid.TryParseExact(id["ses_draft".Length..], "N", out _))
            return Task.FromResult(Results.BadRequest(new { error = "Invalid draft session ID." }));
        return CreateWorkspaceSessionAsync(request.WorkspacePath, id, catalog, adapter, token);
    }

    private static async Task<IResult> CreateWorkspaceSessionAsync(
        string? workspacePath,
        string? sessionId,
        WorkspaceCatalog catalog,
        OpenCodeAdapter adapter,
        CancellationToken token)
    {
        var path = await ResolveWorkspacePathAsync(workspacePath, catalog, token);
        if (path.Error is not null) return path.Error;
        try
        {
            var session = await adapter.CreateWorkspaceSessionAsync(path.Path!, token, sessionId);
            return Results.Created($"/remote/v1/sessions/{Uri.EscapeDataString(session.Id)}", session);
        }
        catch (HttpRequestException)
        {
            return Results.Problem("Could not create an OpenCode session for this workspace.", statusCode: StatusCodes.Status502BadGateway);
        }
        catch (JsonException)
        {
            return Results.Problem("OpenCode returned invalid created-session data.", statusCode: StatusCodes.Status502BadGateway);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return Results.Problem("OpenCode did not respond before session creation timed out.", statusCode: StatusCodes.Status504GatewayTimeout);
        }
    }

    private static async Task<IResult> ReadComposerOptionsAsync(
        string? workspacePath, WorkspaceCatalog catalog, OpenCodeAdapter adapter, CancellationToken token)
    {
        var path = await ResolveWorkspacePathAsync(workspacePath, catalog, token);
        if (path.Error is not null) return path.Error;
        try
        {
            var options = await adapter.ReadComposerOptionsForDirectoryAsync(path.Path!, token);
            return Results.Ok(options with { CompletionRules = adapter.CompletionRules });
        }
        catch (HttpRequestException)
        {
            return Results.Problem("Could not load models and agents from OpenCode.", statusCode: StatusCodes.Status502BadGateway);
        }
        catch (JsonException)
        {
            return Results.Problem("OpenCode returned invalid model or agent data.", statusCode: StatusCodes.Status502BadGateway);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return Results.Problem("OpenCode did not respond before composer options timed out.", statusCode: StatusCodes.Status504GatewayTimeout);
        }
    }

    private static async Task<IResult> ReadComposerSuggestionsAsync(
        string? workspacePath, string trigger, WorkspaceCatalog catalog, ISessionComposerProvider provider, CancellationToken token)
    {
        if (!provider.CompletionRules.Any(rule => rule.Trigger == trigger))
            return Results.BadRequest(new { error = "Invalid completion trigger." });
        var path = await ResolveWorkspacePathAsync(workspacePath, catalog, token);
        if (path.Error is not null) return path.Error;
        var suggestions = await provider.ReadSuggestionsAsync(path.Path!, trigger, token);
        return suggestions is null
            ? Results.Problem("Suggestions are unavailable for this workspace.", statusCode: StatusCodes.Status503ServiceUnavailable)
            : Results.Ok(suggestions);
    }

    private static async Task<IResult> GetProjectsAsync(WorkspaceCatalog catalog, CancellationToken token)
    {
        var projects = new List<ProjectTreeItem>();
        foreach (var project in catalog.Projects)
        {
            if (!Directory.Exists(project.Path)) continue;
            if (!ProjectEndpoints.IsGitRepository(project.Path))
            {
                projects.Add(new ProjectTreeItem(project.Name, project.Path, false,
                    [new WorkspaceTreeItem(project.Path, project.Name, null, true)]));
                continue;
            }

            var worktrees = await ProjectEndpoints.ListWorktreesAsync(project.Path, token);
            if (worktrees.Error is not null) return worktrees.Error;
            var paths = worktrees.Items
                .Where(worktree => Directory.Exists(worktree.Path))
                .Select(worktree => new WorkspaceTreeItem(
                    worktree.Path,
                    worktree.Path == project.Path ? project.Name : Path.GetFileName(worktree.Path),
                    worktree.Branch?.StartsWith("refs/heads/", StringComparison.Ordinal) == true
                        ? worktree.Branch["refs/heads/".Length..]
                        : worktree.Branch,
                    worktree.Path == project.Path))
                .OrderByDescending(workspace => workspace.IsMain)
                .ThenBy(workspace => workspace.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            projects.Add(new ProjectTreeItem(project.Name, project.Path, true, paths));
        }

        return Results.Ok(projects.OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase));
    }

    private static async Task<IResult> RegisterProjectAsync(RegisterProjectRequest request, WorkspaceCatalog catalog, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(request.Path))
            return Results.BadRequest(new { error = "A project directory path is required." });

        string path;
        try { path = Path.GetFullPath(request.Path); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        { return Results.BadRequest(new { error = "Invalid project directory path." }); }

        if (!Directory.Exists(path))
            return Results.NotFound(new { error = "Project directory does not exist." });
        path = await ProjectEndpoints.GitRootAsync(path, token) ?? path;
        if (!catalog.RegisterProject(path))
            return Results.Conflict(new { error = "This project is already registered." });
        return Results.Created("/remote/v1/registered-projects", new RegisteredProject(Path.GetFileName(path), path));
    }

    private static IResult RenameProject(RenameProjectRequest request, WorkspaceCatalog catalog)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 120 || name.Any(char.IsControl))
            return Results.BadRequest(new { error = "Enter a project name of 1–120 characters without control characters." });
        return UpdateRegisteredProject(request.Path, path => catalog.RenameProject(path, name));
    }

    private static IResult UnregisterProject(string? path, WorkspaceCatalog catalog) =>
        UpdateRegisteredProject(path, catalog.UnregisterProject);

    private static IResult UpdateRegisteredProject(string? path, Func<string, bool> update)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Results.BadRequest(new { error = "A registered project path is required." });
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        { return Results.BadRequest(new { error = "Invalid project directory path." }); }
        return update(full) ? Results.NoContent() : Results.NotFound(new { error = "Project is no longer registered." });
    }

    private static async Task<IResult> SearchWorkspaceSessionsAsync(
        string? workspacePath,
        string? search,
        string? cursor,
        WorkspaceCatalog catalog,
        OpenCodeAdapter adapter,
        CancellationToken token)
    {
        var path = await ResolveWorkspacePathAsync(workspacePath, catalog, token);
        if (path.Error is not null) return path.Error;
        if (search?.Length > 200 || cursor?.Length > 8192)
            return Results.BadRequest(new { error = "Session search text or cursor is too long." });
        try
        {
            return Results.Ok(await adapter.ReadWorkspaceSessionsAsync(
                path.Path!,
                search?.Trim(),
                cursor,
                token));
        }
        catch (HttpRequestException)
        {
            return Results.Problem("Could not search OpenCode sessions for this workspace.", statusCode: StatusCodes.Status502BadGateway);
        }
        catch (JsonException)
        {
            return Results.Problem("OpenCode returned invalid workspace session data.", statusCode: StatusCodes.Status502BadGateway);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return Results.Problem("OpenCode did not respond before workspace session search timed out.", statusCode: StatusCodes.Status504GatewayTimeout);
        }
    }

    private static async Task<IResult> GetLayoutAsync(string? workspacePath, WorkspaceCatalog catalog, CancellationToken token)
    {
        var path = await ResolveWorkspacePathAsync(workspacePath, catalog, token);
        if (path.Error is not null) return path.Error;
        var layout = catalog.GetLayout(path.Path!);
        return Results.Ok(new
        {
            layout.Windows, layout.Panes, layout.ClosedSessionIds, layout.SplitDirection, layout.SplitRatio,
            supportsFileTabs = true
        });
    }

    private static async Task<IResult> SaveLayoutAsync(WorkspaceLayoutRequest request, WorkspaceCatalog catalog, CancellationToken token)
    {
        var path = await ResolveWorkspacePathAsync(request.WorkspacePath, catalog, token);
        if (path.Error is not null) return path.Error;
        if (!ValidLayout(request))
            return Results.BadRequest(new { error = "Workspace layout is invalid." });

        catalog.SaveLayout(path.Path!, new WorkspaceLayout(
            request.Windows!, request.Panes!, request.ClosedSessionIds!, request.SplitDirection, request.SplitRatio));
        return Results.NoContent();
    }

    private static async Task<(string? Path, IResult? Error)> ResolveWorkspacePathAsync(
        string? input, WorkspaceCatalog catalog, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(input))
            return (null, Results.BadRequest(new { error = "A workspace directory path is required." }));
        string path;
        try { path = Path.GetFullPath(input); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        { return (null, Results.BadRequest(new { error = "Invalid workspace directory path." })); }
        if (!Directory.Exists(path))
            return (null, Results.NotFound(new { error = "Workspace directory does not exist." }));

        foreach (var project in catalog.Projects)
        {
            if (string.Equals(project.Path, path, StringComparison.Ordinal)) return (path, null);
            if (!ProjectEndpoints.IsGitRepository(project.Path)) continue;
            var worktrees = await ProjectEndpoints.ListWorktreesAsync(project.Path, token);
            if (worktrees.Items.Any(worktree => string.Equals(worktree.Path, path, StringComparison.Ordinal)))
                return (path, null);
        }

        return (null, Results.NotFound(new { error = "Workspace is not part of a registered project." }));
    }

    private static bool ValidLayout(WorkspaceLayoutRequest request)
    {
        if (request.Windows is null || request.Panes is null || request.ClosedSessionIds is null ||
            request.Windows.Length > 64 || request.Panes.Length is < 1 or > 2 ||
            request.ClosedSessionIds.Length > 200 ||
            request.ClosedSessionIds.Any(id => string.IsNullOrWhiteSpace(id) || id.Length > 128) ||
            request.ClosedSessionIds.Distinct(StringComparer.Ordinal).Count() != request.ClosedSessionIds.Length ||
            request.SplitDirection is not (null or "horizontal" or "vertical") ||
            !double.IsFinite(request.SplitRatio) || request.SplitRatio is < 0.1 or > 0.9 ||
            (request.SplitDirection is null) != (request.Panes.Length == 1))
            return false;

        if (request.Windows.Any(window =>
                string.IsNullOrWhiteSpace(window.Id) || window.Id.Length > 180 ||
                window.Kind is not ("session" or "terminal" or "files" or "changes") ||
                window.Kind == "session" && string.IsNullOrWhiteSpace(window.SessionId) ||
                window.Kind != "session" && window.SessionId is not null ||
                window.Kind is ("files" or "changes") && (window.ShellId is not null ||
                    (window.FilePath is null ? window.Id != window.Kind : window.Id == window.Kind)) ||
                window.FilePath is not null && (window.Kind is not ("files" or "changes") ||
                    window.FilePath.Length is 0 or > 8192 || window.FilePath.Contains('\0')) ||
                window.ShellId?.Length > 128 ||
                window.Title?.Length > 300) ||
            request.Windows.Select(window => window.Id).Distinct(StringComparer.Ordinal).Count() != request.Windows.Length)
            return false;

        var windowIds = request.Windows.Select(window => window.Id).ToHashSet(StringComparer.Ordinal);
        var assigned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pane in request.Panes)
        {
            if (string.IsNullOrWhiteSpace(pane.Id) || pane.Id.Length > 64 || pane.WindowIds is null ||
                pane.WindowIds.Any(id => !windowIds.Contains(id) || !assigned.Add(id)) ||
                pane.ActiveWindowId is not null && !pane.WindowIds.Contains(pane.ActiveWindowId))
                return false;
        }

        return assigned.Count == windowIds.Count;
    }

    private sealed record ProjectTreeItem(string Name, string Path, bool IsGit, WorkspaceTreeItem[] Workspaces);
    private sealed record WorkspaceTreeItem(string Path, string Name, string? Branch, bool IsMain);
    internal sealed record RegisterProjectRequest(string? Path);
    internal sealed record RenameProjectRequest(string? Path, string? Name);
    internal sealed record CreateWorkspaceSessionRequest(string? WorkspacePath);
    internal sealed record CreateDraftSessionRequest(string? WorkspacePath, string? SessionId);
    internal sealed record WorkspaceLayoutRequest(
        string? WorkspacePath,
        WorkspaceWindowReference[]? Windows,
        WorkspacePaneLayout[]? Panes,
        string[]? ClosedSessionIds,
        string? SplitDirection,
        double SplitRatio);
}
