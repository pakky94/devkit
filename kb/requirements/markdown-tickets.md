# Markdown tickets

## Provide a tracker with the KB

`devkit init --kb` installs `kb-to-tickets` as managed guidance for the selected harnesses alongside `kb-grill`. The tracker is available by default with the KB and needs no separate setup. V1 supports only Markdown; Jira and GitHub integrations are future work.

Ticket files are project-owned Markdown under `tickets/` in the configured KB directory. `devkit init --kb` creates a [starter guide](../../toolkit/templates/kb/tickets/README.md) at `tickets/README.md` if missing, including when rerun on an existing KB. Each file holds one ticket. Projects can nest folders to any depth: a standalone task can sit directly in `tickets/`, a feature folder can group several tickets, and an epic folder can group several features. `README.md` files at any level are supporting pages rather than tickets. All other Markdown files in the tree are treated as tickets. KB setup, updates, and removal preserve existing project-owned tracker files.

The [future-work backlog](future-work-backlog.md) still captures ideas that are not ready for the tracker. Move an idea into the normal work tracker or workflow and remove its backlog entry when it is picked up.

## Review the breakdown before writing tickets

`kb-to-tickets` accepts actionable work from a plan, conversation, KB requirement, or standalone request. It proposes one or more independently verifiable slices with their blocking dependencies. For each slice, show its title, what it delivers, and which tickets must finish before it can start. Write files only after the user approves the breakdown.

Each ticket has a level-one heading for its title. Implementation tickets describe an outcome and acceptance criteria; [wayfinding tickets](kb-wayfinder.md) state a question to resolve. Link to the relevant canonical KB pages where applicable. Those links provide context and do not count as blockers.

## Record status and blockers in YAML front matter

Each ticket has a `status` of `open`, `in-progress`, or `done`. The optional `blocked_by` list contains paths relative to the ticket file and defaults to an empty list. Each path must resolve to another ticket in the same `tickets/` tree, following the filesystem's filename casing rules. Use the front matter as the source of truth for dependencies; links in the Markdown body have no effect on readiness. Keep completed tickets at their existing paths so dependent tickets can still resolve them.

New tickets created by `kb-to-tickets` include `created` and `updated` dates in `YYYY-MM-DD` format. Both start at the creation date. Keep `created` fixed and refresh `updated` when the ticket changes. The ready list does not require or use either date.

```markdown
---
status: open
created: 2026-12-30
updated: 2026-12-30
blocked_by:
  - ../shared/choose-format.md
---

# Export reports

Users can download their report in the chosen format.

- [ ] A downloaded report contains the rows shown in the report view.
```

## List ready work without changing tickets

`devkit kb tickets ready` recursively lists open tickets whose blockers are all done, including both implementation and wayfinding tickets. Each result shows the checkout-relative path and title. Sort results by path. A KB without a `tickets/` directory has no ready work. Maintainers and agents create and update tickets by editing Markdown.

Report malformed tickets, invalid blocker references, and dependency cycles with the affected paths and exit nonzero. Omit affected tickets from the ready list while still listing unrelated ready work.

**Scenario:** Given `tickets/reporting/export-reports.md` is open and depends on `../shared/choose-format.md`, it appears in the list once `choose-format.md` is done. If `choose-format.md` is missing, the command reports the broken reference, omits the export ticket, and still lists unrelated ready tickets.

## Scope the ready list to a ticket subfolder

`devkit kb tickets ready --under <subfolder>` accepts a path relative to `tickets/` and lists ready tickets only from that subtree. Validate tickets in the selected subtree and follow their blocker chains even outside it. Report errors in the subtree and in any external blockers it depends on, exit nonzero, and still list unaffected ready tickets in the subtree. Errors in unrelated tickets outside the subtree do not affect the filtered query. Without `--under`, check the whole tracker.

**Scenario:** Given a ticket under `wayfinding/report-import/` depends on a ticket under `shared/`, `devkit kb tickets ready --under wayfinding/report-import` lists the decision ticket once the shared blocker is done. If the shared blocker is missing, report the error and omit the decision ticket. A broken dependency in another map that the selected map does not depend on does not fail the filtered query.
