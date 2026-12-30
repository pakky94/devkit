using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class RemoteProjectEndpointTests
{
    [Fact]
    public void IsWithinAcceptsDirectChildOfPosixFilesystemRoot()
    {
        Assert.True(ProjectEndpoints.IsWithin("/", "/project"));
        Assert.False(ProjectEndpoints.IsWithin("/", "/"));
    }

    [Fact]
    public void IsWithinAcceptsDirectChildOfWindowsDriveRoot()
    {
        if (!OperatingSystem.IsWindows()) return;

        Assert.True(ProjectEndpoints.IsWithin(@"C:\", @"C:\project"));
        Assert.False(ProjectEndpoints.IsWithin(@"C:\", @"C:\"));
    }

    [Fact]
    public void ParseWorktreesReturnsEveryPorcelainRecord()
    {
        const string output = """
            worktree /projects/main
            HEAD abcdef
            branch refs/heads/main

            worktree /projects/feature
            HEAD 123456
            branch refs/heads/feature

            worktree /projects/detached
            HEAD 999999
            detached

            """;

        var worktrees = ProjectEndpoints.ParseWorktrees(output);

        Assert.Collection(worktrees,
            main => { Assert.Equal("/projects/main", main.Path); Assert.Equal("refs/heads/main", main.Branch); },
            feature => { Assert.Equal("/projects/feature", feature.Path); Assert.Equal("refs/heads/feature", feature.Branch); },
            detached => { Assert.Equal("/projects/detached", detached.Path); Assert.Null(detached.Branch); });
    }

    [Fact]
    public void NullTerminatedWorktreePathsPreserveWhitespace()
    {
        const string worktreePath = "/projects/worktree\n with spaces ";
        var output = $"worktree {worktreePath}\0HEAD abcdef\0branch refs/heads/feature\0\0";

        var worktree = Assert.Single(ProjectEndpoints.ParseWorktrees(output));

        Assert.Equal(worktreePath, worktree.Path);
        Assert.Equal("refs/heads/feature", worktree.Branch);
    }

    [Fact]
    public void CreatingBranchStartsFromRepositoryHeadInsteadOfResolvingNewBranch()
    {
        var args = ProjectEndpoints.BuildWorktreeArguments(
            new ProjectEndpoints.CreateWorktree("/repo", "feature-dir", "feature", CreateBranch: true),
            "/repo/feature-dir");

        Assert.Equal(["worktree", "add", "-b", "feature", "/repo/feature-dir"], args);
    }

    [Fact]
    public void ExistingBranchIsPassedAsWorktreeStartPoint()
    {
        var args = ProjectEndpoints.BuildWorktreeArguments(
            new ProjectEndpoints.CreateWorktree("/repo", "feature-dir", "feature", CreateBranch: false),
            "/repo/feature-dir");

        Assert.Equal(["worktree", "add", "/repo/feature-dir", "feature"], args);
    }
}
