using System.Text.Json;

namespace Devkit.Remote;

internal sealed class WorkspaceCatalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string _filePath;
    private CatalogState _state;

    internal WorkspaceCatalog(string filePath)
    {
        _filePath = Path.GetFullPath(filePath);
        _state = ReadState();
    }

    internal IReadOnlyList<RegisteredProject> Projects
    {
        get { lock (_gate) return _state.Projects.ToArray(); }
    }

    internal string? WorktreeBase
    {
        get { lock (_gate) return _state.WorktreeBase; }
    }

    internal void SaveWorktreeBase(string? path)
    {
        lock (_gate)
        {
            var previous = _state.WorktreeBase;
            _state.WorktreeBase = path;
            try { Save(); }
            catch
            {
                _state.WorktreeBase = previous;
                throw;
            }
        }
    }

    internal bool RegisterProject(string path)
    {
        lock (_gate)
        {
            if (_state.Projects.Any(project => PathComparer.Equals(project.Path, path))) return false;
            _state.Projects.Add(new RegisteredProject(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), path));
            Save();
            return true;
        }
    }

    internal bool UnregisterProject(string path)
    {
        lock (_gate)
        {
            var removed = _state.Projects.RemoveAll(project => PathComparer.Equals(project.Path, path)) > 0;
            if (!removed) return false;
            Save();
            return true;
        }
    }

    internal bool RenameProject(string path, string name)
    {
        lock (_gate)
        {
            var index = _state.Projects.FindIndex(project => PathComparer.Equals(project.Path, path));
            if (index < 0) return false;
            var project = _state.Projects[index];
            _state.Projects[index] = project with { Name = name };
            try { Save(); }
            catch
            {
                _state.Projects[index] = project;
                throw;
            }
            return true;
        }
    }

    internal WorkspaceLayout GetLayout(string path)
    {
        lock (_gate)
            return _state.Layouts.TryGetValue(path, out var layout) ? layout : WorkspaceLayout.Empty;
    }

    internal void SaveLayout(string path, WorkspaceLayout layout)
    {
        lock (_gate)
        {
            _state.Layouts[path] = layout;
            Save();
        }
    }

    private CatalogState ReadState()
    {
        if (!File.Exists(_filePath)) return new CatalogState();
        try
        {
            var state = JsonSerializer.Deserialize<CatalogState>(File.ReadAllText(_filePath), Json) ?? new CatalogState();
            foreach (var (path, layout) in state.Layouts.ToArray())
                if (layout.ClosedSessionIds is null)
                    state.Layouts[path] = layout with { ClosedSessionIds = [] };
            return state;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"Devkit Remote workspace state is invalid: {_filePath}", error);
        }
    }

    private void Save()
    {
        var directory = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(directory);
        var temporary = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(_state, Json));
            File.Move(temporary, _filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private sealed class CatalogState
    {
        public string? WorktreeBase { get; set; }
        public List<RegisteredProject> Projects { get; set; } = [];
        public Dictionary<string, WorkspaceLayout> Layouts { get; set; } = new(StringComparer.Ordinal);
    }
}

internal sealed record RegisteredProject(string Name, string Path);
internal sealed record WorkspaceWindowReference(
    string Id,
    string Kind,
    string? SessionId,
    string? ShellId,
    string? Title,
    bool ExplicitlyOpened = false,
    string? FilePath = null);
internal sealed record WorkspacePaneLayout(string Id, string[] WindowIds, string? ActiveWindowId);
internal sealed record WorkspaceLayout(
    WorkspaceWindowReference[] Windows,
    WorkspacePaneLayout[] Panes,
    string[] ClosedSessionIds,
    string? SplitDirection,
    double SplitRatio)
{
    internal static WorkspaceLayout Empty => new([], [new WorkspacePaneLayout("pane-1", [], null)], [], null, 0.5);
}
