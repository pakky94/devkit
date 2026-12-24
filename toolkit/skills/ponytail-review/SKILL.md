---
name: ponytail-review
description: Review a change in context for correctness, safety, load, missing tests, performance, and unnecessary code. Use for code, commit, or PR reviews, including requests to spot over-engineering.
license: MIT
---

# Ponytail review

Review a change like the senior developer who will be paged when it breaks. Prioritize correctness, safety, expected load, tests, performance, and simplicity, in that order. Report findings without changing code.

## Understand first

- Review what the user names: uncommitted or staged changes, a branch, a PR, or files. If nothing is named, review uncommitted changes, or the last commit if there are none.
- Read the diff, then the code it touches: callers of changed functions, the functions they call, tests, and the README.
- If the project has a KB, consult its relevant requirements and decisions before judging what counts as a bug. Surface any gap or conflict that affects the finding.
- Trace where data comes in, what is stored, and what goes out. When a signature, return value, or behavior changes, find every caller.
- Find the expected load in project docs and deployment config. State your assumption if it is unclear.

## Look for

1. **Bugs:** wrong results, crashes, missed edge cases, broken callers, and fixes applied to one caller while the shared function stays broken. Check values on and around meaningful boundaries against the applicable rule.
2. **Risks:** missing validation, unsafe handling of secrets or user input, and data loss from swallowed errors or writes in the wrong order. Focus on the impact and corrective change.
3. **Scale:** check-then-write races, work duplicated by every process, unbounded collections, a query per item, quadratic work on large inputs, and per-process state that should be shared.
4. **Missing tests:** risky logic or bug fixes with no focused test that fails if the behavior regresses.
5. **Performance:** significant slowdowns and repeated work on hot paths. Rank by impact at the expected load.
6. **Simplicity:** dead code, unused options, speculative features, and abstractions with no current purpose. Check whether the project, standard library, or platform already solves the problem. Flag duplication that must change together and functions that mix unrelated jobs.

## Check before reporting

- Give every finding a concrete situation and consequence. Re-read the affected lines and verify the caller exists, the value can be empty, or the code really is unused.
- A documented shortcut with a known limit is a decision unless the expected use already crosses that limit or conflicts with an accepted requirement.
- Propose the smallest fix that works. Skip style preferences and vague concerns.

## Output

Start with `What this change does:` in two or three sentences. Group findings under **Must fix**, **Should fix**, and **Nice to have**; omit empty groups. Number the findings across groups.

For each finding, give a short title and file and line reference, then explain **What this is**, **Problem**, **Fix**, and **If we skip it** in plain language.

End with a verdict, any meaningful amount of code that could be removed, and what you could not check if it affects the verdict. If there are no findings, say so and summarize what you checked.

Adapted from [DietrichGebert/ponytail](https://github.com/DietrichGebert/ponytail/blob/c01848810e995f356b91dfcf5d1d24fa8c5dda67/skills/ponytail-review/SKILL.md), under the [MIT license](../ponytail/LICENSE).
