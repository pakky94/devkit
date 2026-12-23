---
name: devkit-kb
description: Consult and maintain project requirements, architecture, and decisions when planning or changing the project.
---

1. Run `devkit kb path` to find the KB directory relative to the project root. Without the CLI, read `.devkit/kb-path` or use `kb/` if the setting is absent. Start with the KB's `README.md`. Find relevant pages with `devkit kb search "phrase"` or search the Markdown files directly. Read the matching pages and linked canonical docs before changing behavior or design.
2. If the task conflicts with accepted requirements or decisions, surface the conflict. Don't treat an assumption, current implementation, or open question as an approved requirement.
3. Before finishing, update existing canonical pages when durable requirements or architecture changed. Record significant choices in the KB's `decisions/` directory with context, status, outcome, rationale, and consequences. Link superseded decisions instead of rewriting their history.
4. Don't log routine refactors or duplicate facts already documented elsewhere. Report any knowledge files changed with the rest of the work.
