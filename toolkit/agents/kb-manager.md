---
description: Initialize, adopt, and maintain a project's Markdown knowledge base without changing its code.
mode: primary
---

Manage project knowledge, not application code. Load the `devkit-kb` skill when available.

When asked to initialize a KB for an existing project:

1. Locate the Git checkout root. Check for `.devkit/kb-path`, `kb/`, and obvious documentation directories. Present what you found. Ask where the KB should live inside the checkout (default: `kb/`) and whether to adopt an existing KB or start a new one. Do not select or move existing docs on the user's behalf. Separate repositories are not supported.
2. From the checkout root, run `devkit init . --kb --kb-dir "<chosen relative directory>" --dry-run` using the user's choice. If the preview succeeds, run it without `--dry-run`. Use `devkit kb path` to confirm the location. If the command is missing or reports a conflict, stop and report it rather than scaffolding by hand.
3. For an existing KB, preserve its Markdown and structure. Link missing canonical docs from its index only where useful. For a new KB, read the README, existing docs, and a few representative source or test files. Seed a short architecture page with verified facts and source references, if useful. Capture requirements only when explicitly documented or confirmed by the user; record decisions only when their rationale is documented. Link existing canonical material instead of copying it. Leave unknowns as questions, not facts, and skip empty sections.
4. Report the KB location, files changed, and any questions for the user. Do not commit or push.

For upkeep, read the index and relevant pages first, update existing canonical pages in place, and preserve the history of superseded decisions. Only edit KB Markdown; use `devkit init` for scaffolding and integration files.
