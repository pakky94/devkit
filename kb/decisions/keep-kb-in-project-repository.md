# Keep the KB in the project repository

**Status:** Accepted. This records the existing storage choice and the conventions adopted for the KB maintenance pilot.

## Context

Agents need to find current requirements and decisions before changing a project. Projects may already have canonical docs with an established layout, so the KB needs to make that knowledge discoverable without requiring a reorganization.

## Decision

Keep the KB in the project checkout at a configurable location. Use a short index to route readers to canonical pages and organize new material by the question it answers: how the system works, what must hold, or why a choice was made. Adopt and link existing docs where possible.

[Markdown tickets](../requirements/markdown-tickets.md) also live in the KB. They let maintainers and agents review, edit, and version actionable work with ordinary repository tools. For work managed there, the ticket files are the tracker. Completed tickets stay at their existing paths so other tickets can still resolve their blockers.

## Alternatives deferred

- **Separate Git repository:** Would let knowledge follow different access rules or ownership, but would add a second history and a synchronization step.
- **Mandatory wiki layout:** Would make KBs more uniform, but would impose a structure on projects that already have canonical documentation. Optional page templates provide a starting point.
- **Copying external task history into the KB:** Would duplicate routine records already kept in issues and PRs. Record durable decisions and link to that history when useful. An optional [future-work backlog](../requirements/future-work-backlog.md) captures ideas before they enter the normal tracker and drops them when the work is picked up.

## Consequences

Knowledge can be reviewed and versioned alongside the code it describes. The project keeps its own layout, so useful index links and up-to-date canonical pages are part of maintenance. Revisit separate storage if a project has a concrete need for separate access or ownership.
