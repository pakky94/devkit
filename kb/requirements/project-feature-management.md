# Project feature management

## Discover and inspect features without a prompt

`devkit features list` lists the available project features and their `init` arguments, even outside a Git checkout. `devkit features status` resolves the current checkout, reports its saved harness selection, and shows which features Devkit tracks there. Both commands support `--json`. Status reflects ownership in the project manifests; manual files and global installs do not count as project installations.

## Remove only selected project features

`devkit remove` takes explicit selections: `--kb`, `--agent <name>`, `--bundle <name>`, or `--mcp <name>`. It supports multiple selections and `--dry-run`. For guidance and bundles, it removes only files recorded in the project manifest across all harnesses. It can stop tracking a missing file; a locally edited managed file blocks the whole removal. Retrying removal after a successful uninstall leaves the project unchanged.

Removing KB guidance only removes Devkit's managed instructions blocks. It preserves surrounding content, the configured KB directory, and all KB pages. Removing the project `kb-manager` agent leaves any global OpenCode copy in place. [OfficeIMO removal](mcp-integrations.md#setup-and-updates) preserves unrelated configuration and the saved local folder choices.

**Scenario:** Given a project with the KB and `ponytail` installed, when an agent requests removal of both but an installed `ponytail` skill has local edits, Devkit reports the conflict without changing either feature. See the [CLI tests](../../tests/Devkit.Cli.Tests/ProjectManagementTests.cs).

## Diagnose project setup without changing it

`devkit doctor` checks the current checkout's Devkit project manifests, reports tracked files that are missing or locally edited, checks that a configured KB path is valid and points to an existing directory, and warns about retained harness setup whose harness is no longer selected. When OfficeIMO is enabled for direct or code-mode use, it also verifies that the ignored runtime roots file exists and matches the clone's saved folder choices resolved for the current checkout. It is read-only and exits nonzero for errors, not unused-setup warnings. It does not inspect global installs, contact services, or repair files.
