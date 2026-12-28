# Evaluate Jint for code-mode MCP

**Status:** Accepted for the first spike.

## Context

Agents need a way to compose calls to MCP tools without gaining arbitrary access to servers or host resources. Devkit's existing MCP integrations are named and opt-in, and tools such as OfficeIMO and Jira have different side-effect and authorization behavior. A code-mode layer must preserve those boundaries while limiting script execution time.

## Decision

Build the first code-mode runtime spike with Jint 4.19.0, the .NET JavaScript engine. The spike will evaluate the integration and sandbox boundary; selecting Jint for evaluation does not establish that the implementation is production-ready or secure.

Code-mode initially targets OpenCode. Project setup distinguishes MCP servers configured for direct use, code-mode use, both, or neither. Scripts discover and invoke only code-mode-enabled servers and tools, cannot connect to arbitrary servers, and receive no direct filesystem, network, process, or other host APIs. Exposed tools retain their existing behavior and authorization.

The script API provides compact, filterable tool discovery, server-scoped convenience methods, and bounded captured `console.log` output while retaining the exact-name `tools.call` API. Scripts remain synchronous; the wrapper does not imply support for JavaScript promises or `await`.

OpenCode exposes Devkit's gateway as a direct MCP tool. Setting `codemode: false` on that registration avoids nesting a Devkit script inside OpenCode's JavaScript runtime and leaves OpenCode's own Code Mode available for other servers.

The runtime uses a 300-second default timeout and enforces a 3,600-second hard maximum, including when a call requests a timeout. The spike also applies limits to script length, MCP calls, serialized input/output, Jint memory, and statement execution; these additional bounds are prototype safeguards to evaluate, not separately approved product limits.

## Alternatives considered

- **Choose another JavaScript engine before prototyping:** Deferred. A Jint spike is a concrete way to evaluate feasibility in Devkit's .NET environment before comparing alternatives.
- **Expose arbitrary network or host APIs:** Rejected for the initial scope because it would bypass the configured MCP exposure boundary.
- **Treat code-mode as a production sandbox by choice of engine alone:** Rejected. Security depends on the APIs exposed and the enforcement of execution limits, not solely on the engine.

## Consequences

The first spike can test MCP discovery/call composition and timeout behavior while keeping the API surface narrow. Before production use, the project must assess the resulting host boundary and runtime behavior; the decision may be revisited if Jint cannot enforce the required constraints. See the [code-mode requirements](../requirements/mcp-integrations.md#compose-mcp-calls-with-code-mode).
