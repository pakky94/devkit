# Wayfinding

## Plan an effort across sessions

`devkit init --kb` installs [`kb-wayfinder`](../../toolkit/skills/kb-wayfinder/SKILL.md) as managed guidance for the selected harnesses. Invoke it explicitly for an effort whose destination can be agreed but whose route needs more than one session to work out. Use [`kb-grill`](requirement-discovery.md) for a requirement that can be settled in one session. Agree on the destination and scope before creating a map. If the route is already clear, skip the map.

Store each map in a `README.md` in its own folder under the configured KB's `tickets/` tree, for example `tickets/wayfinding/report-import/README.md`. Record the destination, an index of resolved decisions with links, in-scope questions that cannot yet be framed precisely, and what is out of scope. Use separate Markdown tickets for questions that can be stated precisely, even if they are blocked. As answers sharpen a question, move it from the map's unresolved notes into a ticket.

Decision tickets use the [Markdown tracker's](markdown-tickets.md) normal statuses and blocker paths. Use `devkit kb tickets ready --under <map-folder>` to find ready tickets for a map. When the route is clear, hand off the agreed plan. Use `kb-to-tickets` separately to propose implementation slices for review.

## Resolve decision tickets

- **Grilling:** Use `kb-grill` to resolve a question with the user. Record the decision only after the user confirms it.
- **Research:** Investigate a factual question that informs or unblocks a decision. Record the findings and their sources on the ticket.
- **Prototype:** Build a disposable experiment for a question that benefits from something concrete to review. In an existing project, favor a throwaway branch based on that project. Shortcuts, mocked data, and non-production code are acceptable, and a separate artifact is also an option. Link to the branch or artifact from the ticket. Close the ticket only after the user confirms the decision.

Write confirmed durable requirements and decisions to the canonical KB as they are agreed, and link to those pages from the ticket. The map summarizes and links to the resolved ticket. Manual prerequisite tasks are outside the first release.

## Let users coordinate parallel work

Users can assign different ready tickets to separate sessions or explicitly ask a coordinator to delegate. Wayfinding imposes no fixed limit on active sessions or tickets per session and does not delegate automatically. Status changes use ordinary Markdown edits; the workflow provides no ticket locks or synchronization across worktrees. Users manage prototype branches and worktrees and bring the findings back to the ticket.

**Scenario:** Given a research ticket and a prototype ticket are both ready, the user can give them to separate sessions. The prototype can run in a separate worktree. Its ticket links to the throwaway branch, and the confirmed decision is recorded in the canonical KB when agreed, even while the research ticket is still in progress.
