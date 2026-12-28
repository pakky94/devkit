# MCP integrations

## Install a named integration

Devkit offers opt-in, named MCP integrations. Project `devkit init` installs the integration for every selected harness: OpenCode uses its project config, while Claude Code and GitHub Copilot use `.mcp.json`. Standalone global MCP setup remains OpenCode-only. The first Devkit release shipped OfficeIMO. The [Jira MCP requirements](jira-mcp.md) cover the first server maintained and shipped with Devkit. The [code-mode decision](../decisions/code-mode-mcp.md) records the first-spike runtime choice.

Users can install OfficeIMO globally for their OpenCode user or for an individual project. OfficeIMO runs locally on the host running the selected harness.

Devkit previews changes before applying them. It manages a pinned OfficeIMO package version and updates only the entry it owns in each selected harness's configuration. Updates preserve authorized folders and unrelated settings. If a manually configured OfficeIMO entry already exists in the target scope, Devkit reports the conflict and leaves that entry intact.

## Supply OfficeIMO's required folders

Devkit passes the user-selected folders to OfficeIMO through `OFFICEIMO_MCP_ALLOWED_ROOTS`. No folder is authorized implicitly. Machine-specific paths stay out of shared project files. OfficeIMO enforces access to those folders and requires at least one root to start.

A leading `~`, `$HOME`, or `${HOME}` path component resolves to the current user's home directory, including when entered directly in an interactive folder prompt.

When a project has its own OfficeIMO setup, that setup replaces the global setup for the project. Its roots are never combined with or inherited from the global setup. If the project setup has no authorized roots, OfficeIMO is unavailable in that project. A project with no OfficeIMO setup uses the global setup if one is configured with authorized roots.

## Use OfficeIMO's native tools

Agents can use OfficeIMO's native tools, including document inspection, search, fetch, and conversion. Devkit does not add a file permission system, filter tools, or change OfficeIMO's write and overwrite behavior. Claude Code and GitHub Copilot start the server through `devkit mcp serve officeimo`, which reads the checkout's ignored folder list before launching the pinned package.

**Scenario:** Given a global setup with `~/WorkDocs` and a project setup with `~/ClientDocs`, when a selected harness starts OfficeIMO for the project, the server receives only `~/ClientDocs` as its allowed root. OfficeIMO applies its own rules to exports there and rejects requests for files in `~/WorkDocs`.

## Setup and updates

In interactive `devkit init`, OfficeIMO is unchecked for a new installation. Installing requires at least one saved or newly selected folder. When adding the first folder, setup suggests the project checkout. `devkit init [path] --mcp officeimo` requires at least one explicit `--root` in non-interactive use. It accepts multiple roots, resolves relative paths against the target checkout, and applies the same setup and conflict rules as standalone MCP installation.

When a Devkit-managed OfficeIMO registration is present in the checkout, interactive `init` labels it installed and checks it by default. With OfficeIMO highlighted, Right opens the folder panel, which lists the saved choices and lets users add, edit, or delete individual paths. Left returns to the feature list with the current selections and folder edits intact. Enter on the feature list continues setup without opening the folder panel or changing an untouched installation. Folder changes require at least one path and are saved only after confirmation.

Unchecking an installed OfficeIMO entry in interactive `init` previews removal of all project registrations. The CLI equivalent is `devkit remove --mcp officeimo`, with `--dry-run` to preview. Devkit removes only its entries and stops tracking them in that checkout. It preserves unrelated settings, local folder choices, and global registrations. A manually configured or locally edited entry is not removed. Omitting `--mcp` in non-interactive `init` does not remove a registration.

**Scenario:** Given a project with an OpenCode harness selection and an OfficeIMO setup, when the user runs `devkit init . --harness opencode --mcp officeimo --root . --root "$HOME/Downloads/project-docs"`, OfficeIMO receives the checkout and the dedicated downloads folder. A file under that downloads folder is available to the project agent through OfficeIMO; Downloads itself is not added.

`devkit mcp install officeimo --root <folder>` configures the current checkout for OpenCode; `--global` configures the OpenCode user. Repeat `--root` to supply multiple folders, and rerun install to replace the list. Project `devkit mcp update officeimo` uses the project's saved harness selection and errors if none is saved; after a direct project install, initialize a selection with `devkit init . --harness opencode` before updating. Global update remains OpenCode-scoped. Both commands support `--dry-run`. The first release pins `OfficeIMO.Tool@4.0.1`.

## Discover supported settings and read saved values

`devkit mcp describe <name> [--json]` works outside Git and before the integration is installed. It identifies each supported setting, its value type, its CLI flag, and whether it is required or repeatable. It also shows how to configure the integration and how to read saved project settings.

`devkit mcp settings <name> [--json]` reads saved project settings, even after the registration is removed. For OfficeIMO, JSON `paths` preserves checkout-relative and home-relative choices, or is `null` when no saved choices exist. In that case `legacyResolvedPaths` can show the generated folder list separately. For an edit, run `mcp install` from the checkout root with the complete desired list so saved relative choices retain their meaning.

## Restore local files in another worktree

Project MCP installation saves the user's folder choices outside tracked files, in Git metadata shared by linked worktrees of the clone. The generated OfficeIMO folder list stays ignored in each worktree. Relative paths resolve from that worktree's root, including when restore is run from a subdirectory. Absolute paths remain fixed, even if they point inside the original checkout. Home-relative paths resolve from the user's home.

`devkit restore [--dry-run]` rebuilds the current worktree's ignored folder list for a Devkit-managed OfficeIMO registration. It preserves OpenCode configuration and the install manifests. If the clone has no saved choices, restore reports how to supply them and leaves any existing folder list alone. Existing installs require the user to confirm the intended original paths once by rerunning setup; Devkit does not infer them from an old resolved list. Separate clones and global MCP setups do not share these choices.

**Scenario:** Given a clone configured with `.` and `/home/user/Downloads/project-docs`, when the user runs restore in a linked worktree with the managed registration checked out, OfficeIMO receives the linked worktree root and `/home/user/Downloads/project-docs`. The original checkout is not added.

See the [integration decision](../decisions/curate-mcp-integrations.md) for the rationale.

## Compose MCP calls with code-mode

Code-mode is initially an OpenCode capability. During project setup, users configure each Devkit-managed MCP server for direct agent use, code-mode use, both, or neither. The scripted form is `devkit init ... --mcp-mode <officeimo|jira> <direct|codemode|both|none>`; installing a server with `--mcp <name>` defaults it to direct use. Interactive setup offers separate direct and code-mode choices. The first spike supports OfficeIMO and Jira only.

Code-mode discovery and invocation are limited to servers configured for code-mode; direct-only and disabled servers are not visible through code-mode. Scripts can discover compact tool summaries with `tools.list({server, query, limit})`; set `includeSchema: true` to include input schemas. A server-scoped helper such as `tools.officeimo.inspect(args)` invokes its matching tool, with the server prefix removed from the method name when present. `tools.call(server, tool, args)` remains available for exact tool names and compatibility. Scripts are synchronous; top-level `await` is not supported. `console.log(...)` captures ordered, bounded messages that are returned alongside the script result. Scripts cannot connect to arbitrary servers or use filesystem, network, process, or other host APIs directly.

Code-mode does not change the behavior or authorization of an exposed MCP tool. A tool retains its existing read or write behavior and its own permission checks.

When OfficeIMO is configured for code-mode, project setup installs the OfficeIMO skill into OpenCode's project skill directory. It explains how to discover OfficeIMO tools and call them through the direct `codemode_execute` interface. Switching OfficeIMO to direct-only mode or removing the OfficeIMO integration removes the managed skill; `devkit update` refreshes it with the other managed assets.

Devkit registers its gateway with `mcp.servers.codemode.codemode: false` so OpenCode exposes `codemode_execute` directly. The call accepts `{"code": "..."}` and optional `timeoutSeconds` without an outer OpenCode script. Rerunning `devkit init . --harness opencode` updates a previously managed gateway registration if it has no local edits.

The `execute` tool applies a default timeout of 300 seconds. A call may pass `timeoutSeconds` from 1 through 3,600; the server rejects values outside that range and enforces the hard maximum.

**Scenario:** Given OfficeIMO is configured for code-mode and Jira is configured for direct use only, when an agent script discovers available MCP tools, it sees OfficeIMO's tools but not Jira's. If it calls an OfficeIMO write tool, that tool retains its existing write behavior.

**Scenario:** Given OfficeIMO is configured for code-mode, when a script calls `tools.list({server: "officeimo", query: "inspect"})`, it receives compact matching summaries without input schemas. Setting `includeSchema: true` includes them. A call to `tools.officeimo.inspect({path: "..."})` invokes the exact `officeimo_inspect` tool, and `console.log("checked", path)` is returned in order with the result, subject to the log-size limit.

**Scenario:** Given OfficeIMO is configured for code-mode in an OpenCode project, when `devkit init` applies the setup, the project receives the OfficeIMO skill with the managed assets. Switching the integration to direct-only or removing it removes that skill.

The first code-mode runtime spike uses Jint. This is an evaluation choice, not a production security guarantee; the implementation must verify the host API boundary and timeout enforcement. The spike also limits each script to 100 MCP calls, 1,000,000 characters, and 4 MiB JSON inputs/results, and configures Jint with a 64 MiB memory limit and a statement budget.
