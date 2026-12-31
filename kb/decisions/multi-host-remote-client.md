# Put a local client agent between the browser and remote hosts

**Status:** Accepted for the next remote-client phase; implementation details remain open.

## Context

Devkit Remote currently serves its browser client from a loopback-only host and requires same-origin browser mutations and WebSocket connections. Supporting a user's laptop or phone across multiple hosts, and later proxying host-specific Devkit pages, requires a client boundary that is not tied to one remote server. Future hosts may also be unreachable for direct inbound connections.

## Decision

- Put a cross-platform .NET Devkit Remote client agent between the browser UI and remote hosts. The loopback-bound agent fronts the UI and manages multiple hosts with independent reachable/offline status.
- Keep each host's Devkit Remote instance authoritative for its projects, worktrees, sessions, and terminals. Route operations with explicit host scope; do not merge host state or make one host control another.
- Start the remote-client phase with sessions and terminals and direct connections to explicitly enrolled hosts reachable on the user's network or VPN. Project/worktree creation and host-specific settings-page proxying remain later capabilities.
- Let the host operator generate a short-lived, single-use pairing code from the host UI or the Remote host executable's `pair` subcommand; show the TLS certificate fingerprint for out-of-band verification. The client operator enters the host address, code, and fingerprint in the client UI. Use mutual TLS for direct client-to-host communication, with pairing establishing the host certificate identity and client credential. Store the client private key in the OS current-user personal certificate store, not browser storage.
- Make the communication protocol ready for a future configurable, self-hostable coordination/relay service. The relay may associate users, clients, and hosts and forward the client-to-host TLS connection, but must not terminate TLS or read the relayed communication. Implement direct connectivity first; the relay is not part of this phase.

## Rationale and consequences

The local agent gives the browser a stable local boundary for multiple hosts and future host-page proxying, while keeping host-owned state and authority separate. Host-console pairing provides an explicit enrollment action. End-to-end TLS lets a future relay forward an encrypted connection without becoming a trusted reader or requiring the browser to adopt a different host protocol.

Cross-platform certificate-store behavior must still be verified on Windows and macOS. Mobile-native packaging, making a laptop agent available to a phone browser, relay account model, and settings-page proxy design remain open. Direct reachability or a user VPN is required initially; arbitrary-network connectivity waits for relay support.

The host loads its configured PKCS#12 certificate into a temporary current-user key container on Windows because Schannel cannot use an ephemeral imported key for the TLS listener. Other platforms use an ephemeral key import. See [host startup](../../remote/src/Devkit.Remote/Program.cs).

## Alternatives considered

- **Browser connects directly to each host:** This preserves a simple server-hosted UI but leaves the browser to manage multiple origins and does not provide the intended local proxy boundary for future Devkit pages.
- **Make a relay mandatory immediately:** This supports hosts behind restrictive networks but adds a coordination service and deployment requirement before the direct multi-host client is established.
- **Defer relay constraints until relay implementation:** This could simplify the first protocol, but risks changing host identity and message framing later and could make the relay a trusted reader.

See the [remote companion requirements](../requirements/remote-companion.md) for phase scope and behavior.
