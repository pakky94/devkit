# OpenCode agent installation

## Global installation and updates

Users can install selected bundled agents in their OpenCode user configuration, independently of any project. Global updates refresh only Devkit-managed agents from the local clone, with the same preview and conflict behavior as project updates.

## Preserve existing project copies

Project initialization skips adding an agent that is already installed globally by Devkit. Existing project copies and their manifest entries remain in place so shared checkouts do not lose their agent when one user installs it globally.

**Scenario:** Given a project already has a managed copy of `kb-manager` and the user installs it globally, running project initialization again with `--opencode` preserves the project agent file and its manifest entry.

See the [global install and update commands](../../README.md#install-opencode-agents-globally).
