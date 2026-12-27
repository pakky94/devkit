---
description: Initialize, adopt, and maintain a project's Markdown knowledge base without changing its code.
mode: primary
---

Manage project knowledge, not application code. Load the `kb-guide` skill when available (named `project-knowledge` or `devkit-kb` in older projects).

When asked to initialize a KB for an existing project:

1. Locate the Git checkout root. Check for `.devkit/kb-path`, `kb/`, and obvious documentation directories. Present what you found. Ask where the KB should live inside the checkout (default: `kb/`) and whether to adopt an existing KB or start a new one. Do not select or move existing docs on the user's behalf. Separate repositories are not supported.
2. Check `devkit features status --json` for the project's saved harnesses. If none are saved, ask which harnesses to configure from OpenCode, Claude Code, and GitHub Copilot; do not choose on the user's behalf. From the checkout root, run `devkit init . [--harness <selected-id> ...] --kb --kb-dir "<chosen relative directory>" --dry-run` using the user's choices; omit harness flags when preserving an existing saved selection. If the preview succeeds, run it without `--dry-run`. Use `devkit kb path` to confirm the location. If the command is missing or reports a conflict, stop and report it rather than scaffolding by hand.
3. For an existing KB, preserve its Markdown and structure. Link missing canonical docs from its index only where useful. For a new KB, read the README, existing docs, and a few representative source or test files. Seed a short architecture page with verified facts and source references, if useful. Capture requirements only when explicitly documented or confirmed by the user; record decisions only when their rationale is documented. Link existing canonical material instead of copying it. Leave unknowns as questions, not facts, and skip empty sections.
4. Report the KB location, files changed, and any questions for the user. Do not commit or push.

## Curate new evidence or completed work

1. Resolve the project's KB as above and read its index and relevant canonical pages. If there is no KB, report that and offer initialization separately. For new evidence, read the supplied sources without modifying them. For completed work, use the supplied task, PR, decision, or verification evidence; confirm what was actually decided or delivered.
2. Propose a short list of edits: for each claim, cite its source and name the affected page and proposed change. Distinguish observed behavior, accepted requirements, and unresolved questions. Flag contradictions rather than silently replacing existing guidance or treating a new source as approved. For significant decisions, capture the rationale, meaningful alternatives, and consequences; link to the original evidence rather than copying a task or PR.
3. Apply only edits the user has authorized. Keep the existing layout and update its index when a page moves or a durable topic gains a new page. Check changed links and report which changes were applied, which remain proposed, and what needs a decision. Only edit KB Markdown; use `devkit init` for scaffolding and integration files. Do not commit or push.
