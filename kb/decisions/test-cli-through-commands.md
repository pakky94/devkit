# Test CLI behavior through commands

**Status:** Accepted.

## Context

Devkit behavior depends on command arguments, Git checkout discovery, the toolkit layout, and files that can already exist when a command runs. Those interactions matter to users and are easy to exercise in disposable directories.

## Decision

Use xUnit to launch the built CLI with explicit arguments in temporary directories. Give each test its own OpenCode config directory and use real Git and filesystem operations. Verify exit codes, relevant output, and files written or preserved.

Use focused unit tests for logic that benefits from direct inputs and outputs. Introduce a narrow interface or injectable dependency when a specific test needs control that a subprocess does not provide, such as driving the interactive menu or reliably simulating an I/O failure.

## Alternatives and consequences

- **Wrap the filesystem, Git, and console upfront:** Mocks would make some failures easier to simulate, but would add production code while missing how the real pieces interact.
- **Test only pure helpers:** Useful for edge cases, but cannot verify that commands dispatch correctly or change the right files.

Command-level tests require Git and the .NET runtime and do not drive the interactive menu. See the [architecture overview](../architecture/overview.md#cli-verification) for how the test project runs the CLI.
