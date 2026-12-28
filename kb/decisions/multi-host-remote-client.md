# Put a local client agent between the browser and remote hosts

**Status:** Accepted for the next remote-client phase; implementation details remain open.

## Context

Devkit Remote currently serves its browser client from a loopback-only host and requires same-origin browser mutations and WebSocket connections. Supporting a user's laptop or phone across multiple hosts, and later proxying host-specific Devkit pages, requires a client boundary that is not tied to one remote server. Future hosts may also be unreachable for direct inbound connections.

## Decision

- Put a client-side Devkit Remote agent between the browser UI and remote hosts. The agent fronts the UI and manages multiple host connections concurrently.
- Keep each host's Devkit Remote instance authoritative for its projects, worktrees, sessions, and terminals. Route operations with explicit host scope; do not merge host state or make one host control another.
- Start the remote-client phase with sessions and terminals and direct connections to explicitly enrolled hosts reachable on the user's network or VPN. Project/worktree creation and host-specific settings-page proxying remain later capabilities.
- Make the communication protocol ready for a future configurable, self-hostable coordination/relay service. The relay may associate users, clients, and hosts and forward end-to-end encrypted traffic, but must not be able to read the relayed communication. Implement direct connectivity first; the relay is not part of this phase.

## Rationale and consequences

The local agent gives the browser a stable local boundary for multiple hosts and future host-page proxying, while keeping host-owned state and authority separate. Treating host identity and message framing as relay-ready avoids making a future intermediary a trusted reader or requiring the browser to adopt a different host protocol when relaying is added.

This decision does not select a pairing flow, credential store, client-agent packaging, cryptographic mechanisms, wire format, relay account model, or settings-page proxy design. Those require follow-up design. Direct reachability or a user VPN is required initially; arbitrary-network connectivity waits for relay support.

## Alternatives considered

- **Browser connects directly to each host:** This preserves a simple server-hosted UI but leaves the browser to manage multiple origins and does not provide the intended local proxy boundary for future Devkit pages.
- **Make a relay mandatory immediately:** This supports hosts behind restrictive networks but adds a coordination service and deployment requirement before the direct multi-host client is established.
- **Defer relay constraints until relay implementation:** This could simplify the first protocol, but risks changing host identity and message framing later and could make the relay a trusted reader.

See the [remote companion requirements](../requirements/remote-companion.md) for phase scope and behavior.
