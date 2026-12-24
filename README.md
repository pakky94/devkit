# Devkit

A small toolkit for giving coding agents project knowledge and keeping it current. Knowledge lives in Markdown in the project repository.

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

## Initialize a project

Run `devkit init` in a project root, or `devkit init ./new-project` to set up a new Git checkout. Select features with Space and continue with Enter. If you select the Markdown KB, choose an existing directory to adopt or a new one to create (default: `kb/`). Review the preview before applying.

Scripts and agents select features explicitly and don't get prompts:

```sh
devkit init . --kb --opencode --dry-run
devkit init . --kb --opencode
devkit init . --kb --kb-dir "docs/project knowledge"
devkit init . --opencode
devkit init . --bundle ponytail --dry-run
devkit init . --bundle ponytail
```

`--kb` adds a managed `AGENTS.md` block, installs the `kb-guide` and `kb-grill` skills, and creates the KB's `README.md` only if missing. The chosen directory is stored in `.devkit/kb-path`. `--opencode` installs just the `kb-manager` agent, which can later help set up the KB. If Devkit already installed the agent globally for this user, `init` skips creating a project copy and reports why. Existing project copies stay in place and continue to be managed by `devkit update` if they were already tracked. Select the agent in a fresh OpenCode session and ask it to initialize or maintain the project KB. Re-running `init` can add features, not remove them. Separate KB repositories are not supported.

After rebuilding the CLI, run `devkit init . --kb` to add `kb-grill` to an existing KB installation. Preview with `--dry-run`.

### Install a bundle

A bundle is a named group of project assets you install together. Choose it in interactive `init`, or pass `--bundle <name>`. Repeat `--bundle` for different names and combine it with `--kb` or `--opencode` as needed. Run `devkit --help` to see the available bundles.

The opt-in **`ponytail`** bundle installs three skills:

| Skill | When to use it |
|---|---|
| [`ponytail`](toolkit/skills/ponytail/SKILL.md) | Find the smallest complete change, starting with what the project or platform already provides. Invoke it explicitly. |
| [`ponytail-review`](toolkit/skills/ponytail-review/SKILL.md) | Review a change and the code it affects. |
| [`ponytail-audit`](toolkit/skills/ponytail-audit/SKILL.md) | Audit a package or repo and get a ranked report. |

In OpenCode, mention `@ponytail`, `@ponytail-review`, or `@ponytail-audit` in your prompt. The skills are adapted from [Ponytail](https://github.com/DietrichGebert/ponytail/tree/c01848810e995f356b91dfcf5d1d24fa8c5dda67) and installed with its [MIT license](toolkit/skills/ponytail/LICENSE). They don't need the upstream plugin.

Bundle files are tracked individually. `devkit update` refreshes installed files; rerun `devkit init --bundle <name>` to add any new bundle members. If an unmanaged file blocks installation, review and move it aside before retrying.

Commit `.devkit/` and the installed files with the project. If an earlier devkit installed files without a manifest, review and move the old skill or agent aside and remove only the old devkit block from `AGENTS.md` before running `init` again. The new installer will reuse the existing KB location and won't claim untracked files as its own.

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

From anywhere inside the project:

```sh
devkit kb path
devkit kb search "retry policy"
```

Search is case-insensitive, reads Markdown directly, and prints project-relative paths and line numbers. No matches is a successful search with no output.

## Repository layout

- `src/Devkit.Cli/`: .NET CLI and interactive setup.
- `src/Devkit.Launcher/`: optional global tool that forwards commands to the local clone.
- `toolkit/skills/`: reusable Agent Skills.
- `toolkit/agents/`: dedicated agent definitions.
- `toolkit/templates/`: Markdown scaffolded by `devkit init`.
