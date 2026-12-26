# Harness selection

## Select supported harnesses per project

Devkit supports OpenCode, Claude Code, and GitHub Copilot, with CLI identifiers `opencode`, `claude`, and `copilot`. Interactive `devkit init` always includes a separate harness-selection panel. Projects must have at least one selected harness. For a project without a saved harness preference, the panel starts with no harnesses selected.

The selected harnesses are the complete desired set for the project. Devkit saves this preference per project. Every Devkit feature must be installable for every supported harness; selecting a feature and multiple harnesses makes that feature available in each selected harness using the appropriate harness-specific setup.

**Scenario:** Given a project with no saved harness preference, when a user selects Claude Code and GitHub Copilot in the init harness panel, then Devkit saves exactly those two harnesses for the project.

## Keep the preference in sync

Non-interactive `devkit init` accepts repeatable `--harness` and `--remove-harness` flags. `--harness` selects or adds a harness; `--remove-harness` explicitly removes one. If either flag is supplied, every currently selected harness must be named by one of the flags. Otherwise, init errors rather than silently dropping an omitted harness. When neither flag is supplied, non-interactive init preserves the saved selection.

**Scenario:** Given a project saved with OpenCode, when the user runs `devkit init . --harness copilot`, then init errors because the current OpenCode selection was not accounted for. When the user runs `devkit init . --harness copilot --remove-harness opencode`, then Devkit saves GitHub Copilot as the selection.

## Retain setup when a harness is deselected

Deselecting a harness changes the saved preference but does not remove files or configuration previously installed for that harness. At deselection, Devkit identifies the files and folders that may now be unused. A later project status or doctor view also identifies those potentially unused paths.

**Scenario:** Given a project with Devkit-managed setup for OpenCode and Claude Code, when the user deselects Claude Code, then Devkit keeps its installed setup, saves the new selection, and identifies the retained paths as potentially unused.
