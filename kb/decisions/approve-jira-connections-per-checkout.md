# Require checkout approval for Jira connections

**Status:** Accepted for Jira MCP v1.

## Context

A consultant may work with multiple clients' Jira instances, and one checkout may need issues from more than one instance. The same issue key can exist on different servers. A user should be able to reuse a saved connection without automatically exposing it to every checkout.

## Decision

Save named Jira connections at the Devkit user level. Require explicit user approval for each connection a checkout can use, and share those approvals across its linked worktrees. A repository can declare which connections it expects, but only the user's approval grants access. When more than one connection is approved, require each Jira read to name the connection.

Keep approvals when a PAT is rotated for the same server and Jira account. A replacement server or account can expose a different set of issues, so it requires fresh checkout approval even if the connection name stays the same.

## Alternatives and consequences

- **Global default with a project override:** This follows the [OfficeIMO setup](curate-mcp-integrations.md) and saves a setup step, but would expose a default Jira connection in checkouts where the user never selected it.
- **One connection per checkout:** This simplifies tool calls, but cannot support a project with tickets in two instances. Named selection lets an agent address either instance without guessing from the issue key.
- **Trust repository declarations:** This would make setup more automatic for fresh clones, but would let repository content determine which of the user's saved connections an agent can use. Explicit approval adds a setup step for each clone and keeps that choice with the user.

See the [Jira MCP requirements](../requirements/jira-mcp.md) for the agreed behavior.
