# Project knowledge

Start here for Devkit's design, expected behavior, and decisions.

| Topic | What you'll find |
|---|---|
| [Architecture overview](architecture/overview.md) | How the launcher, CLI, managed assets, and project-owned Markdown fit together. |
| [Build and development](requirements/build-and-development.md) | Standalone Devkit builds, the Remote solution, and task commands. |
| [OpenCode agent installation](requirements/agent-installation.md) | Global installs and updates, including whether they can remove or replace a project copy. |
| [MCP integrations](requirements/mcp-integrations.md) | Opt-in harness-aware project setup and OfficeIMO document access. |
| [Jira MCP](requirements/jira-mcp.md) | Bundled, read-only Jira access, checkout approvals, and browser setup. |
| [Remote coding companion](requirements/remote-companion.md) | First-release scope for continuing OpenCode sessions and terminals from a browser. |
| [Project bundles](requirements/project-bundles.md) | How projects opt into a group of assets and how installed files are updated. |
| [Project feature management](requirements/project-feature-management.md) | How scripts discover, inspect, and remove project features. |
| [Harness selection](requirements/harness-selection.md) | Per-project harness selection in init, feature availability, and retained setup after deselection. |
| [Requirement discovery](requirements/requirement-discovery.md) | How `kb-grill` is installed and when interview answers become canonical requirements. |
| [KB link validation](requirements/kb-link-validation.md) | What `devkit kb validate` checks and how it reports broken links. |
| [Markdown tickets](requirements/markdown-tickets.md) | How KB projects break work into tickets, track blockers, and list ready work. |
| [Wayfinding](requirements/kb-wayfinder.md) | How KB projects plan across sessions using a map of decision tickets. |
| [Session handoff](requirements/session-handoff.md) | How to pass a work snapshot to another session. |
| [Future-work backlog](requirements/future-work-backlog.md) | An optional lightweight convention for capturing and triaging future ideas. |
| [Future-work items](backlog.md) | Ideas captured for possible future work. |
| [Keep the KB in the project repository](decisions/keep-kb-in-project-repository.md) | Why project knowledge shares the code's review history and why the KB layout stays flexible. |
| [Curate Devkit's MCP integrations](decisions/curate-mcp-integrations.md) | Why Devkit ships named integrations and gives project configuration precedence. |
| [Evaluate Jint for code-mode MCP](decisions/code-mode-mcp.md) | Why the first code-mode spike uses Jint and what must be evaluated before production use. |
| [Require checkout approval for Jira connections](decisions/approve-jira-connections-per-checkout.md) | Why Jira connections are saved once but approved separately for each checkout. |
| [Remote companion architecture](decisions/remote-companion-architecture.md) | Why the companion stays in Devkit and uses a separate host, browser client, and protocol. |
| [Split the Devkit and Remote solutions](decisions/split-devkit-and-remote-solutions.md) | Why the two solutions share a repository and Go Task orchestrates Remote's .NET and npm workflows. |
| [Remote harness lifecycle](decisions/remote-harness-lifecycle.md) | Why harness services start on demand behind harness-specific providers. |
| [Multi-host remote client](decisions/multi-host-remote-client.md) | Why a local client agent fronts the UI and routes host-scoped operations with relay-ready communication. |
| [Remote worktree destinations](decisions/remote-worktree-destinations.md) | Why new worktrees use one host-wide base with a distinct folder per project. |
| [Test CLI behavior through commands](decisions/test-cli-through-commands.md) | How tests exercise Devkit and when to introduce injectable dependencies. |

For commands and usage, see the [Devkit README](../README.md).
