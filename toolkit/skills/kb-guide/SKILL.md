---
name: kb-guide
description: Consult and maintain project requirements, architecture, and decisions when planning or changing the project.
---

## Consult before planning

1. Run `devkit kb path` to find the KB directory relative to the project root. Without the CLI, read `.devkit/kb-path` or use `kb/` if the setting is absent.
2. Start with the KB's `README.md` or existing index. Check any linked project-wide constraints, then read the pages and canonical sources relevant to the task. Use `devkit kb search "phrase"` or search the Markdown directly when the index is incomplete. If a full phrase misses, try a short domain term or synonym.
3. Use the applicable requirements and constraints in your plan or answer. Cite the pages you actually read and flag gaps that affect the task. Surface conflicts with accepted requirements or decisions before proceeding with the affected change. Current code, examples, and open questions are not approved requirements. Consultation is read-only.

## Capture future work when asked

- Add a future-work idea to the project's KB only when the user explicitly asks to capture or save it. A passing mention of an idea is not a request to add it.
- If the KB has a backlog, append the idea there using a concise title and brief context. If it does not, use the project's existing layout; by default, create `backlog.md` in the KB and link it from the index. Keep this optional and lightweight—do not add required priority, dependency, or acceptance-criteria fields.
- Do not review the backlog during unrelated planning. When an item is picked up, promote its actionable work to the project's normal tracker or workflow and remove the backlog entry. Do not retain completed items as backlog status history.

## Maintain the canonical pages

- **Architecture — how the system works today.** Start with a short overview of boundaries, responsibilities, key flows, and constraints. Link to evidence in source or tests and add subsystem pages when they are useful on their own.
- **Requirements — what must hold.** Group related rules by capability. Give each rule a descriptive heading and state what can be verified. For non-obvious behavior, add a short Given/When/Then scenario or link to a verification test.
- **Decisions — why a durable choice was made.** Use one record per significant decision. Include context, status, chosen option and rationale, meaningful alternatives, and consequences. Link to the affected current pages. If superseded, link the old record to its replacement and update the current pages.

Use the project's existing layout and link to canonical docs rather than copying them. Keep the index short, with descriptive links to durable topics. Split a page when sections answer different questions or change independently; keep rules, exceptions, and verification together.

Before finishing a change, update existing canonical pages when durable requirements or architecture actually changed. Preserve the rationale for significant choices; leave routine task history in issues and PRs. When KB links change, run `devkit kb validate` if available; otherwise verify the changed links directly. Report any KB edits or unresolved knowledge gaps.
