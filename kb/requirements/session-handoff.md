# Session handoff

## Install with the KB

`devkit init --kb` installs [`kb-handoff`](../../toolkit/skills/kb-handoff/SKILL.md) as managed project guidance for the selected harnesses. Rerun init with `--kb` to add it to an existing project. The skill runs only when explicitly requested.

## Write a snapshot for the next session

The handoff focuses on what the user wants the next session to do. It records when it was written, the checkout or worktree, branch and commit, relevant uncommitted changes, the next action, blockers, and verification done or still needed. It references relevant maps, tickets, canonical KB pages, or other artifacts in place and tells the receiving agent to verify any state that may have changed.

By default, the skill writes a redacted Markdown note to a unique location in the machine's temporary directory, outside the project, and returns its absolute path for another local session. On explicit request it can return copyable Markdown in chat instead. Creating a handoff doesn't change project files or start the receiving session.

**Scenario:** Given a ticket is partly implemented in a worktree and a test has not run, when the user requests a handoff to finish that ticket, the note identifies the worktree and relevant changes, points to the ticket, and records the pending test.
