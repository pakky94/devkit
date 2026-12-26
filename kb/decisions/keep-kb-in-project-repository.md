# Keep the KB in the project repository

**Status:** Accepted. This records the existing storage choice and the conventions adopted for the KB maintenance pilot.

## Context

Agents need to find current requirements and decisions before changing a project. Projects may already have canonical docs with an established layout, so the KB needs to make that knowledge discoverable without requiring a reorganization.

## Decision

Keep the KB in the project checkout at a configurable location. Use a short index to route readers to canonical pages and organize new material by the question it answers: how the system works, what must hold, or why a choice was made. Adopt and link existing docs where possible.

## Alternatives deferred

- **Separate Git repository:** Would let knowledge follow different access rules or ownership, but would add a second history and a synchronization step.
- **Mandatory wiki layout:** Would make KBs more uniform, but would impose a structure on projects that already have canonical documentation. Optional page templates provide a starting point.
- **Per-task archive:** Would collect task history in the KB, but would duplicate routine records already kept in issues and PRs. Record durable decisions and link to that history when useful. This does not preclude an optional, lightweight [future-work backlog](../requirements/future-work-backlog.md) for ideas not yet ready for the normal tracker; that backlog is not an archive and picked-up work leaves it.

## Consequences

Knowledge can be reviewed and versioned alongside the code it describes. The project keeps its own layout, so useful index links and up-to-date canonical pages are part of maintenance. Revisit separate storage if a project has a concrete need for separate access or ownership.
