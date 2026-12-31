# Split the Devkit and Remote solutions

**Status:** Accepted; implementation pending.

## Context

The CLI, launcher, and Remote .NET projects share a solution today. Remote also has an npm web app with its own build and test commands. People who only need the CLI should be able to build and test it with the .NET SDK, while Remote contributors need a single entry point for workflows that span both toolchains.

## Decision

Keep both products in the same repository, following the [remote companion architecture decision](remote-companion-architecture.md). Keep `Devkit.slnx` at the repository root and give Remote its own subtree and solution. Dependencies may go from Remote to Devkit, with shared code owned by Devkit. The Remote host executable owns the pairing command.

Use Go Task from a root `Taskfile.yml` to coordinate both workflows and share the Remote build and test commands with CI. Plain .NET commands remain available for Devkit, and Remote's .NET solution build does not invoke npm.

## Alternatives and consequences

- Keeping one solution would preserve a single project list but would keep Remote in the default Devkit build and test scope.
- Building the web app from MSBuild would make a plain Remote solution build produce browser assets, but would put npm orchestration into the .NET build. Go Task keeps the build and run steps explicit while letting CI and contributors use the same commands.
- A separate repository would also separate the build entry points, but would change the existing decision to evolve the companion alongside Devkit. A subtree and solution provide the required build boundary within the existing repository.

See [build and development](../requirements/build-and-development.md) and [Remote pairing](../requirements/remote-companion.md#connect-a-local-client-to-multiple-remote-hosts).
