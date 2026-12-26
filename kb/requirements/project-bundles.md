# Project bundles

## Select a bundle as one feature

A bundle is a named group of project assets from `toolkit/`. Users can choose bundles in interactive setup or pass `devkit init --bundle <name>`. They can combine bundles with each other and with the existing `--kb` and `--agent <name>` options. On a project without a saved harness selection, scripted init also requires one or more `--harness` flags. Bundle skills are installed to each selected harness's project skill directory. New bundles are opt-in. The same preview and unmanaged-file conflict rules apply as for other project assets.

**Scenario:** Given a project with an unmanaged file at a bundle destination, installing the bundle reports the conflict before writing any bundle files. Once the conflict is resolved, installing again adds all the untracked members in that bundle.

## Track and update members individually

`init` adds bundle assets that are not already tracked. Rerunning `init` without a bundle selection does not remove its assets. `devkit update` refreshes tracked members from the toolkit clone, reports missing or locally edited files, and does not add members introduced after installation. Users can select the bundle again in `init` to add those members.

## Ponytail

The `ponytail` bundle installs the [base coding skill](../../toolkit/skills/ponytail/SKILL.md), [change review](../../toolkit/skills/ponytail-review/SKILL.md), [repo audit](../../toolkit/skills/ponytail-audit/SKILL.md), and their [license](../../toolkit/skills/ponytail/LICENSE). The base skill is invoked explicitly. Review and audit produce reports and consult relevant project knowledge when available. The skills work without the upstream plugin.
