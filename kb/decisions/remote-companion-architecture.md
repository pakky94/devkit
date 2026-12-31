# Keep the remote companion in Devkit with its own protocol

**Status:** Accepted for the first release. Session transport and an initial terminal transport are implemented.

## Context

The remote companion’s first job is to continue a native OpenCode session across devices and recover reliably after a connection drops. It should later support other coding harnesses and access outside a private network without making browser clients depend on OpenCode’s API.

## Decision

- Keep the server and browser client in this repository as distinct components. The host server is an opt-in .NET executable; the browser client uses React, Vite, and xterm.js. They can be served from one origin initially.
- For the current local-only release, bind the host to loopback and serve the browser app from that origin without a sign-in flow. Require same-origin browser mutations and WebSocket connections. Remote access, including authentication and transport security, requires a separate design before the listener or a proxy is exposed to another device. Exchange chat and terminal messages through our own versioned application protocol over WebSockets. Session IDs, pending requests, and recovery state belong to the application protocol rather than to a socket. Keep terminal buffering bounded so bursts of output do not delay chat or approvals.
- Organize the browser workspace as projects, workspaces, and windows. A project is an explicitly registered directory or repository. Its main path and each linked Git worktree are unique workspaces. Existing sessions matching a workspace's working directory and terminals are tabs within that workspace; tabs may be arranged in split panes. Keep unassigned sessions visible rather than hiding or registering their directories automatically. Persist project registrations and workspace window layouts on the host. This follows the useful project → workspace → tabs/panes hierarchy described in [Paseo workspaces](https://paseo.sh/docs/workspaces), [Paseo worktrees](https://paseo.sh/docs/worktrees), and [Orca tabs and panes](https://orca.dev/docs/model/tabs-panes-splits), while keeping the first implementation limited to OpenCode sessions and terminals.
- Put OpenCode API calls behind a server-side adapter. The adapter connects to the OpenCode V2 service used by the TUI and translates between that service and our protocol. OpenCode owns its sessions and conversation history. The browser speaks only the companion protocol and does not receive OpenCode credentials.
- Keep terminal transport independent of the harness model. The protocol carries terminal operations and data; xterm.js renders them. A server-side terminal backend supplies the actual shell and its lifetime.
- Keep host identity independent of its network address. Start on a local or private network. A later outbound HTTPS/WebSocket tunnel can carry the same protocol without requiring an inbound port on the host. A relay that terminates TLS can read application traffic, so its trust model is a separate decision.

## Alternatives and consequences

- **A separate repository:** It would give the companion an independent home immediately. Keeping v1 together makes it easier to evolve the companion alongside Devkit without coupling their runtime lifecycle or requiring the server for CLI use.
- **Expose the OpenCode API to the browser:** It would reduce the initial translation work but couple browser clients to OpenCode’s release cycle and session model. The adapter adds work now and keeps that dependency on the host.
- **Use plain HTTPS and polling:** Simple to deploy, but repeated requests add latency to live chat and are a poor fit for interactive terminal traffic.
- **Use server-sent events for chat and WebSockets for terminals:** Server-sent events suit one-way text updates and reconnect automatically, but the server still needs application-level recovery. WebSockets give chat and terminals one bidirectional transport.
- **Use WebRTC data channels:** The initial choice supported direct connections where networks allow them, with TURN as a relay fallback. For v1, authenticated signaling and connection negotiation add deployment and interoperability work without solving session recovery. Revisit WebRTC if direct connectivity or keeping application traffic unreadable to a hosted relay becomes a requirement.

## First technical milestone

Connect from a real phone browser to the Linux .NET host, attach to a turn started in the native OpenCode TUI, and recover the same session and approval state after the phone sleeps or loses its connection. Verify that a noisy terminal does not stall chat or approval handling and that the browser can reattach without replaying terminal input.

Validate reconnection on Linux and real phone browsers. If terminal output still delays chat or approvals with bounded buffering, test a separate terminal socket. Public connectivity is a later decision.

The shell endpoint is a separate same-origin WebSocket and uses the `PtySharp` POSIX PTY library on Linux and macOS, and the Windows ConPTY API (Windows 10 version 1809/build 17763 or newer) on Windows. The OS PTY handles terminal sizing and resize notification; sessions and bounded recent output remain in host memory, with disconnected shells expired after a grace period. Its Linux `libutil` import is resolved to the soname `libutil.so.1` by a package-assembly-scoped .NET resolver, requiring no host symlink changes. The Windows backend uses anonymous pipes, a pseudoconsole, and an extended startup attribute; it terminates and reaps the child and closes native handles on disposal.

On Windows, the child uses the pseudoconsole's standard handles even if the host runs with redirected input or output. This keeps interactive shell I/O on the terminal socket when the host runs under a launcher or test runner.

The [OpenCode adapter](../../remote/src/Devkit.Remote/OpenCodeAdapter.cs) starts transcript reads at 30 messages and retries smaller pages on its 8 MiB body limit. OpenCode V2 message cursors encode the boundary and direction separately from the page size; the adapter forwards them unchanged and returns the successful page's next cursor. One message gets 9 MiB to allow OpenCode's response envelope around a prompt near the 8 MiB request limit.

The browser keeps one live page as it rolls forward. When a smaller page is exactly the end of the prior page, the browser can still show that page's prefix. While the operator is reading fetched history, an overlapping live roll keeps the evicted messages with that history and leaves its cursor and viewport in place. Returning to the latest messages releases that retained history. If a disjoint live page leaves a gap behind it, paging restarts from the new boundary rather than joining disconnected ranges.

See the [remote companion requirements](../requirements/remote-companion.md) for first-release behavior.
