# Keep new Remote worktrees in host-owned, per-project folders

**Status:** Accepted.

## Context

The original **New worktree** form asks for both a branch name and a worktree folder name. If the operator leaves the parent blank, it creates the worktree inside the registered checkout. This makes the common path harder to predict and puts worktree folders inside the source checkout.

## Decision

Use one configurable worktree base on the Remote host, defaulting to `~/.devkit/worktrees`. Derive the destination from the branch name and a stable, distinct subfolder for the registered project. Preview the full path and offer a one-time destination override. Remote can create the default directory without a Devkit CLI installation.

## Rationale and alternatives

- Keeping worktrees inside each checkout ties their location to a repository folder and leaves new checkout directories inside the source tree. A host-wide base gives the operator one place to look for new worktrees.
- Using a flat shared folder would make common branch names collide across repositories. Per-project subfolders keep those names independent, including for projects with matching repository folder names.
- Per-project base settings would add another persistent setting to manage. The host-wide setting covers the usual case, and the one-time override covers exceptions without changing later defaults.

See [Create a worktree from a branch](../requirements/remote-companion.md#create-a-worktree-from-a-branch) for the agreed behavior.

The [host endpoints](../../remote/src/Devkit.Remote/WorktreeCreation.cs) resolve branch choices and calculate the destination. The host checks that the preview still matches before invoking Git. The [workspace catalog](../../remote/src/Devkit.Remote/WorkspaceCatalog.cs) persists the optional base override alongside the host's other workspace settings.
