# Curate Devkit's MCP integrations

**Status:** Accepted for the first release.

## Context

The first use case is working with documents from OpenCode across multiple projects. [OpenCode already supports arbitrary local commands and remote MCP endpoints](https://opencode.ai/docs/mcp-servers). [OfficeIMO exposes document and mail tools](https://officeimo.com/docs/cli/mcp-and-agents/) and accepts explicit folders that its server may read and write.

## Decision

Devkit ships named integrations, starting with OfficeIMO for OpenCode. Devkit manages the package version and supplies the configuration OfficeIMO needs to run. OfficeIMO retains responsibility for its tools and file access.

Offer global and per-project installs. A global setup supports a user's usual workflow across projects. A project setup replaces the global setup, so authorizing a client folder for a project does not also carry the user's usual document folders into that project. This follows OpenCode's precedence for same-name MCP entries.

For project installs, save unresolved local path choices in the clone's shared Git metadata. Rebuild integration-specific files in each worktree. This lets a worktree use its own checkout paths and the user's fixed external folders, while the registered MCP command stays portable.

## Alternatives and consequences

- **Generic MCP installer:** Would cover arbitrary servers immediately, but would duplicate OpenCode's setup interface and leave users to supply server-specific settings such as OfficeIMO's required folder list. Each integration Devkit ships will need its own setup and support.
- **Combine global and project authorization:** Would keep the user's usual folders accessible in a project with its own setup. It would also make the project's accessible folders depend on unrelated global settings. With replacement, users who want a global folder in a project must authorize it in that project too.
- **Copy the resolved folder list:** Would work for fixed external directories, but would keep pointing checkout-relative choices at the original checkout. The shared settings require a restore step in a new worktree and one-time setup for a separate clone.

See the [MCP integration requirements](../requirements/mcp-integrations.md) for the agreed behavior.
