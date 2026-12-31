# Devkit Remote

The host provides a browser workspace for its local OpenCode V2 service. It can browse host directories, create project directories and Git worktrees, view and continue sessions, reply to pending requests, and open a resizable terminal in a checkout. It listens only on loopback by default.

Build the browser client with a current Node.js LTS and npm, then run the host from the repository root with the .NET 10 ASP.NET Core runtime installed:

```sh
npm --prefix remote/src/Devkit.Remote.Web ci
npm --prefix remote/src/Devkit.Remote.Web test
npm --prefix remote/src/Devkit.Remote.Web run build
dotnet run --project remote/src/Devkit.Remote
```

Open `http://localhost:5074`. No browser sign-in is required for local access.

Run the companion as the same OS user as your OpenCode V2 service, with OpenCode on `PATH`. It discovers/connects to the service on the first operation that needs OpenCode, starting it if stopped and waiting for readiness. Windows native `opencode.exe` is supported; an npm `opencode.cmd` installation is supported when its sibling `opencode` JavaScript entry point and `node.exe` are also on `PATH`. The shim is invoked through Node with separate process arguments, never through a shell. Restart the companion if the service address or password changes.

For a standalone OpenCode instance, set `DEVKIT_REMOTE_OPENCODE_URL` to its loopback origin and provide its password through `DEVKIT_REMOTE_OPENCODE_PASSWORD`. These explicit settings bypass service discovery. `DEVKIT_REMOTE_PORT` changes the companion port, `DEVKIT_REMOTE_WEB_ROOT` can point to a separately built client directory, and `DEVKIT_REMOTE_STATE_PATH` overrides the host-side project and workspace-layout state file. By default, state is stored in the user's local application data directory under `DevkitRemote/workspace-state.json`.

## Pair a remote client

The optional direct TLS listener is configured with `DEVKIT_REMOTE_TLS_BIND_ADDRESS`, `DEVKIT_REMOTE_TLS_CERTIFICATE_PATH` (a PKCS#12 certificate), and optionally `DEVKIT_REMOTE_TLS_CERTIFICATE_PASSWORD` and `DEVKIT_REMOTE_TLS_PORT` (default `5075`). If TLS settings are omitted, only the loopback HTTP listener is available. Do not bind the unauthenticated HTTP listener to a network interface.

On the host, open `http://localhost:5074`, click **Pair client**, and generate a five-minute, single-use enrollment code. The dialog also shows the host TLS certificate's SHA-256 fingerprint. The host operator can alternatively run `dotnet run --project remote/src/Devkit.Remote -- pair` from the repository root. This subcommand contacts the running local host. The standalone Devkit CLI does not expose pairing.

On the laptop running the client agent, start it from the repository root:

```sh
dotnet run --project remote/src/Devkit.Remote.Client
```

Open `http://localhost:5076`. Enter the remote host's HTTPS origin, one-time code, and certificate fingerprint in **Pair a remote host**. The client pins the entered certificate fingerprint and enrolls an ECDSA client certificate over TLS. Its private key is imported with persistent-key storage and saved in the OS current-user personal (`CurrentUser/My`) certificate store. The Linux, Windows, and macOS native-store test runs are defined in `.github/workflows/remote-platforms.yml`; until those hosted runs complete successfully, verify pairing on the target OS before relying on it.

The client agent binds to loopback, keeps an independently reachable/offline status for each enrolled host, and proxies the initial session and terminal scope. It allows read-only project/workspace discovery and saved-layout updates, but not project or worktree creation. Direct connectivity must use a trusted network or VPN. Do not expose the host's HTTP listener, terminate the host TLS connection at a reverse proxy, or use the experimental TLS listener on an untrusted public network. Future relays must pass the client-to-host TLS connection through without terminating it.

## Project and worktree API

Open **Projects** to see registered projects and their workspaces. Use **Add project** to paste a host folder path or browse for one. **Edit project** lets you change its display name or remove the registration. On a Git project, use **New worktree** from its project card or workspace navigation.

Enter a branch name and select **Start from** to preview the new checkout's path. Remote defaults to a dedicated project folder under `~/.devkit/worktrees` on the host. **Projects → Worktree settings** changes the base for future worktrees; **Advanced** can override one destination or check out an existing local branch.

The same-origin `/remote/v1` API can browse directories and create project directories or Git worktrees:

- `GET /projects?path=/absolute/directory` lists child directories (with an `isGit` flag). If `path` is omitted, the host uses `~/Projects` when it exists, otherwise the host user's home directory.
- Add `browse=true` to `GET /projects` to get the current path, its parent path, and child folder names and paths without checking each folder for Git.
- `GET /projects/root` returns that default directory so a browser can begin browsing without guessing a host path.
- `POST /projects` with `{"parentPath":"/absolute/directory","name":"project"}` creates a child directory.
- `GET /worktrees?projectPath=/absolute/git/repository` lists linked worktrees.
- `DELETE /worktrees?projectPath=…&worktreePath=…&deleteFolder=false` removes a linked worktree while keeping its files as an ordinary directory; set `deleteFolder=true` to let Git remove the worktree directory too. The registered project checkout cannot be removed.
- `GET /worktrees/options?projectPath=…` lists local and remote-tracking branches and the registered checkout’s current branch. `GET /worktrees/destination?projectPath=…&branch=…` previews the full path and reports whether it is occupied; add `destination` to preview a one-time override.
- `POST /worktrees/create` accepts `projectPath`, `branch`, `startFrom` (a full Git ref), `useExistingBranch`, `destination` (optional override), and `previewPath`. When attaching an existing local branch, use `useExistingBranch: true` and omit `startFrom`.
- `GET /worktree-settings` returns the built-in base and saved override. `PUT /worktree-settings` saves `basePath`, or clears the override when `basePath` is `null`.
- The existing `POST /worktrees` API still accepts a folder `name`, `branch`, and optional `createBranch` and `parentPath`. If `parentPath` is omitted, this API creates the folder inside the checkout.

All paths are local host paths. Project creation makes a directory only (it does not initialize Git). Worktree operations require an existing Git repository. These APIs are available to callers on the local host.

Project and workspace organization uses these endpoints:

- `GET /registered-projects` lists explicitly registered projects and their workspace paths. Git workspaces include the registered checkout and each linked worktree.
- `GET /workspace-sessions?workspacePath=/absolute/checkout&search=term&cursor=...` searches session titles in exactly one registered workspace. Results are paginated; pass the returned `nextCursor` to load the next page. Searching does not open sessions.
- `POST /registered-projects` with `{"path":"/absolute/existing/directory"}` registers an existing folder or repository. A path inside a Git checkout resolves to that checkout's root.
- `PATCH /registered-projects` with `{"path":"/absolute/project","name":"Display name"}` updates the name without changing the registered path.
- `DELETE /registered-projects?path=/absolute/project` unregisters it from the sidebar; it does not delete the folder, repository, or worktrees.
- `GET /workspace-layout?workspacePath=/absolute/checkout` reads saved tab and split-pane state. `supportsFileTabs: true` advertises support for persisting file and diff tabs with a `filePath` on their window reference.
- `PUT /workspace-layout` saves that state with `workspacePath`, `windows`, `panes`, `closedSessionIds`, `splitDirection`, and `splitRatio`.

The browser matches OpenCode sessions to a workspace by working directory. A discovered session is not added as a tab until the operator explicitly resumes it from that workspace's session search. Sessions outside registered workspaces remain in the Unassigned list. Workspace layout is saved on the host; tabs can be dragged to reorder them within a pane or move them between split panes. A terminal tab reattaches to its shell while that shell is still alive; shell processes do not survive a host restart.

## OpenCode sessions and terminal

The local session API uses these actions:

- `GET /sessions/{sessionId}/messages?cursor=...` loads an older page of transcript messages. The session WebSocket snapshot contains only the newest page and its opaque older-message cursor; the browser requests more history when the operator scrolls back.
- `GET /sessions/{sessionId}/composer-options` reads the available models and primary agents for that session's working directory. `GET /sessions/{sessionId}/context` reads current context-window and cache usage when supported by OpenCode.
- `GET /sessions/{sessionId}/composer-suggestions?trigger=...` loads suggestions for a trigger advertised in the selected session's `completionRules`. In OpenCode sessions, `/` completes session commands and `@` completes inline skills. Choosing a suggestion inserts it into the draft without sending.
- `POST /sessions/{sessionId}/model` with `{"id":"...","providerId":"...","variant":"..."}` and `POST /sessions/{sessionId}/agent` with `{"agent":"..."}` update the session's persistent model, thinking variant, and agent selections.
- `POST /sessions/{sessionId}/prompt` with `{"text":"..."}` continues that existing session. The host resolves known commands and skill mentions through the owning harness; unmatched text remains a normal prompt.
- `POST /sessions/{sessionId}/interrupt` interrupts an active run.
- `POST /sessions/{sessionId}/permission/{requestId}/reply` with `{"reply":"once"}`, `{"reply":"always"}`, or `{"reply":"reject"}` answers a permission request.
- `POST /sessions/{sessionId}/question/{requestId}/reply` with `{"answer":{"fieldKey":"value"}}` submits a form. Multiselect fields use arrays of strings. Devkit Remote translates this to the OpenCode service version discovered on the host.
- `POST /sessions/{sessionId}/question/{requestId}/reject` cancels a pending question form.

The transcript renders CommonMark and GitHub-flavored Markdown in messages and compaction summaries, with raw HTML disabled. Tool arguments and results use a monospace font. The transcript follows new messages only while the operator is at the latest message; scrolling back into history preserves the reader's position. Tool calls, consecutive-call groups, and compaction summaries are collapsed by default. Individual calls inside a group remain independently collapsed.

The browser terminal connects to `/remote/v1/terminal?cwd=/absolute/checkout` using the `devkit.remote.v1` WebSocket subprotocol. It starts the host user's configured shell as an interactive process, preserving the host environment (including `HOME`) and loading that shell's interactive startup files. It first sends `{"type":"attach"}` to start a shell or `{"type":"attach","id":"..."}` to reattach, then sends `input` and `resize` frames. The host retains up to 256 KiB of recent output, allows up to eight live shells, and expires a disconnected shell after ten minutes. Terminal sessions do not survive a host restart.
