---
status: open
created: 2026-12-31
updated: 2026-12-31
---

# Split the solutions and move Remote pairing

Make Devkit buildable on its own and give Remote its own subtree, solution, and pairing command.

See the [build requirements](../requirements/build-and-development.md#build-devkit-independently), [solution split decision](../decisions/split-devkit-and-remote-solutions.md), and [pairing requirements](../requirements/remote-companion.md#connect-a-local-client-to-multiple-remote-hosts).

## Acceptance criteria

- [ ] From a clean checkout with the .NET SDK and no Go Task, Node.js, or npm, running `dotnet build` and `dotnet test` at the repository root builds the CLI and launcher and runs the CLI tests without building Remote. The existing CLI publish and launcher install commands still work.
- [ ] The Remote host, local client agent, web app, and tests are under `remote/`. `dotnet build remote/Devkit.Remote.slnx` builds the Remote .NET projects without invoking npm, and `dotnet test remote/Devkit.Remote.slnx` runs their .NET tests. Devkit projects have no references to Remote projects.
- [ ] With a pairing-enabled Remote host running locally, `dotnet run --project remote/src/Devkit.Remote -- pair` prints the pairing code and fingerprint. The host UI can still issue pairing codes, and the standalone Devkit CLI no longer exposes `devkit remote pair`.
- [ ] Usage docs, KB architecture links, and existing workflow paths match the new layout.
