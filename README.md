# Devkit

A small toolkit for giving coding agents project knowledge and keeping it current. Knowledge lives in Markdown in the project repository.

Devkit Remote's selected workspace includes a bounded file browser/editor for UTF-8 text files (up to 1 MiB). On Linux and macOS it uses handle-relative no-follow file operations; on Windows it uses native handle-relative NT opens and handle-based atomic rename. Other unsupported platforms return `501`. Binary, invalid-encoding, and oversized files are not editable. See the [remote companion requirements](kb/requirements/remote-companion.md) for limits and atomic-replacement tradeoffs.

## Install and refresh the devkit

Clone this repository. From the clone, with Git and the .NET 10 SDK installed (or a newer SDK plus the .NET 10 runtime), run:

```sh
dotnet publish src/Devkit.Cli/Devkit.csproj
```

For a `devkit` command on your existing .NET global-tools `PATH`, build and install the launcher once from the clone:

```sh
dotnet pack src/Devkit.Launcher/Devkit.Launcher.csproj -o ./bin/packages
dotnet tool install --global Devkit.Launcher --add-source ./bin/packages
```

If you installed the old `Devkit.Cli` global tool, uninstall it first with `dotnet tool uninstall --global Devkit.Cli` to free the `devkit` command.

Create `~/.devkit/launcher.json` (`%USERPROFILE%\.devkit\launcher.json` on Windows) with the absolute path to the clone. Forward slashes work in Windows JSON paths:

```json
{
  "repoPath": "C:/source/devkit"
}
```

The launcher runs the executable in that clone's `bin/devkit` directory without changing the current directory. If you move the clone, edit `repoPath`; you don't need to reinstall the launcher. You can also skip the launcher and invoke the published executable directly.

To refresh the devkit, pull the clone and rerun `dotnet publish src/Devkit.Cli/Devkit.csproj`. If only Markdown changed, no rebuild is needed. The launcher always uses the current build in the clone, and neither step changes projects already initialized with devkit.

## Install OpenCode agents globally

```sh
devkit agents install                    # choose agents interactively
devkit agents install kb-manager --dry-run
devkit agents install kb-manager
devkit update --global --dry-run
devkit update --global
```

Select only the agents you want available across projects. Devkit installs them in `~/.config/opencode/agents/` and records them in `.devkit/agents.json` inside the OpenCode config directory. It also honors `XDG_CONFIG_HOME` and an absolute `OPENCODE_CONFIG_DIR` override. For Paseo, run these commands as the user running the daemon on the host where OpenCode runs. Global commands work outside a Git checkout.

`update --global` reads the local devkit clone and refreshes only the global agents Devkit installed. It reports locally edited or missing files and leaves them alone. If you already installed an agent by hand, move that file aside after reviewing it before asking Devkit to install and manage it.

## Configure OfficeIMO for OpenCode

Devkit can register [OfficeIMO](https://officeimo.com/agents/) as a local MCP server in OpenCode V2. Run these commands on the host running OpenCode, with `dotnet` available to OpenCode. OfficeIMO runs through `dotnet dnx` from a pinned NuGet package, which is downloaded on first launch. It needs a .NET 10 SDK with `dnx --yes` support, or a newer SDK with the .NET 10 runtime.

Project setup can also install OfficeIMO for Claude Code and GitHub Copilot. Those harnesses use the project `.mcp.json` and start OfficeIMO through `devkit mcp serve officeimo`; the `devkit` launcher must be available on their `PATH`. The wrapper reads the ignored, per-checkout folder list and passes only those roots to OfficeIMO.

```sh
# Preview and configure OfficeIMO during project setup
devkit init . --harness opencode --mcp officeimo --root . --dry-run
devkit init . --harness opencode --mcp officeimo --root .

# Configure the OpenCode user, from anywhere
devkit mcp install officeimo --global --root "$HOME/Work Documents"

# Refresh an existing registration to the version pinned by this Devkit build
devkit mcp update officeimo
devkit mcp update officeimo --global --dry-run
```

Project MCP updates use the saved harness selection. If you installed a project MCP directly with `devkit mcp install` before initializing the project harness preference, run `devkit init . --harness opencode` first; updates error rather than assuming a legacy harness.

In interactive `devkit init`, OfficeIMO is checked when already installed. Highlight OfficeIMO and press **Right** to open its folder panel. Choose **Add folder**, or select a saved path to edit or delete it. Press **Left** to return to the feature list and **Enter** there to continue setup. A new install needs at least one folder; when adding the first, the prompt suggests the project checkout.

Uncheck OfficeIMO and confirm the preview to remove its project registration. Devkit keeps your local folder choices for reinstalling. If OfficeIMO is also installed globally, OpenCode can use the global registration in this project again.

You can also install OfficeIMO on its own with `devkit mcp install officeimo --root <folder>`. Repeat `--root` to set the full list of folders; rerunning either setup command with explicit roots replaces that scope's list. With `init`, relative roots are resolved from the target checkout.

You can type a home-relative path such as `$HOME/Downloads/project-docs` or `~/Downloads/project-docs` directly at the folder prompt.

In a checkout with its own setup, each selected harness uses the project registration instead of a global OpenCode registration. OfficeIMO enforces the folder list and exposes its native tools.

### Analyze downloaded documents

For regular downloads, create a folder for the project and add it as another OfficeIMO root. For example, from the checkout:

```sh
mkdir -p "$HOME/Downloads/project-docs"
devkit init . --harness opencode --mcp officeimo --root . --root "$HOME/Downloads/project-docs"
```

Save the document there and give the project agent its path. For a one-off document, you can copy it into a folder OfficeIMO already uses instead. If you choose Downloads itself as a root, OfficeIMO can access other files there too.

Devkit preserves unrelated OpenCode settings and reports a conflict if the target already contains a manual or locally edited OfficeIMO entry. Use `opencode mcp list` or `/mcps` to check the connection.

### Restore local settings in a worktree

Commit the project harness config (`.opencode/opencode.jsonc` for OpenCode or `.mcp.json` for Claude Code/GitHub Copilot), `.devkit/mcp.json`, and `.devkit/officeimo/.gitignore`. Keep `.devkit/officeimo/roots` ignored. Devkit saves your original folder choices under the clone's shared Git directory, outside Git's tracked files. Linked worktrees share those choices; a separate clone needs its own setup.

Run `devkit restore` in the new worktree (or add it to `worktree.setup` in `paseo.json` for trusted worktrees). Use `devkit restore --dry-run` to preview. A relative path such as `.` resolves from the new worktree root; an absolute path stays fixed, and a home-relative path still resolves from your home. Restore regenerates the ignored folder list only. When you change your choices, run restore again in any worktree you want to refresh.

If you set up OfficeIMO before `devkit restore` was available, rerun setup once with your intended roots. Devkit can't recover whether an old absolute path was originally relative. For example:

```sh
devkit mcp install officeimo --root . --root "$HOME/Downloads/project-docs"
```

## Configure Jira for OpenCode

Devkit includes a read-only MCP for self-hosted Jira with PAT authentication. Jira setup currently runs on a Linux desktop with `xdg-open`, `secret-tool`, and an unlocked Secret Service keyring. Run these commands on the machine that runs OpenCode:

```sh
# Register the server for OpenCode, then set up a connection in this checkout.
devkit mcp install jira --global
devkit mcp configure jira --name client-a --url https://jira.example.com/jira
devkit mcp settings jira --json
```

In the browser, review the destination, enter the PAT, select checkout approval, and choose **Test and save**. OpenCode can also open this form through Jira's `open_setup` tool. Enter the PAT only in the browser. To reuse a saved connection, choose its name and approve it from the new checkout. The browser also offers **Remove checkout approval**.

If you change a saved connection's URL or Jira account, save it and then reopen setup to approve it for the checkout. Rotating a PAT for the same URL and Jira account keeps existing approvals.

Approve multiple names to use more than one Jira instance in a checkout. Agents must name the connection for each read when several are approved. Linked worktrees share approvals. You can commit `.devkit/jira-connections.json`, a JSON array such as `["client-a", "client-b"]`, to suggest names during setup. It grants no access. Devkit warns and ignores the file if it is unreadable or malformed.

A global registration still requires local approval for each checkout. To register Jira only in a checkout with untracked OpenCode configuration, run `devkit mcp install jira`. Keep that configuration and `.devkit/jira-mcp.json` out of Git: the command contains this machine's Devkit path. `devkit remove --mcp jira` removes a project registration; use the browser to remove checkout approval as well. The MCP can search with JQL, fetch an issue by key, and read comments under the Jira account's permissions.

During `devkit init`, selecting Claude Code or GitHub Copilot installs Jira in `.mcp.json` using the `devkit mcp serve jira` launcher command. As with the other non-OpenCode project MCP setup, the Devkit launcher must be available on the harness's `PATH`.

## Compose MCP calls with code-mode

For OpenCode projects, `devkit init` can expose a Devkit-managed MCP server directly, through code-mode, through both paths, or neither. Interactive setup has separate direct and code-mode choices for OfficeIMO and Jira. In scripts, use `--mcp-mode <officeimo|jira> <direct|codemode|both|none>`; `--mcp <name>` still installs a server for direct use by default. OfficeIMO also needs its usual explicit `--root` folder:

```sh
devkit init . --harness opencode --mcp jira --mcp-mode jira codemode
devkit init . --harness opencode --mcp officeimo --root . --mcp-mode officeimo both
```

Only OfficeIMO and Jira are supported by this first spike. A code-mode script can discover allowed tools with `tools.list()` and invoke one with `tools.call(server, tool, args)`. For example:

```js
return tools.call("jira", "search_issues", { jql: "project = OPS", limit: 10 });
```

The script cannot connect to arbitrary MCP servers or use direct filesystem, network, process, or CLR APIs. Exposed MCP tools keep their existing permissions and read/write behavior. The `execute` tool defaults to 300 seconds; `timeoutSeconds` can set a timeout from 1 through the enforced 3,600-second maximum. The initial Jint spike also limits each script to 100 MCP calls, 1,000,000 characters, and 4 MiB JSON inputs/results, with a 64 MiB Jint memory limit. The `devkit` launcher must be on OpenCode's `PATH` for its code-mode registration.

Check the connection with `/mcps` in an open OpenCode session for the checkout. On OpenCode 2.6.7, [`mcp list` can report no configured servers before the checkout finishes loading](https://github.com/anomalyco/opencode/issues/54192). Check again using the same running OpenCode instance.

JQL search accepts up to 8,000 characters and sends the query in the URL. Jira or its reverse proxy may reject a shorter query if the encoded URL exceeds its limit. If this happens, shorten or split the query.

## Initialize a project

Run `devkit init` in a project root, or `devkit init ./new-project` to set up a new Git checkout. First choose one or more coding harnesses in the separate harness panel; then select features with Space and continue with Enter. If you select the Markdown KB, choose an existing directory to adopt or a new one to create (default: `kb/`). Review the preview before applying.

Scripts and agents select features explicitly and don't get prompts:

```sh
devkit init . --harness opencode --kb --agent kb-manager --dry-run
devkit init . --harness opencode --kb --agent kb-manager
devkit init . --harness claude --harness copilot --kb --kb-dir "docs/project knowledge"
devkit init . --harness copilot --agent kb-manager
devkit init . --harness opencode --bundle ponytail --dry-run
devkit init . --harness opencode --bundle ponytail
devkit init . --harness claude --harness copilot --kb --mcp officeimo --root .
```

`--harness` accepts `opencode`, `claude`, or `copilot` and may be repeated. The selected set is saved in `.devkit/project.json`. Existing projects keep their saved set when no harness flags are supplied. When changing it from a script, name every currently selected harness with `--harness` to keep it or `--remove-harness` to remove it; otherwise init errors. For example, replace OpenCode with Copilot using `--harness copilot --remove-harness opencode`. Deselected harness setup is retained and reported as potentially unused by init and `devkit doctor`. `devkit features status` reports the saved harness set.

Every selected feature is installed for each selected harness. Skills and agents use harness-compatible project locations; the KB feature also adds the instructions file read by that harness. `--kb` installs the `kb-guide`, `kb-grill`, `kb-to-tickets`, `kb-wayfinder`, and `kb-handoff` skills and creates the KB's `README.md` only if missing. The chosen directory is stored in `.devkit/kb-path`. `--agent kb-manager` installs the project agent for each selected harness. If Devkit already installed the OpenCode agent globally for this user, init skips only the project OpenCode copy and reports why. Omitting features from a scripted `init` leaves them installed. Separate KB repositories are not supported.

After rebuilding the CLI, rerun `devkit init . --kb` to install newly shipped KB skills in an existing project. It reuses the saved harness selection; use `--harness` if the project doesn't have one yet. Preview with `--dry-run`.

### Install a bundle

A bundle is a named group of project assets you install together. Choose it in interactive `init`, or pass `--bundle <name>`. Repeat `--bundle` for different names and combine it with `--kb` or `--agent kb-manager` as needed. On a new project, also pass one or more `--harness` flags. Run `devkit --help` to see the available bundles.

The opt-in **`ponytail`** bundle installs three skills:

| Skill | When to use it |
|---|---|
| [`ponytail`](toolkit/skills/ponytail/SKILL.md) | Find the smallest complete change, starting with what the project or platform already provides. Invoke it explicitly. |
| [`ponytail-review`](toolkit/skills/ponytail-review/SKILL.md) | Review a change and the code it affects. |
| [`ponytail-audit`](toolkit/skills/ponytail-audit/SKILL.md) | Audit a package or repo and get a ranked report. |

Invoke the installed skills using the selected harness's normal skill mechanism. In OpenCode, mention `@ponytail`, `@ponytail-review`, or `@ponytail-audit` in your prompt. The skills are adapted from [Ponytail](https://github.com/DietrichGebert/ponytail/tree/c01848810e995f356b91dfcf5d1d24fa8c5dda67) and installed with its [MIT license](toolkit/skills/ponytail/LICENSE). They don't need the upstream plugin.

Bundle files are tracked individually per harness. `devkit update` refreshes installed files; rerun `devkit init --bundle <name>` to add any new bundle members to the saved harness set. If an unmanaged file blocks installation, review and move it aside before retrying.

Commit `.devkit/` and the installed files with the project. If an earlier devkit installed files without a manifest, review and move the old skill or agent aside and remove only the old devkit block from `AGENTS.md` before running `init` again. The new installer will reuse the existing KB location and won't claim untracked files as its own.

## Manage project features from the CLI

These commands work without an interactive terminal:

```sh
devkit features list --json                  # discover features and their init arguments
devkit features status --json                # see what Devkit tracks in this checkout
devkit doctor                                # check tracked files and configured KB path
devkit mcp describe officeimo --json        # discover settings and the flags that configure them
devkit mcp settings officeimo --json        # read the saved OfficeIMO folder choices
devkit remove --mcp officeimo --dry-run      # preview removal
devkit remove --mcp officeimo
```

Omit `--json` for text output. `features list` and `mcp describe` also work outside a Git checkout. Status is project-scoped: it reports what Devkit tracks, including entries with local edits, rather than auditing files or including global installs.

To change OfficeIMO's folders, read the current `paths` and pass the **complete desired list** using repeated `--root` arguments. Run the install command from the checkout root so any saved relative paths keep the same meaning:

```sh
devkit mcp install officeimo --root . --root "$HOME/Work Documents" --dry-run
devkit mcp install officeimo --root . --root "$HOME/Work Documents"
```

If `paths` is `null`, Devkit has no saved choices for this clone. `legacyResolvedPaths` may show a previously generated list, which cannot tell you whether the original choices were relative.

Select one or more features with `remove --kb`, `--agent kb-manager`, `--bundle <name>`, or `--mcp officeimo`. If a selected managed asset has local edits, Devkit reports the conflict before writing changes. Removing KB guidance keeps the KB pages and configured directory; removing OfficeIMO keeps the saved folder choices. Removal acts on the current checkout and leaves global configuration alone.

## Update a project's installed assets

```sh
devkit update --dry-run
devkit update
```

`update` reads the local devkit clone and refreshes only the assets recorded in the project's `.devkit/project.json`. It leaves modified or deleted managed assets alone and reports them, while still refreshing clean ones. It tracks only its own block in `AGENTS.md`; text around the block is yours. It never pulls Git, opts into new features, or modifies KB pages, including the starter `README.md`.

After rebuilding the CLI, `devkit update` migrates a managed `devkit-kb` or `project-knowledge` skill to `kb-guide` and updates the managed `AGENTS.md` block together. If either managed asset has local changes or is missing, or the new skill path is occupied, the rename is skipped. Use `--dry-run` to preview it.

## Use the KB

Use the KB's `README.md` as a short index to the current architecture, verifiable requirements, and rationale for durable decisions. Add pages and subfolders as needed, and link to existing canonical docs rather than copying them. See [Devkit's own KB](kb/README.md) for an example.

When `devkit init` sets up a new or empty KB directory, it includes optional [architecture](toolkit/templates/kb/_templates/architecture.md), [requirements](toolkit/templates/kb/_templates/requirements.md), and [decision](toolkit/templates/kb/_templates/decision.md) page templates under `_templates/`. Copy a template when you have a topic to document. You can also use these templates with an existing KB; adoption keeps the existing layout.

The [`kb-guide` skill](toolkit/skills/kb-guide/SKILL.md) guides agents to read relevant sources before planning, flag conflicts and gaps, and keep canonical pages current. Ask [`kb-manager`](toolkit/agents/kb-manager.md) to propose KB updates from a spec, meeting note, or completed PR. It cites the evidence and applies only authorized KB edits.

For a new or changing requirement, ask your agent: “Use `kb-grill` to clarify how retries should work.” The skill checks the existing KB and code, asks focused questions in rounds, and writes the agreed rules to the KB after you review and confirm the edits.

For work ready to plan, ask your agent: “Use `kb-to-tickets` to break this plan into tickets.” The agent proposes verifiable slices and writes the approved tickets under `<configured-kb>/tickets/`. KB setup seeds a `tickets/README.md` with an example and usage guidance if the file is missing. Edit status and blocker paths in each file's YAML front matter. `devkit kb tickets ready` lists open tickets whose blockers are done and reports invalid dependencies and cycles. See [Markdown tickets](kb/requirements/markdown-tickets.md) for the file format.

For an effort that needs several sessions of planning, ask for `kb-wayfinder` to map out the decisions first. For example, `devkit kb tickets ready --under wayfinding/report-import` lists the ready tickets in that map while checking blockers in other folders. See [Wayfinding](kb/requirements/kb-wayfinder.md).

To pass work to another session, ask your agent: “Use `kb-handoff` so the next session can finish verifying this ticket.” Give the returned temporary file path to the next session. You can also ask for copyable Markdown. See [Session handoff](kb/requirements/session-handoff.md).

From anywhere inside the project:

```sh
devkit kb path
devkit kb search "retry policy"
devkit kb validate
devkit kb tickets ready
```

Search is case-insensitive, reads Markdown directly, and prints project-relative paths and line numbers. No matches is a successful search with no output.

Validation checks local links from KB Markdown to files and directories in the checkout, including GitHub-style heading anchors in Markdown targets. It skips external URLs without accessing the network. Broken links are reported with their source file and line, and the command exits nonzero if validation fails.

## Remote OpenCode workspace

Devkit Remote is an opt-in browser workspace for an OpenCode service on the same host. The host binds to loopback by default; an optional mutual-TLS listener supports direct clients. A cross-platform local client agent manages multiple enrolled hosts and proxies sessions and terminals to the selected host. See [the remote workspace guide](remote/src/Devkit.Remote/README.md) for setup and security limits.

OpenCode child/subagent sessions remain out of workspace tabs and root session search. Their title and status are visible read-only in the selected parent conversation; direct interaction is rejected.

From the repository root, build the client and start the host:

```sh
npm --prefix remote/src/Devkit.Remote.Web ci
npm --prefix remote/src/Devkit.Remote.Web run build
dotnet run --project remote/src/Devkit.Remote
```

Run the local client agent separately with `dotnet run --project remote/src/Devkit.Remote.Client`. To issue a pairing code from a running host, use `dotnet run --project remote/src/Devkit.Remote -- pair`.

## Build and test

From the repository root, with the .NET SDK:

```sh
dotnet build
dotnet test
```

These commands build and test Devkit without requiring Go Task, Node.js, or npm. Remote has its own .NET solution; `dotnet build remote/Devkit.Remote.slnx` and `dotnet test remote/Devkit.Remote.slnx` do not invoke npm. The CLI tests run Devkit in temporary directories with an isolated OpenCode configuration.

### Go Task workflows

The root `Taskfile.yml` provides convenient workflows for both products. Install the .NET 10 SDK and Go Task to use the Devkit tasks. The Remote build, test, and run tasks also require Node.js with npm; they run `npm ci` themselves when preparing the browser app, so no separate dependency-install step is needed.

```sh
task devkit:build
task devkit:test
task devkit:publish
task devkit:run -- --help

task remote:build
task remote:test
task remote:run
task remote:run:client
```

`remote:run` and `remote:run:client` each build the browser app and start only the selected Remote process. The Remote platform workflow runs the shared build and test tasks on Linux, Windows, and macOS, plus explicit Windows x64 and macOS arm64 host builds.

Use `task devkit:publish` after pulling changes to refresh the published CLI in `bin/devkit`, which is what the optional global launcher runs.

## Repository layout

- `src/Devkit.Cli/`: .NET CLI and interactive setup.
- `src/Devkit.Launcher/`: optional global tool that forwards commands to the local clone.
- `remote/src/Devkit.Remote/`: Devkit Remote host and OpenCode adapter.
- `remote/src/Devkit.Remote.Client/`: cross-platform local client agent and multi-host proxy.
- `remote/src/Devkit.Remote.Web/`: React browser UI shared by host and client agent.
- `tests/Devkit.Cli.Tests/`: xUnit tests for CLI behavior.
- `remote/tests/Devkit.Remote.Tests/`: focused tests for the remote host, OpenCode adapter, and terminal.
- `remote/tests/Devkit.Remote.Client.Tests/`: tests for host enrollment, certificate storage, and remote proxy policy.
- `toolkit/skills/`: reusable Agent Skills.
- `toolkit/agents/`: dedicated agent definitions.
- `toolkit/templates/`: Markdown scaffolded by `devkit init`.
