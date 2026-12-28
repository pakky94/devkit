# Remote coding companion

## Use Devkit Remote as an OpenCode workspace

The browser is a usable workspace for the host operator, not only a read-only session viewer. Its responsive interface presents projects, worktrees, sessions, and terminal access with clear connection and run state. On desktop, the active session or terminal workspace uses the available page width instead of the narrower content-card width used by overview pages. The first supported harness is OpenCode.

The operator can browse existing host directories, create a project directory, and create a Git worktree from a project repository. Selecting a project or worktree gives access to its OpenCode sessions and an interactive shell in that checkout. Creating a project directory does not silently initialize or modify a Git repository.

## Organize projects, workspaces, and windows

A **project** is a folder or Git repository the operator explicitly registers. Browsing a folder does not register it. The separate **New folder** action creates only a directory; registering that directory is a distinct action. Unregistering a project never deletes files.

A project contains one **workspace** for its registered path and one for each Git worktree linked to that repository. A workspace is identified by its working-directory path; the same path appears only once under a project. Existing worktrees are discovered from Git. Creating a worktree creates and opens its workspace without automatically starting an agent or terminal.

A workspace contains **windows** represented as tabs: OpenCode sessions explicitly opened from Devkit Remote, including sessions resumed into the workspace, and interactive terminals opened there. Merely discovering an existing OpenCode session with a matching working directory does not add a tab. **Resume session** searches titles among sessions whose working directory exactly matches the workspace path, with cursor-based pagination; selecting a result opens and persists that session as a workspace tab. The operator can keep multiple tabs and arrange them in split panes. A session with no registered matching workspace remains available under **Unassigned**, where the operator can register its directory as a project.

OpenCode child/subagent sessions are not workspace windows and do not appear in root session lists or search results. The selected parent conversation has a read-only **Subagents** section showing each direct child title and live/outcome status. Child sessions cannot be opened, loaded as transcripts, prompted, interrupted, configured, or have permission/question requests answered by Devkit Remote. The section provides loading, empty, and unavailable states.

From a selected registered workspace, **New session** creates an OpenCode V2 session with that exact workspace directory and immediately opens and saves it as an explicitly-opened tab. If creation fails or OpenCode returns a session for a different directory, no tab is added. Creating a session is distinct from discovering sessions; external sessions remain unpersisted until explicitly resumed.

The host persists each workspace's open tab references, tab order, active tab, and split-pane layout across browser restarts and serves the same saved layout to another browser on that host. Persisted terminal tabs reattach when their shell still exists; terminal processes do not survive a host restart.

The conversation view avoids repeating global and workspace headings already represented in the sidebar and active window. Tabs can be reordered within a pane or dragged between split panes; the saved tab order and pane assignment persist with the workspace layout. Split and pane-resize controls live with the workspace tabs.

**Scenario:** Given a registered repository with a main checkout and two linked worktrees, when the operator opens the project, all three workspaces appear under it. Existing sessions do not automatically become tabs. When the operator searches and resumes a session from one worktree, it appears only in that workspace; a session outside registered projects remains in **Unassigned**. When the operator reopens Devkit Remote, that workspace restores its explicitly opened session/terminal tabs and pane layout.

## Continue an existing OpenCode session

The first release runs on a Linux host for one local operator. The service listens only on loopback and the operator uses a browser on the same host to find an existing OpenCode V2 session, including one started in the native TUI with a turn still running. The browser shows the same conversation, working directory, and run status. The operator can continue or interrupt the session without importing it or duplicating it. Session model and agent choices can be changed from the browser and are retained by OpenCode for later calls in that session; this does not change project or global harness configuration.

The browser shows pending permission requests and questions and lets the operator answer them. It can submit a prompt to continue a selected session and interrupt an active run. If a request has already been resolved in the TUI or on another device, the browser reconciles its state with the harness and does not apply the answer again; an unconfirmed action is not automatically repeated.

The transcript initially loads the newest page of messages and requests older pages only when the operator scrolls to the top or chooses **Load older messages**. Loading older history preserves the visible scroll position. Message text and compaction summaries render CommonMark and GitHub-flavored Markdown, but raw HTML from transcript content is not rendered. Tool inputs and outputs use a monospace font. User messages appear in right-aligned bubbles with left-aligned text; assistant messages, tool calls, compaction summaries, and requests remain left-aligned. While the operator is at the latest message, new transcript content scrolls into view automatically. If the operator scrolls back into history, new content must not move their position; automatic following resumes only after they return to the latest message.

The conversation composer lets the operator select an available model, OpenCode agent, and model-supported thinking variant in a compact toolbar. Model and agent selections persist on the active session; thinking variants are model-specific. Context-window usage and latest reply token counts are summarized in a single collapsed-by-default row; expanding it shows input, output, reasoning, and cache read/write counts when OpenCode reports them. If a capability or usage endpoint is unavailable, the rest of the session remains usable and unavailable values are identified rather than guessed.

Assistant tool calls are shown inline in collapsed-by-default details with their status, input, and available text output. Consecutive tool calls are grouped into a single collapsed disclosure until a user or assistant text message separates them; each call inside the group is also collapsed by default. Compaction summaries are also collapsed by default and can be expanded to read the summary.

**Scenario:** Given the operator is at the latest message, when a new message arrives, the transcript follows it. Given the operator has scrolled into earlier history, when a new message arrives, their scroll position stays put. See the [transcript behavior tests](../../src/Devkit.Remote.Web/tests/sessionConversation.test.tsx) for verification.

When run as the user who owns the managed OpenCode service, the companion starts that service if it is stopped, then discovers its local address and authenticates without requiring the operator to provide the OpenCode password. That password stays on the host and out of logs, browser responses, and the companion's persisted settings. Explicit `DEVKIT_REMOTE_OPENCODE_URL` or `DEVKIT_REMOTE_OPENCODE_PASSWORD` settings continue to bypass managed-service discovery and startup.

## Recover after losing the connection

A browser disconnect does not cancel an agent run. On reconnect, the browser recovers the current conversation, run status, and requests for input before offering actions on that state. It distinguishes a disconnected browser from a run that ended or was interrupted on the host. A prompt or approval with an unconfirmed outcome is never silently sent again.

**Scenario:** Given a turn started in the TUI, when the operator opens it on a phone, locks the screen during the turn, and later reconnects, the browser shows that same turn and any pending approval. If the approval was already answered from the TUI, the phone no longer offers the action.

## Reattach to an interactive shell

The operator can open the host user's configured interactive shell in the active session’s checkout, type commands, and resize the terminal. Linux and macOS use PtySharp POSIX PTYs; Windows 10 version 1809 (build 17763) and newer uses ConPTY. Other platforms return an actionable `501 Not Implemented` response for terminal requests. The shell uses the configured executable, interactive startup files, and host environment (including the home directory and user tool configuration paths), and is separate from the agent’s tool output. If the browser disconnects while the shell is still running, the operator can reattach to that same shell and recover its current display and available scrollback without replaying prior input. Shell survival across a host or process restart is outside the first release.

## Keep the first release local-only

The host binds to loopback and does not require browser sign-in. Its chat, project, worktree, and terminal APIs are available to local callers, so operators must not expose the service through a reverse proxy, tunnel, or network listener. Browser mutations and WebSocket connections require a same-origin request. The service remains opt-in and does not start as part of the normal Devkit installation. Any remote-access feature must first define an authentication and transport-security design.

## Connect a local client to multiple remote hosts

The remote client is a cross-platform .NET local agent for Windows, macOS, and Linux. It fronts the browser UI on loopback and manages multiple host connections; the browser does not connect directly to each remote host. Each remote host runs its own Devkit Remote instance. The client lists enrolled hosts and their independent reachable/offline status; the operator can open a workspace on any enrolled host.

Each host remains authoritative for its own projects, worktrees, sessions, and terminals. The client routes operations to an explicitly selected host; host-scoped resources are not merged into a client-owned catalog, and one host does not control another. The first remote-client milestone covers sessions and terminals. Remote project/worktree creation and proxying host-specific Devkit settings pages are later capabilities.

The selected registered workspace also has a read-only change review: a changed-file list identifies staged, unstaged, and untracked files, and selecting a file shows its unified diff. Untracked regular UTF-8 text files are shown as additions; binary files and diffs exceeding 1 MiB are identified without displaying content. Git calls use argument lists, a five-second timeout, and bounded output. The host resolves the requested directory against its registered workspace catalog, and the multi-host client proxy allows only `GET workspace-diff`. No stage, edit, or commit operation is part of this capability.

The selected registered workspace also has a lightweight file browser/editor. On Linux, macOS, and Windows, it lists one directory at a time (up to 300 entries), opens and saves ordinary UTF-8 text files up to 1 MiB, and resolves each path component relative to an already-open directory handle without following symlinks/reparse points. Reads enforce the byte limit on the opened handle. Writes use a same-directory temporary file, flush it, and atomically rename it over the destination. Linux and macOS retain existing Unix mode bits; replacement changes the inode, so hard-link peers are not updated, and owner/group metadata is not copied. On Windows, the temporary file inherits security from the containing directory; the replaced file's ACL and attributes are not copied. Binary, invalid UTF-8, and oversized files cannot be opened or overwritten; save content over 1 MiB is rejected. Windows rejects alternate data stream syntax and DOS device names. File I/O is performed directly by the host, without shell commands. Other platforms return `501` until equivalent race-safe native guarantees are implemented. The multi-host client permits only the file-list `GET`, file-content `GET`, and file-content `PUT` routes. Dirty editor content requires an explicit save, discard, or cancel before navigating away.

The first connectivity target is a host explicitly enrolled with the client and reachable directly over the user's network or VPN. The host operator can generate a short-lived, single-use pairing code from the host UI or with `devkit remote pair`; the host TLS certificate's SHA-256 fingerprint is shown for out-of-band verification. The client operator enters the host address, pairing code, and fingerprint in the client UI. Direct client-to-host communication uses TLS with mutual client authentication; pairing establishes the host certificate identity and client credential. The client private key is stored in the OS current-user personal certificate store, not browser storage. The communication protocol must be designed so a future configurable, self-hostable coordination/relay service can associate users, clients, and hosts and forward the client-to-host TLS connection without terminating or reading it. Direct connections are implemented first; the relay and its account model are not part of this milestone.

**Scenario:** Given a client agent with two enrolled hosts, when the user opens a session on one host, its session and terminal operations go only to that host; the other host remains independently available.

Client credential creation imports the ECDSA identity with persistent-key storage before adding it to the OS `CurrentUser/My` certificate store; lookup requires the stored certificate to retain its private key, and removal deletes the matching store entry. OpenCode CLI discovery uses native executables and can invoke the Windows npm shim's sibling JavaScript entry with `node.exe`, preserving argument boundaries without shell interpolation. Native Windows and macOS validation is tracked in the [remote platform CI matrix](../../.github/workflows/remote-platforms.yml); platform claims remain subject to successful native CI runs. Mobile-native packaging, making a laptop agent available to a phone browser, relay identity/account model, and settings-page proxy behavior remain to be decided.

## Follow-up scope

After the core handoff and reconnect flow works, Jira setup is the first planned Devkit integration. It preserves the [Jira credential and checkout approval rules](jira-mcp.md).

Additional harnesses, public connectivity, native apps, push notifications, shared team hosts, and pull-request management are outside the first release. See the [companion architecture decision](../decisions/remote-companion-architecture.md) for the boundaries intended to support later expansion.
