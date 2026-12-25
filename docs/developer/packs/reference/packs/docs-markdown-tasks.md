# docs-markdown-tasks

Runs markdownlint and Prettier on Markdown files from the root tasks:
`./lint.ps1` checks them, and `./format.ps1` rewrites them.

```powershell
luna install docs-markdown-tasks@1.0.0
```

The pack needs Node.js 22 or later, which is what `markdownlint-cli` 0.50.1
states in its `engines` field, and PowerShell 7 or later. After the install,
run the install command of your Node package manager, such as `npm install`.
The steps start the tools from `node_modules/`. A package manager that
installs no `node_modules` folder, such as Yarn with Plug'n'Play, is not
supported.

## What it installs

| Pack or file                              | Adds                                                      |
| ----------------------------------------- | --------------------------------------------------------- |
| [`repository-tasks`](repository-tasks.md) | The root task scripts.                                    |
| `docs-markdownlint-config`                | `.markdownlint.json`.                                     |
| `repository-prettier-config`              | `prettier.config.cjs`, and Prettier in `package.json`.    |
| `eng/tasks/lint.d/40-markdown.ps1`        | The lint step.                                            |
| `eng/tasks/format.d/40-markdown.ps1`      | The format step.                                          |
| Keys in `package.json`                    | `markdownlint-cli` at 0.50.1 as a development dependency. |

| Task           | What the step does                                                              |
| -------------- | ------------------------------------------------------------------------------- |
| `./lint.ps1`   | Runs markdownlint, then `prettier --check`. It changes no file.                 |
| `./format.ps1` | Runs `prettier --write`, then `markdownlint --fix`. It rewrites files in place. |

The lint step runs both tools even when the first one reports a problem, and
then fails. The format step succeeds when markdownlint still has findings that
it cannot correct on its own, such as a skipped heading level. The lint task
reports those.

A step fails with one line that names the missing package when a tool is not
installed.

`repository-tasks` adds a Tasks section to `README.md`. In a repository
without a `README.md`, that file then starts with a second-level heading, and
the lint step reports the markdownlint rule MD041 for it. Install
[`repository-readme`](repository-readme.md) with its `projectName` parameter
first, or install [`foundation-documentation`](foundation-documentation.md),
which does so.

### Which files the steps work on

The steps work on files whose name ends in `.md` in lower case, in every
folder, also in one whose name starts with a dot. A file in a `node_modules` folder is never selected.

| Scope              | Files                                                                  |
| ------------------ | ---------------------------------------------------------------------- |
| `all`, the default | Markdown files that Git tracks, and new ones that Git does not ignore. |
| `-Scope staged`    | Markdown files that are staged for the next commit.                    |
| `-Scope changed`   | Markdown files that differ from the base branch, and new ones.         |

The steps of [`docs-cspell`](docs-cspell.md) and
[`docs-link-check`](docs-link-check.md) select the same files. A file named
`NOTES.MD` or `page.mdx` is not selected in any scope. In a folder that is not
a Git repository, the `all` scope takes every Markdown file below the root.

To leave a file out of one tool only, add its path to `.markdownlintignore`
or `.prettierignore`. Both tools read their ignore file in every scope.

## Parameters

None.

## How it shares files

The steps are fragments of the `lint` and `format` tasks, which
[`repository-tasks`](repository-tasks.md) owns. `package.json` receives its
key with the `json` merge method. See [Share files between packs](../../explanation/shared-files.md).

The pack uses the same `markdownlint-cli` version as the lint-staged packs
for Markdown, so both can be installed in one repository.

## Known findings of `npm audit`

On 2026-12-25, `npm audit` reported 4 findings of low severity for a fresh
install of this pack. All come from `katex`, which `markdownlint-cli` brings
through `markdownlint`. Version 0.50.1 was the newest release of
`markdownlint-cli` on that date. The tools are development tools and are not
part of what you ship. This page does not say that the findings are harmless.
Run `npm audit` to see the current state.

## What uninstall leaves

`luna uninstall docs-markdown-tasks` deletes the two steps. It deletes
`.markdownlint.json`, `prettier.config.cjs`, and the root task scripts when
no other installed pack needs them and you did not edit them. It leaves
`package.json` with the merged keys.

Uninstall stops with `Managed target '<path>' has changed` when you edited one of the copied files after
the install.
