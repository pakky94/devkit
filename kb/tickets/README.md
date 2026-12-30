# Tickets

Use this folder for actionable work. Use `kb-to-tickets` to propose tickets from a plan, requirement, conversation, or standalone task, and review the breakdown before the agent writes any ticket files.

Keep one Markdown file per ticket. Standalone tickets can live here; use feature or epic subfolders when grouping makes work easier to find. A `README.md` in any folder can describe the work there.

For planning across sessions, ask for `kb-wayfinder`. Each map uses its own folder and `README.md`; its decision tickets state questions to resolve before implementation.

## Create a ticket

Use a descriptive filename and copy this example into a new file. Replace the sample dates with the creation date (`YYYY-MM-DD`). Give the ticket a title, an outcome, and acceptance criteria that can be verified.

```markdown
---
status: open
created: 2026-12-30
updated: 2026-12-30
---

# Export reports

Users can download their report in the chosen format.

## Acceptance criteria

- [ ] A downloaded report contains the rows shown in the report view.
```

If work must wait for another ticket, add a `blocked_by` list in the front matter. Use paths relative to this ticket file, for example `blocked_by: [../shared/choose-format.md]`. Link to requirements or related context in the ticket body.

## Find and update work

Run `devkit kb tickets ready` to list open tickets whose blockers are all done. Add `--under <subfolder>` to list only tickets in a map or feature folder, using a path relative to `tickets/`. Set `status` to `in-progress` when work starts and `done` when it is complete. Refresh `updated` when changing the ticket and keep `created` fixed. Keep completed tickets at their existing paths so dependents can still find them.
