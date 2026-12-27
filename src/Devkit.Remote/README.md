# Devkit Remote

The companion provides a local-only browser workspace for a local OpenCode V2 service. It can browse host directories, create project directories and Git worktrees, view and continue sessions, reply to pending requests, and open a resizable terminal in a checkout.

Build the browser client with a current Node.js LTS and npm, then run the host from the repository root with the .NET 10 ASP.NET Core runtime installed:

```sh
npm --prefix src/Devkit.Remote.Web ci
npm --prefix src/Devkit.Remote.Web run build
opencode service status
dotnet run --project src/Devkit.Remote
```

If `opencode service status` reports `stopped`, run `opencode service start` before launching the companion.

Open `http://localhost:5074`. No browser sign-in is required. The host listens only on loopback.

Run the companion as the same OS user as your OpenCode V2 service, with `opencode` on `PATH`. At launch it reads the running service's loopback address and password through the OpenCode CLI. Restart the companion if the service address or password changes. The companion does not start, stop, or reconfigure OpenCode.

For a standalone OpenCode instance, set `DEVKIT_REMOTE_OPENCODE_URL` to its loopback origin and provide its password through `DEVKIT_REMOTE_OPENCODE_PASSWORD`. These explicit settings bypass service discovery. `DEVKIT_REMOTE_PORT` changes the companion port, and `DEVKIT_REMOTE_WEB_ROOT` can point to a separately built client directory.

Do not expose the companion through a reverse proxy, tunnel, or network listener. Its APIs can control OpenCode sessions and launch shells with the host user's permissions. Same-origin request checks protect browser mutations and WebSocket connections, but are not authentication. Remote access is not supported until a separate authentication and transport-security design is adopted.

## Project and worktree API

The same-origin `/remote/v1` API can browse directories and create project directories or Git worktrees:

- `GET /projects?path=/absolute/directory` lists child directories (with an `isGit` flag). If `path` is omitted, the host uses `~/Projects` when it exists, otherwise the host user's home directory.
- `GET /projects/root` returns that default directory so a browser can begin browsing without guessing a host path.
- `POST /projects` with `{"parentPath":"/absolute/directory","name":"project"}` creates a child directory.
- `GET /worktrees?projectPath=/absolute/git/repository` lists linked worktrees.
- `POST /worktrees` with `{"projectPath":"/absolute/git/repository","name":"feature-work","branch":"feature","createBranch":true}` creates a worktree and branch. Omit `createBranch` to attach an existing branch. `parentPath` optionally chooses another existing parent directory.

All paths are local host paths. Project creation makes a directory only (it does not initialize Git). Worktree operations require an existing Git repository. These APIs are available to callers on the local host.

## OpenCode sessions and terminal

The local session API uses these actions:

- `POST /sessions/{sessionId}/prompt` with `{"text":"..."}` continues that existing session.
- `POST /sessions/{sessionId}/interrupt` interrupts an active run.
- `POST /sessions/{sessionId}/permission/{requestId}/reply` with `{"reply":"once"}`, `{"reply":"always"}`, or `{"reply":"reject"}` answers a permission request.
- `POST /sessions/{sessionId}/question/{requestId}/reply` with `{"answer":{"fieldKey":"value"}}` submits a form. Multiselect fields use arrays of strings. Devkit Remote translates this to the OpenCode service version discovered on the host.

The browser terminal connects to `/remote/v1/terminal?cwd=/absolute/checkout` using the `devkit.remote.v1` WebSocket subprotocol. It first sends `{"type":"attach"}` to start a shell or `{"type":"attach","id":"..."}` to reattach, then sends `input` and `resize` frames. The host retains up to 256 KiB of recent output, allows up to eight live shells, and expires a disconnected shell after ten minutes. Terminal sessions do not survive a host restart.
