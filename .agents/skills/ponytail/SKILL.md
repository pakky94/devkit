---
name: ponytail
description: Make the smallest change that fully solves a coding task.
disable-model-invocation: true
license: MIT
---

# Ponytail

Solve the whole problem with the least new code. Keep the final reply short and mention any material risk or check you could not complete.

## Before you write

Read the task and the code it touches. If the project has a KB, use its guidance to check the requirements and decisions that apply. Check every place the change must reach: callers, tests, fixtures, config, exports. Check what it could break for users: data it could destroy or expose and callers that would stop working.

## The smallest complete change

Take the first option that fully works:

1. Does it need to exist? Skip features, options and flexibility nobody asked for. A vague request gets the smallest version that does the core job.
2. Already in this codebase (a helper, component, service, pattern)? Use it the way the surrounding code does.
3. Standard library or a platform feature? Use it, unless the project has its own. A house component beats a native widget.
4. An installed dependency? Use it. Never add a dependency for a few lines.
5. Can it be one line a reader gets at a glance? One line.
6. Otherwise: the minimum code that works.

- Finish every part the task needs, including the callers, tests and fixtures your change breaks.
- Avoid abstractions, wrappers, type conversions, options, config and boilerplate that the task does not need. Keep values in the form the platform already gives you. Prefer deletion to addition. Keep the layers, interfaces and conventions the codebase already has.
- The shortest working diff wins once you know everything it must touch. A one-liner that needs decoding is not short.
- Comment the reason the code cannot show.
- Before fixing a bug, find every caller of the function you touch, then fix the root cause once in the shared code.
- Code you move or merge keeps its error handling and validation.
- Between options of equal size, take the one that is correct on edge cases.
- Give new non-trivial logic one focused check, following the project's test guidance. Trivial changes need none.
- If you intentionally defer a known limit, document the limit and what would trigger revisiting it, following the project's conventions.

Never cut validation at trust boundaries, error handling that prevents data loss, security, accessibility, the calibration real hardware needs, or anything the user asked for.

Adapted from [DietrichGebert/ponytail](https://github.com/DietrichGebert/ponytail/blob/c01848810e995f356b91dfcf5d1d24fa8c5dda67/skills/ponytail/SKILL.md), under the [MIT license](LICENSE).
