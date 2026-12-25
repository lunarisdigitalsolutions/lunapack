# docs-markdown-tasks

Runs markdownlint and Prettier on Markdown files from the root tasks:
`./lint.ps1` checks them, and `./format.ps1` rewrites them.

```powershell
luna install docs-markdown-tasks@1.0.0
```

The pack needs Node.js and PowerShell 7 or later. After the install, run the
install command of your Node package manager, such as `npm install`.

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

The steps work on files that end in `.md`. With `-Scope staged` or
`-Scope changed`, they work only on the Markdown files in that scope. With
the `all` scope, markdownlint skips `node_modules`, folders whose name starts
with a dot, and the paths in `.markdownlintignore`. Prettier skips
`node_modules` and the paths in `.gitignore` and `.prettierignore`.

A step fails with one line that names the missing package when a tool is not
installed.

## Parameters

None.

## How it shares files

The steps are fragments of the `lint` and `format` tasks, which
[`repository-tasks`](repository-tasks.md) owns. `package.json` receives its
key with the `json` merge method. See [Share files between packs](../../explanation/shared-files.md).

The pack uses the same `markdownlint-cli` version as the lint-staged packs
for Markdown, so both can be installed in one repository.

## What uninstall leaves

`luna uninstall docs-markdown-tasks` deletes the two steps. It deletes
`.markdownlint.json`, `prettier.config.cjs`, and the root task scripts when
no other installed pack needs them and you did not edit them. It leaves
`package.json` with the merged keys.

Uninstall stops with `Managed target '<path>' has changed` when you edited one of the copied files after
the install.
