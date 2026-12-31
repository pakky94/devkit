using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class WorkspaceCatalogTests
{
    [Fact]
    public void RenamingAProjectPreservesItsPathAndLayoutAcrossCatalogRestart()
    {
        var root = Path.Combine(Path.GetTempPath(), "devkit-remote-catalog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var projectPath = Path.Combine(root, "sample");
        Directory.CreateDirectory(projectPath);
        var statePath = Path.Combine(root, "state", "workspace-state.json");
        try
        {
            var catalog = new WorkspaceCatalog(statePath);
            Assert.True(catalog.RegisterProject(projectPath));
            Assert.False(catalog.RegisterProject(projectPath));
            var layout = new WorkspaceLayout(
                [
                    new WorkspaceWindowReference("session:ses123", "session", "ses123", null, "Agent"),
                    new WorkspaceWindowReference("files:example", "files", null, null, "sample.txt", FilePath: "docs/sample.txt"),
                    new WorkspaceWindowReference("changes:example", "changes", null, null, "sample.txt", FilePath: "docs/sample.txt")
                ],
                [new WorkspacePaneLayout("pane-1", ["session:ses123", "files:example", "changes:example"], "changes:example")],
                [],
                null,
                0.5);
            catalog.SaveLayout(projectPath, layout);
            Assert.True(catalog.RenameProject(projectPath, "Display name"));

            var reopened = new WorkspaceCatalog(statePath);

            Assert.Equal(new RegisteredProject("Display name", projectPath), Assert.Single(reopened.Projects));
            var restored = reopened.GetLayout(projectPath);
            Assert.Equal(layout.SplitDirection, restored.SplitDirection);
            Assert.Equal(layout.SplitRatio, restored.SplitRatio);
            Assert.Equal(layout.Windows, restored.Windows);
            Assert.Equal(layout.Panes[0].Id, restored.Panes[0].Id);
            Assert.Equal(layout.Panes[0].WindowIds, restored.Panes[0].WindowIds);
            Assert.True(reopened.UnregisterProject(projectPath));
            Assert.True(Directory.Exists(projectPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void WorktreeBaseCanBeSetAndClearedAcrossCatalogRestarts()
    {
        var root = Directory.CreateTempSubdirectory("devkit-worktree-settings-");
        var statePath = Path.Combine(root.FullName, "workspace-state.json");
        var customBase = Path.Combine(root.FullName, "custom-base");
        try
        {
            var catalog = new WorkspaceCatalog(statePath);
            Assert.Null(catalog.WorktreeBase);

            catalog.SaveWorktreeBase(customBase);
            var reopened = new WorkspaceCatalog(statePath);
            Assert.Equal(customBase, reopened.WorktreeBase);

            reopened.SaveWorktreeBase(null);
            Assert.Null(new WorkspaceCatalog(statePath).WorktreeBase);
        }
        finally { root.Delete(recursive: true); }
    }
}
