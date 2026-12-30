---
name: kb-wayfinder
description: Plan a multi-session effort with a map of decision tickets in the project's Markdown KB tracker.
disable-model-invocation: true
---

# Wayfind across sessions

Use this only when asked. Wayfinding resolves questions about what to build or how to approach it. Use `kb-grill` alone if the decisions fit in one session, or `kb-to-tickets` if the work is already agreed. Keep implementation out of the map; disposable prototypes are for answering a question.

## Start a map

1. Use `kb-guide` to locate the configured KB and read the index, relevant canonical pages, and `tickets/README.md` if present. Check for an existing map before creating another.
2. Agree on the destination and what's out of scope with the user. Sweep across the effort for decisions before going deep on any one question. If the route is already clear, skip the map and report the handoff.
3. Use a dedicated folder such as `tickets/wayfinding/report-import/`. Its `README.md` is the map. Give it sections for **Destination**, **Decisions so far** (short summaries with links to resolved tickets), **Not yet specified** (in-scope questions you can't yet state precisely), and **Out of scope**.
4. Create one ticket for each question you can state precisely, even if it is blocked. Use stable filenames and link only real blockers via `blocked_by` paths relative to the ticket. Do not turn vague questions or slices of implementation into decision tickets. Leave vague questions in **Not yet specified** until they sharpen.

## Continue a map

1. Open the map's `README.md` and the tickets relevant to the user's request. Run `devkit kb tickets ready --under <map-folder>` with the folder relative to `tickets/`. Use the user's assigned ticket or agree on what to work on. An `in-progress` ticket can be resumed when the user asks. Report dependency errors that affect the work.
2. Set `status: in-progress` when starting a ticket and refresh `updated` on edits. Work according to its type:
   - **Grilling:** Use `kb-grill` to investigate and settle the question with the user. Record only the decision they confirm.
   - **Research:** Investigate the factual question and record findings, sources, and any uncertainty in the ticket. Leave any judgment based on the findings to the decision it informs.
   - **Prototype:** Agree on what the experiment should show. In an existing project, favor a throwaway branch based on that project. Shortcuts, mocked data, and non-production code are fine; a separate artifact is also fine. The user manages prototype branches and worktrees. Link to the branch or artifact from the ticket; for a local-only branch, record its exact ref and commit. Bring the findings back to the ticket and wait for the user to confirm the decision before closing it.
3. Write confirmed durable requirements and decisions to the canonical KB as soon as they're agreed, following `kb-guide`, and link to those pages from the ticket. Record the resolution or findings in the ticket, mark it `done`, and keep it at its existing path. Reread the shared map before editing it to preserve changes from other sessions, then add a short linked summary under **Decisions so far**.
4. Revisit **Not yet specified**. When an answer makes a question precise, create its ticket and remove the matching note. Run the scoped ready command again to check blockers and `devkit kb validate` to check new links.
5. An empty ready list does not mean the map is finished: check for unfinished tickets, blocked work, and unresolved questions. When the route is clear, hand off the agreed plan with links to the map and canonical KB. Offer `kb-to-tickets` as the separate next step for planning implementation.

Users may assign different ready tickets to parallel sessions or explicitly ask a coordinator to delegate. Don't delegate automatically or impose a fixed number of tickets per session. Status is shared Markdown, so coordinate with the user if ticket ownership, concurrent edits, or worktree boundaries are unclear. If a manual prerequisite is missing, note it on the affected ticket and tell the user what is needed.

## Ticket example

```markdown
---
status: open
created: 2026-12-30
updated: 2026-12-30
type: prototype
blocked_by:
  - inspect-sample-export.md
---

# How should the import preview show ambiguous rows?

## Question

Which preview lets users notice and correct ambiguous rows before importing?
```

Use `grilling`, `research`, or `prototype` as the ticket type. Set both dates when creating the ticket, keep `created` fixed, and omit `blocked_by` when there are no blockers.

Inspired by Matt Pocock's [wayfinder](https://github.com/mattpocock/skills/blob/main/skills/engineering/wayfinder/SKILL.md).
