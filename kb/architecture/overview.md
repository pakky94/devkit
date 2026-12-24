# Devkit architecture

Devkit separates the toolkit clone, installed agent guidance, and project-owned knowledge.

## Components and boundaries

- The optional [.NET launcher](../../src/Devkit.Launcher/Program.cs) forwards arguments to the published CLI in the configured toolkit clone and preserves the caller's working directory.
- The [CLI](../../src/Devkit.Cli/Program.cs) resolves the project checkout for project commands. `kb path` resolves the configured location; `kb search` does a case-insensitive literal search of Markdown and returns project-relative paths and line numbers. There is no separate search index to refresh.
- [Project setup](../../src/Devkit.Cli/ProjectSetup.cs) reads shipped Markdown from `toolkit/`, records the KB directory in `.devkit/kb-path`, and tracks installed guidance in `.devkit/project.json`. [Global agent setup](../../src/Devkit.Cli/GlobalAgents.cs) has its own manifest in the OpenCode user configuration. [Managed updates](../../src/Devkit.Cli/ManagedAssets.cs) use the manifest to identify locally edited or missing assets and leave them alone.
- [Project bundles](../requirements/project-bundles.md) map a name to a group of toolkit source files and destination paths. Bundle installation uses the same planning and write path as other project assets. The manifest tracks each file, so an update can preserve a locally edited member while refreshing the others.

## Project knowledge

The KB is project-owned Markdown. Setup can create a landing page and, for a new or empty KB, copy optional page templates. Those files are outside the managed update boundary. The CLI keeps the configured KB directory [inside the project checkout](../../src/Devkit.Cli/ProjectFiles.cs); see the [storage and layout decision](../decisions/keep-kb-in-project-repository.md) for the rationale.

The [`kb-guide` skill](../../toolkit/skills/kb-guide/SKILL.md) covers the two points in an ordinary change where agents use the KB: consulting it before planning and updating canonical pages afterward. The [`kb-grill` skill](../../toolkit/skills/kb-grill/SKILL.md) helps users clarify a requirement through a KB-grounded interview, then applies confirmed edits to canonical pages. The separate `kb-manager` agent handles initialization and proposal-first curation from supplied sources.
