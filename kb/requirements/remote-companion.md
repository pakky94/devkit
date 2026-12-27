# Remote coding companion

## Use Devkit Remote as an OpenCode workspace

The browser is a usable workspace for the host operator, not only a read-only session viewer. Its responsive interface presents projects, worktrees, sessions, and terminal access with clear connection and run state. The first supported harness is OpenCode.

The operator can browse existing host directories, create a project directory, and create a Git worktree from a project repository. Selecting a project or worktree gives access to its OpenCode sessions and an interactive shell in that checkout. Creating a project directory does not silently initialize or modify a Git repository.

## Continue an existing OpenCode session

The first release runs on a Linux host for one local operator. The service listens only on loopback and the operator uses a browser on the same host to find an existing OpenCode V2 session, including one started in the native TUI with a turn still running. The browser shows the same conversation, working directory, and run status. The operator can continue or interrupt the session without importing it, duplicating it, or changing its harness configuration.

The browser shows pending permission requests and questions and lets the operator answer them. It can submit a prompt to continue a selected session and interrupt an active run. If a request has already been resolved in the TUI or on another device, the browser reconciles its state with the harness and does not apply the answer again; an unconfirmed action is not automatically repeated.

When run as the user who owns the managed OpenCode service, the companion discovers its local address and authenticates without requiring the operator to provide the OpenCode password. That password stays on the host and out of logs, browser responses, and the companion's persisted settings.

## Recover after losing the connection

A browser disconnect does not cancel an agent run. On reconnect, the browser recovers the current conversation, run status, and requests for input before offering actions on that state. It distinguishes a disconnected browser from a run that ended or was interrupted on the host. A prompt or approval with an unconfirmed outcome is never silently sent again.

**Scenario:** Given a turn started in the TUI, when the operator opens it on a phone, locks the screen during the turn, and later reconnects, the browser shows that same turn and any pending approval. If the approval was already answered from the TUI, the phone no longer offers the action.

## Reattach to an interactive shell

The operator can open a shell in the active session’s checkout, type commands, and resize the terminal. The shell is separate from the agent’s tool output. If the browser disconnects while the shell is still running, the operator can reattach to that same shell and recover its current display and available scrollback without replaying prior input. Shell survival across a host or process restart is outside the first release.

## Keep the first release local-only

The host binds to loopback and does not require browser sign-in. Its chat, project, worktree, and terminal APIs are available to local callers, so operators must not expose the service through a reverse proxy, tunnel, or network listener. Browser mutations and WebSocket connections require a same-origin request. The service remains opt-in and does not start as part of the normal Devkit installation. Any remote-access feature must first define an authentication and transport-security design.

## Follow-up scope

After the core handoff and reconnect flow works, Jira setup is the first planned Devkit integration. It preserves the [Jira credential and checkout approval rules](jira-mcp.md).

Additional harnesses, public connectivity, native apps, push notifications, shared team hosts, and pull-request management are outside the first release. See the [companion architecture decision](../decisions/remote-companion-architecture.md) for the boundaries intended to support later expansion.
