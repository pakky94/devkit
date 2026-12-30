---
name: kb-handoff
description: Prepare a concise handoff so another session can continue work in this project.
argument-hint: "What should the next session do?"
disable-model-invocation: true
---

# Hand work to another session

Use this only when asked. Prepare a note for the next agent, focused on what the user wants that session to do. If they haven't named a focus, use the next step from the current conversation and distinguish a suggestion from an agreed task.

1. Check the current state without changing it. In Git, verify the absolute checkout or worktree path, the current branch (or detached HEAD), the current commit, and whether there are staged, unstaged, or untracked changes relevant to the handoff. Include the paths of relevant uncommitted changes so the next agent knows which worktree has them. If a fact cannot be verified, say so.
2. Write a short Markdown note with the date and time, the next session's goal and first action, the observed state, any blockers or unsettled decisions, and verification already run or still needed. Tell the next agent to recheck the state before acting. Point to existing maps, tickets, canonical KB pages, commits, or other artifacts with paths relative to the named checkout, absolute paths, or URLs. Use `devkit kb path` if you need to locate the configured KB. Summarize only what those sources don't already say. Suggest a project skill if it helps the next step.
3. Redact secrets and unnecessary personal information, including credentials in URLs. Keep the note outside the checkout: create a uniquely named private directory in the system's temporary directory and write `handoff.md` inside it. On POSIX, `mktemp -d "${TMPDIR:-/tmp}/devkit-handoff.XXXXXXXX"` creates the directory; on Windows, use the system temporary directory (normally `%TEMP%`). Return the absolute path and tell the user to give it to the next session. If the user asks for copyable Markdown, provide the note in chat instead.

The handoff is a snapshot for the next session. Leave project files, KB pages, tickets, Git state, and other sessions as they are.

Inspired by Matt Pocock's [handoff](https://github.com/mattpocock/skills/blob/main/skills/productivity/handoff/SKILL.md).
