# Requirement discovery

## Install the interview skill with the KB

`devkit init --kb` installs `kb-grill` as managed project guidance for new and existing KB installations. On a project with no saved harness selection, pass one or more `--harness` flags; otherwise init reuses the saved selection. `devkit update` refreshes installed copies under the usual managed-asset rules.

**Scenario:** Given a project with an existing KB installation, a saved OpenCode selection, and no `kb-grill` file, rerunning `devkit init . --kb` installs and tracks the skill while preserving the project's KB pages.

## Confirm requirements before writing them

[`kb-grill`](../../toolkit/skills/kb-grill/SKILL.md) checks the project's accepted rules and current behavior before asking the user to settle a new or changing requirement. It writes user-confirmed, verifiable rules into the existing canonical KB structure.

**Scenario:** Given a proposed requirement that contradicts an accepted rule, the skill surfaces the conflict and asks which rule should hold. It leaves the canonical rule in place until the user resolves the conflict and confirms the proposed edit.
