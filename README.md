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
```

`--kb` adds a managed `AGENTS.md` block, installs the `devkit-kb` skill, and creates the KB's `README.md` only if missing. The chosen directory is stored in `.devkit/kb-path`. `--opencode` installs just the `kb-manager` agent, which can later help set up the KB. If Devkit already installed the agent globally for this user, `init` skips creating a project copy and reports why. Existing project copies stay in place and continue to be managed by `devkit update` if they were already tracked. Select the agent in a fresh OpenCode session and ask it to initialize or maintain the project KB. Re-running `init` can add features, not remove them. Separate KB repositories are not supported.

Commit `.devkit/` and the installed files with the project. If an earlier devkit installed files without a manifest, review and move the old skill or agent aside and remove only the old devkit block from `AGENTS.md` before running `init` again. The new installer will reuse the existing KB location and won't claim untracked files as its own.

## Update a project's installed assets

```sh
devkit update --dry-run
devkit update
```

`update` reads the local devkit clone and refreshes only the assets recorded in the project's `.devkit/project.json`. It leaves modified or deleted managed assets alone and reports them, while still refreshing clean ones. It tracks only its own block in `AGENTS.md`; text around the block is yours. It never pulls Git, opts into new features, or modifies KB pages, including the starter `README.md`.

## Use the KB

Add Markdown pages and subfolders as needed: `architecture/` for the current design, `requirements/` for expected behavior, and `decisions/` for the rationale behind durable choices. Link existing canonical docs rather than copying them. The skill asks agents to consult relevant knowledge and update it when they change durable behavior or make a decision.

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
