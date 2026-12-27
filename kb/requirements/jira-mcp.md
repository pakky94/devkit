# Jira MCP

## Ship the Jira server with Devkit

Devkit maintains the Jira MCP server in this repository and delivers it through the normal Devkit install and update flow. Users opt in to the named `jira` integration, and each selected harness starts it locally without a separate server install. OpenCode uses its project configuration; Claude Code and GitHub Copilot use `.mcp.json` and the `devkit mcp serve jira` launcher command.

Registration in OpenCode's user configuration is the recommended global setup and still requires explicit checkout approval. A project registration installed through standalone `devkit mcp install jira` contains the machine's Devkit executable path. Devkit refuses to add or update it in tracked OpenCode configuration. Project registration through `devkit init` for Claude Code or GitHub Copilot uses the launcher command rather than embedding that executable path.

Project MCP update uses the saved harness selection and errors if one is not present. After a standalone project install, initialize the selection with `devkit init . --harness opencode` before running `devkit mcp update jira`.

## Read issues from self-hosted Jira

The first release supports self-hosted Jira with personal access token (PAT) authentication. The server exposes paginated JQL search, issue lookup by key with the issue description, and comment reads. Jira enforces the account's permissions. The MCP exposes no Jira write tools.

JQL search sends queries in the URL and accepts up to 8,000 characters before encoding. Jira or a reverse proxy may impose a lower URL length limit; users can shorten or split queries that exceed it.

## Approve named connections per checkout

A Devkit user can save multiple named Jira connections. Each connection has its own Jira base URL and PAT. A checkout can use zero, one, or several of those connections. The user explicitly approves each connection for the checkout, and linked worktrees of the same clone share those approvals. A repository may declare expected connection names, but a declaration does not grant access. A globally saved connection is available to select; there is no global fallback for a checkout with no approval.

An unreadable or malformed `.devkit/jira-connections.json` produces a warning and no suggested names. It does not block browser setup, checkout approval changes, or inspection of saved approvals.

Approval applies to the saved Jira server and account. Replacing a PAT for the same account at the same address keeps existing approvals. Changing the address or account clears the old approvals; reopen setup to approve the replacement connection in each checkout. Settings saved before account verification require verification and fresh approval. Users can verify a saved PAT at the original address.

With one approved connection, a tool call can omit the connection name. With several approved connections, every Jira read call must name one of them. A failed connection never causes a request to switch to another connection.

**Scenario:** Given a checkout approved for `client-a` and `client-b`, when an agent requests `OPS-42` without naming a connection, the tool asks it to choose. If it chooses `client-b` and that PAT has expired, the call reports the failure without querying `client-a`.

## Review setup and enter the PAT in a browser

The agent can draft non-secret settings, including the connection name, base URL, and checkout selection. Devkit opens a browser form with those settings prefilled on the same machine as OpenCode. The user reviews the destination, enters the PAT, and explicitly chooses **Test and save**. Before that action, the draft sends no Jira requests and grants no checkout access. The agent receives the outcome without the credential. Changing a saved base URL requires fresh user approval and PAT entry; Devkit does not reuse the saved PAT at the new address.

Devkit stores PATs in the OS credential store. PATs never pass through model-visible setup, MCP arguments or results, CLI arguments, project files, or logs. Protecting PATs from an agent with unrestricted shell access is outside the first release.

**Scenario:** Given a saved connection and a draft that changes its base URL, when the agent opens setup, the browser shows the proposed address. The draft cannot use the saved PAT against that address, and dismissing the form leaves the saved connection and checkout approvals unchanged.

## Deferred and open

Jira Cloud and browser setup for remote OpenCode hosts are deferred. The exact self-hosted Jira versions to verify and the supported OS credential stores remain open for implementation.

See the [checkout approval decision](../decisions/approve-jira-connections-per-checkout.md) for the rationale.
