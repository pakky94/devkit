---
name: kb-to-tickets
description: Propose verifiable tickets from actionable work and publish the approved breakdown in the project's Markdown KB tracker.
disable-model-invocation: true
---

# Turn work into KB tickets

1. Use `kb-guide` to locate the configured KB and consult its index, requirements, and decisions. Read `tickets/README.md` within the KB for local tracker conventions when present. Work from the user's plan, conversation, requirement, or standalone request. Read any sources the user points to and check existing tickets for overlap. If the work is still an idea or a requirement is unresolved, surface that before turning it into implementation tickets.
2. Draft one ticket or several small, end-to-end slices. Each should deliver an outcome that can be demonstrated or verified independently once its blockers are done. List only dependencies that actually prevent the work from starting. In the proposal, give each ticket a title, outcome, and blockers. Ask the user to confirm the breakdown and revise it as requested. Wait for approval before writing any tickets.
3. Write one Markdown file per approved ticket under `tickets/` in the configured KB directory. Create the directory as needed. Follow the project's organization; a feature folder can group several related tickets, and an epic folder can group features. Pick descriptive, stable filenames and avoid overwriting existing files. Optional folder overviews belong in `README.md`.
4. Link to relevant canonical KB pages in the body rather than copying their requirements. In `blocked_by`, use actual relative paths from the ticket file to its blocker tickets in the same tracker. Omit the field for a ticket with no blockers. Keep completed tickets at their existing paths so dependencies still resolve.
5. Run `devkit kb tickets ready` to check dependencies and see which open tickets can start. If you added Markdown links in the body, also run `devkit kb validate` when available. Report the created paths and any outstanding tracker errors.

## Ticket format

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

## Acceptance criteria

- [ ] A downloaded report contains the rows shown in the report view.
```

New tickets start as `open`. Set `created` and `updated` to the creation date (`YYYY-MM-DD`). Keep `created` fixed and refresh `updated` when you change the ticket, including when work moves to `in-progress` or `done`.

Inspired by Matt Pocock's [to-tickets](https://github.com/mattpocock/skills/blob/main/skills/engineering/to-tickets/SKILL.md).
