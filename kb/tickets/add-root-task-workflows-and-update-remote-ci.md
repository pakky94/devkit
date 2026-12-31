---
status: open
created: 2026-12-31
updated: 2026-12-31
blocked_by:
  - split-solutions-and-move-remote-pairing.md
---

# Add root Task workflows and update Remote CI

Give contributors a root `Taskfile.yml` for both products and use the same Remote build and test commands in CI.

See the [Taskfile requirements](../requirements/build-and-development.md#build-test-and-run-from-the-root-taskfile) and the [Remote platform workflow](../../.github/workflows/remote-platforms.yml).

## Acceptance criteria

- [ ] `task devkit:build` builds the CLI solution, `task devkit:test` runs its tests, and `task devkit:run -- …` forwards arguments to the CLI.
- [ ] From a clean checkout with the required toolchains, `task remote:build` builds the Remote .NET solution and browser app, and `task remote:test` runs the Remote .NET and browser tests. Both handle npm dependencies without a separate install command.
- [ ] `task remote:run` and `task remote:run:client` each prepare the browser app and start only the requested process, which serves the browser app.
- [ ] Remote CI calls the shared Remote build and test tasks on Linux, Windows, and macOS and retains the explicit Windows x64 and macOS arm64 host builds. Contributor docs show the task commands and their prerequisites.
