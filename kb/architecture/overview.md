# Devkit architecture

Devkit separates the toolkit clone, installed agent guidance, and project-owned knowledge.

## Components and boundaries

- The optional [.NET launcher](../../src/Devkit.Launcher/Program.cs) forwards arguments to the published CLI in the configured toolkit clone and preserves the caller's working directory.
- The [CLI](../../src/Devkit.Cli/Program.cs) resolves the project checkout for project commands. `kb path` resolves the configured location; `kb search` does a case-insensitive literal search of Markdown and returns project-relative paths and line numbers. There is no separate search index to refresh.
- [KB link validation](../../src/Devkit.Cli/KbLinkValidation.cs) uses the same KB file discovery as search. It parses Markdown with Markdig for link locations and GitHub-style heading IDs, and resolves local targets against the checkout on each run. See the [link validation requirements](../requirements/kb-link-validation.md).
- [Project setup](../../src/Devkit.Cli/ProjectSetup.cs) reads shipped Markdown from `toolkit/`, records the KB directory in `.devkit/kb-path`, and tracks installed guidance and the saved OpenCode/Claude Code/GitHub Copilot selection in `.devkit/project.json`. [Harness adapters](../../src/Devkit.Cli/HarnessSupport.cs) map feature assets to each harness's project conventions. [Global agent setup](../../src/Devkit.Cli/GlobalAgents.cs) remains OpenCode-user-scoped with its own manifest. [Managed updates](../../src/Devkit.Cli/ManagedAssets.cs) use the manifest to identify locally edited or missing assets and leave them alone.
- [Project bundles](../requirements/project-bundles.md) map a name to a group of toolkit source files and destination paths. Bundle installation uses the same planning and write path as other project assets. The manifest tracks each file, so an update can preserve a locally edited member while refreshing the others.
- [Project feature commands](../../src/Devkit.Cli/ProjectManagement.cs) use the setup asset definitions for discovery and the project manifests for status. Removal verifies selected assets before applying a single plan; it shares the OfficeIMO removal planner with interactive `init`.
- [`devkit doctor`](../../src/Devkit.Cli/Doctor.cs) performs read-only checks of project manifests, their tracked assets, and the configured KB directory. It reports problems without repairing files.
- [MCP setup](../../src/Devkit.Cli/McpIntegrations.cs) registers OfficeIMO or the [bundled Jira command](../../src/Devkit.Cli/Jira/JiraRegistration.cs) in OpenCode project configuration or a project `.mcp.json` for Claude Code and GitHub Copilot. Global registrations remain OpenCode-only. Separate MCP manifests track each harness registration, and [JSONC edits](../../src/Devkit.Cli/OpenCodeJson.cs) preserve surrounding settings. The OfficeIMO wrapper reads ignored per-checkout folder choices before starting its package server.
- [OfficeIMO local settings](../../src/Devkit.Cli/McpLocalSettings.cs) store unresolved paths under `devkit/mcp/` in Git's shared directory. `devkit restore` verifies the worktree's managed registration and uses those choices to rebuild the Git-ignored `.devkit/officeimo/roots`. OpenCode reads that file through substitution and starts the process; OfficeIMO handles its tools and file access.
- The [Jira MCP](../../src/Devkit.Cli/Jira/JiraMcp.cs) is a stdio mode of the published CLI. [Jira settings](../../src/Devkit.Cli/Jira/JiraSettings.cs) store connection metadata and approvals under the user's home directory and identify a clone with a marker in Git's shared directory. The [loopback browser form](../../src/Devkit.Cli/Jira/JiraSetupPage.cs) accepts PATs and stores them in Linux Secret Service through `secret-tool`. [Jira reads](../../src/Devkit.Cli/Jira/JiraApi.cs) use the chosen connection's HTTPS Data Center REST API.

## CLI verification

The [root solution](../../Devkit.slnx) includes both executables and the [CLI tests](../../tests/Devkit.Cli.Tests/). The tests stage the built CLI and toolkit in the same relative layout as a published checkout and invoke it in temporary directories. See [the CLI testing decision](../decisions/test-cli-through-commands.md) and [build and test commands](../../README.md#build-and-test).

## Project knowledge

The KB is project-owned Markdown. Setup can create a landing page and, for a new or empty KB, copy optional page templates. Those files are outside the managed update boundary. The CLI keeps the configured KB directory [inside the project checkout](../../src/Devkit.Cli/ProjectFiles.cs); see the [storage and layout decision](../decisions/keep-kb-in-project-repository.md) for the rationale.

The [`kb-guide` skill](../../toolkit/skills/kb-guide/SKILL.md) covers the two points in an ordinary change where agents use the KB: consulting it before planning and updating canonical pages afterward. The [`kb-grill` skill](../../toolkit/skills/kb-grill/SKILL.md) helps users clarify a requirement through a KB-grounded interview, then applies confirmed edits to canonical pages. The separate `kb-manager` agent handles initialization and proposal-first curation from supplied sources.
