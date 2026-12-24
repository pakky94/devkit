---
name: ponytail-audit
description: Audit a codebase or subsystem for bugs, safety risks, realistic load failures, missing tests, slow paths, and code to simplify or remove. Use when asked to audit a repo or find bloat across it.
license: MIT
---

# Ponytail audit

Audit a codebase like the senior developer who just inherited it. Prioritize correctness, safety, expected load, tests, performance, and simplicity, in that order. Give a ranked report without changing code.

## Map the codebase first

- Audit the requested folder or package, or the whole repository if no scope is named.
- Read the README, deployment and build config, dependencies, tests, and main entry points: routes, handlers, jobs, or CLI commands.
- If the project has a KB, consult its relevant requirements and decisions before judging what counts as a bug. Surface any gap or conflict that affects the finding.
- Find the expected load and state what you assume. Trace the main flows from input through storage to output.
- Read high-impact paths in full: user input, money, auth, data writes, background jobs, and shared state. In a large repo, go deepest where a mistake costs most and say what you did not read.

## Look for

1. **Bugs:** wrong results, crashes, missed edge cases, inconsistent rules, and callers that disagree with what a function returns.
2. **Risks:** missing validation, unsafe handling of secrets or user input, and data loss from swallowed errors or writes in the wrong order. Focus on the impact and corrective change.
3. **Scale:** check-then-write races, work duplicated by every process, unbounded collections, a query per item, quadratic work on large inputs, and per-process state that should be shared.
4. **Missing tests:** risky paths with no focused test that fails if the behavior regresses.
5. **Performance:** significant slowdowns and repeated work on hot paths. Rank by impact at the expected load.
6. **Simplicity:** dead code, flags or config nobody uses, duplicative helpers, and wrappers or abstractions that serve no current purpose. Check for standard-library, platform, or existing project solutions. Split unrelated jobs only where doing so makes them easier to understand or test.

## Check before reporting

- Give every finding a concrete situation and consequence. Before calling something unused, search the whole tree, including tests, fixtures, config, and dynamic references.
- A documented shortcut with a known limit is a decision unless the expected use already crosses that limit or conflicts with an accepted requirement.
- Propose the smallest fix that works. Skip style preferences and vague concerns.

## Output

Start with `What this repo does:` in two or three sentences, including the expected load. Group findings under **Must fix**, **Should fix**, and **Nice to have**; omit empty groups. Number the findings across groups, most important first. Report at most 20 findings and say how many smaller ones you left out.

For each finding, give a short title and file and line reference, then explain **What this is**, **Problem**, **Fix**, and **If we skip it** in plain language.

End with a verdict, any meaningful amount of code or dependencies that could be removed, and what you did not read or could not run. If there are no findings, say so and summarize what you checked.

Adapted from [DietrichGebert/ponytail](https://github.com/DietrichGebert/ponytail/blob/c01848810e995f356b91dfcf5d1d24fa8c5dda67/skills/ponytail-audit/SKILL.md), under the [MIT license](../ponytail/LICENSE).
