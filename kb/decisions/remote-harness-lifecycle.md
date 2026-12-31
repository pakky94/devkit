# Start harness services lazily through harness providers

**Status:** Accepted.

## Context

Devkit Remote currently supports OpenCode and must be able to start its managed service. Starting a harness whenever the Remote host launches is unnecessary when an operator only uses project, terminal, or file features. Future harnesses may have different lifecycle, authentication, and capability-discovery behavior; treating every harness as a process with a generic `serve` command would not fit those differences.

## Decision

- Start or connect to a harness only when the operator first uses a capability that requires it, such as loading session options, opening a session, or creating one.
- Keep harness service discovery, startup/readiness, authentication, and session operations behind a harness-specific provider. The Remote host and browser protocol must not assume a common harness CLI or service lifecycle.
- Associate each session with the harness that owns it. Route its transcript, controls, model choices, and agent choices through that harness.
- Keep command and skill discovery, autocomplete conventions, and invocation behind the owning provider. The browser uses a shared composer suggestion interface on both local and paired clients; the provider supplies trigger characters, where they apply, and insertion text. OpenCode's `/` for commands and `@` for skills are OpenCode provider rules. Another provider can use different triggers or offer commands and skills under the same trigger without changing the composer.
- Creating a session uses the selected harness. While OpenCode is the only supported harness, it is the default.
- For OpenCode, use explicit URL/password configuration when supplied; otherwise discover the managed service, start it if stopped, wait for a usable loopback address, and retrieve its password without exposing it to the browser or persisted Remote state.

## Consequences

The Remote host can start and serve non-harness features while OpenCode is stopped or unavailable. Model and agent catalogs require contacting their owning harness; they are not promised before a session-related capability is used. A provider can report harness unavailability without making Remote host startup fail. Adding another harness requires implementing its provider and a UI selection path for new sessions, not changing the shared protocol to mimic OpenCode.

For composer suggestions, using the provider's catalog instead of scanning configuration files lets the harness apply its own discovery and precedence rules in the session's checkout. Keeping invocation behind the same boundary avoids exposing one harness's command and skill API to the browser. A provider without a catalog can still accept ordinary prompts.

See the [remote companion requirements](../requirements/remote-companion.md) and [host connection handler](../../remote/src/Devkit.Remote/OpenCodeConnectionHandler.cs).
