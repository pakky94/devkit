# OpenCode agent installation

Users can install selected bundled agents in their OpenCode user configuration, independently of any project. Global updates refresh only Devkit-managed agents from the local clone, with the same preview and conflict behavior as project updates.

Project initialization skips adding an agent that is already installed globally by Devkit. Existing project copies and their manifest entries remain in place so shared checkouts do not lose their agent when one user installs it globally.

See the [global install and update commands](../../README.md#install-opencode-agents-globally).
