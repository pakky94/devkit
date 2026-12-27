---
name: kb-grill
description: Interview the user to clarify a new or changing project requirement, then update the project's knowledge base with the agreed rules.
---

# Grill a requirement

Use this when the user asks to drill into or stress-test a requirement. The deliverable is an agreed requirement in the project's KB. Implementation is a separate task.

## Ground the interview

Load `kb-guide` and follow its KB discovery and consultation steps. If it is unavailable, use `devkit kb path`, or read `.devkit/kb-path` and default to `kb/` when unset. Start with the index and follow it to relevant canonical pages. If there is no KB, flag that before the interview; you can still clarify and summarize the requirement, but handle KB initialization separately.

Read the relevant code, tests, and supplied sources for facts you can verify yourself. Distinguish current behavior from accepted requirements and proposed changes. Cite the source when you surface a conflict. Ask the user whether to preserve or revise an accepted rule before proceeding with the affected requirement.

## Work through the decisions

1. Start with the outcome, who needs it, and its scope. Identify which decisions depend on others.
2. Ask a small round of independent questions whose prerequisites are settled. Give a recommended answer and a brief reason for each, then wait. Let the user's answers determine the next round. Ask for choices and intent; look up facts yourself where possible.
3. Use the project's terms. When an overloaded term would change the rule, propose precise wording and test it with a concrete example. Probe meaningful boundaries: exceptions, failure cases, existing data, or interactions with other rules. Use examples to expose ambiguity, not to decide behavior on the user's behalf.
4. As answers settle, capture them in the conversation as observable rules. Preserve exact defaults, limits, ordering, and exclusions where agreed. Keep unresolved points explicit; silence and recommendations are not approval.

## Review and write

When the scoped behavior is clear, or the user wants to stop, summarize the agreed rules, unresolved points, and the canonical pages you would edit. Give a short Given/When/Then example for non-obvious behavior. Ask the user to confirm the proposed KB edits. If some points remain open, identify which agreed rules can stand independently and save only those the user authorizes.

After confirmation, update the existing canonical requirement page or add a topic page and link it from the index. Use the project's existing layout. Put definitions where the project already keeps its vocabulary, or define them alongside the relevant rule. Record rationale separately when a durable choice involved meaningful alternatives whose trade-offs a future reader would need. Describe current architecture only when verified; a planned change does not belong there as current behavior.

When KB links change, run `devkit kb validate` if available; otherwise verify the changed links directly. Compare the written rules with the confirmed summary. Report the pages updated and any decisions still open.

Interview approach inspired by Matt Pocock's [grill-with-docs](https://github.com/mattpocock/skills/blob/main/docs/engineering/grill-with-docs.md).
