# KB link validation

## Run a standalone, read-only check

Maintainers, agents, and CI can run `devkit kb validate` from anywhere inside a Git checkout. It recursively scans Markdown files in the configured KB directory, defaulting to `kb/` when no directory is configured. The command does not change files. `devkit doctor` keeps its existing behavior.

## Resolve local links within the checkout

Validate inline Markdown links and reference-style links that resolve to a definition. Resolve relative paths from the source page's directory and paths beginning with `/` from the checkout root. Local files and directories may be anywhere inside that checkout. Resolve symbolic links before applying subsequent path components, and report links that leave the checkout at any step without following them. A path ending with `/` must resolve to a directory.

Skip external URLs without making network requests. Ignore images, raw HTML, link examples in code, and YAML front matter. Ticket dependencies in YAML are checked by [`devkit kb tickets ready`](markdown-tickets.md#list-ready-work-without-changing-tickets).

## Check Markdown heading anchors

Validate fragments on Markdown targets against Markdig's GitHub-style generated heading IDs, including suffixes for duplicate headings. Exact parity with GitHub or other renderers is not required for edge cases such as Unicode casing. A fragment-only link targets the source page. For non-Markdown files and directories, check only that the target exists. When Markdown contents are needed, report special files such as named pipes instead of reading them.

**Scenario:** Given `kb/architecture/overview.md` links to `../../README.md#build-and-test`, when the heading is renamed and the link stays the same, then validation reports the source line and exits `1` even though `README.md` still exists.

## Report failures and return a usable exit status

Report each broken link with its checkout-relative source path, line number, destination, and reason. Exit `0` when the check passes and `1` when any link fails validation or the check cannot run, including when the KB directory is missing.

## Recommend the check after KB link edits

The shipped `kb-guide` and `kb-grill` skills recommend running `devkit kb validate` after changing KB links when the command is available.
