# Build and development

## Build Devkit independently

The root `Devkit.slnx` contains the CLI, launcher, and CLI tests. Keep their existing project paths so the documented CLI publish and launcher install workflows continue to work. A contributor can build and test Devkit from the repository root with the .NET SDK, without installing Go Task, Node.js, or npm.

Remote projects may reference Devkit projects. Devkit projects must not reference Remote projects; code shared across this boundary belongs on the Devkit side.

**Scenario:** Given a clean checkout with the .NET SDK and no Go Task, Node.js, or npm, when a contributor runs `dotnet build` and `dotnet test` from the repository root, then the Devkit solution builds and the CLI tests run without building Remote.

## Keep Remote in its own subtree

The Remote host, local client agent, and npm web app live under `remote/src/`. The Remote .NET tests live under `remote/tests/`. The `remote/Devkit.Remote.slnx` solution contains the host, local client agent, and their .NET tests. Building that solution directly with `dotnet build` does not invoke npm.

## Build, test, and run from the root Taskfile

The root `Taskfile.yml` provides these commands:

| Task | Behavior |
|---|---|
| `devkit:build` | Build the Devkit solution. |
| `devkit:test` | Run the Devkit solution's CLI tests. |
| `devkit:publish` | Publish the CLI to the configured `bin/devkit` directory used by the global launcher. |
| `devkit:run` | Run the CLI and forward arguments passed to the task. |
| `remote:build` | Build the Remote .NET solution and browser app. |
| `remote:test` | Run the Remote .NET and web tests. |
| `remote:run` | Prepare the browser app and start the Remote host. |
| `remote:run:client` | Prepare the browser app and start the Remote local client agent. |

Remote tasks that use the web app install npm dependencies with `npm ci` as needed, including on a clean checkout. Each Remote run task starts only its selected process.

The [Remote platform workflow](../../.github/workflows/remote-platforms.yml) uses the same Remote build and test tasks on Linux, Windows, and macOS and retains its explicit Windows x64 and macOS arm64 host builds.
