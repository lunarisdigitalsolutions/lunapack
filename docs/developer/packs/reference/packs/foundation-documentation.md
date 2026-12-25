# foundation-documentation

Sets up the documentation of a repository: a README skeleton, a folder
structure with an index for each section, decision records, and checks for
Markdown style, formatting, and spelling that run from the root task scripts.

In a repository whose `README.md` has no title yet, name the project. The
value becomes the first-level heading of the README:

```powershell
luna install foundation-documentation@1.0.0 -p projectName="My project"
```

Leave `projectName` out in two cases:

- `README.md` already has a title. The README sections are then added below
  your content.
- [`foundation-repository`](foundation-repository.md) or `repository-readme`
  is already installed. The README skeleton is then in place, and Luna stops
  an install that names the project again. See
  [Install with foundation-repository](#install-with-foundation-repository).

```powershell
luna install foundation-documentation@1.0.0
```

The checks use Node.js packages, so the repository gets a `package.json`.
After the install, run the install command of your Node package manager, such
as `npm install`. Every developer runs it once after cloning.

To check the result, run the tasks from the repository root:

```powershell
./format.ps1
./lint.ps1
```

`lint.ps1` succeeds on the files that the pack installed into a repository
without a `README.md`, when the install named the project. Two cases need a
step from you:

- **`README.md` existed before the install.** Luna appends its sections
  directly below your last line, without an empty line in between, and
  `lint.ps1` reports `README.md`. Run `./format.ps1` once. It adds the empty
  line.
- **`README.md` has no title.** This happens when the file did not exist and
  you left `projectName` out. `lint.ps1` reports the markdownlint rule MD041
  for `README.md`, and `format.ps1` cannot correct it. Uninstall the pack and
  install it again with `projectName`, or add a first-level heading at the top
  of the file by hand.

`format.ps1` and a heading that you add by hand both change `README.md`
outside the marked sections. Luna treats that as an edit, and a later
uninstall stops at `README.md` and changes nothing. See
[What uninstall leaves](#what-uninstall-leaves) for the way around it.

## Requirements

| Requirement | Version          | Needed by                         |
| ----------- | ---------------- | --------------------------------- |
| Node.js     | 22.22.1 or later | The packages in the next table    |
| PowerShell  | 7 or later       | The root task scripts             |
| Git         | Any              | The `staged` and `changed` scopes |

Each package states the Node.js version that it needs in its `engines` field:

| Package            | Version | Needs Node.js    |
| ------------------ | ------- | ---------------- |
| `lint-staged`      | 17.7.0  | 22.22.1 or later |
| `cspell`           | 10.7.0  | 22.18.0 or later |
| `markdownlint-cli` | 0.50.1  | 22 or later      |
| `prettier`         | 3.10.3  | 14 or later      |

The remark packages of the `core` tier state no version. The steps start
the tools from `node_modules/`. A package manager that installs no
`node_modules` folder, such as Yarn with Plug'n'Play, is not supported.

## Tiers

The `tier` parameter selects how much the pack installs. Each tier includes
the tiers before it.

| Tier           | Install it                                | Adds                                                    |
| -------------- | ----------------------------------------- | ------------------------------------------------------- |
| `foundational` | Before the first feature is built         | The README, the structure, decision records, the checks |
| `core`         | Before the first production release       | The arc42 skeleton, exception records, and a link check |
| `advanced`     | Later, when scale or maturity asks for it | Nothing yet. `advanced` installs the same as `core`.    |

```powershell
luna install foundation-documentation@1.0.0 -p tier=core -p projectName="My project"
```

## What it installs

| Pack                                            | Tier           | Adds                                                               |
| ----------------------------------------------- | -------------- | ------------------------------------------------------------------ |
| [`repository-readme`](repository-readme.md)     | `foundational` | A README section with a title, Purpose, Build, Run, and Test       |
| [`docs-structure`](docs-structure.md)           | `foundational` | `docs/` with four sections, a glossary, and a getting-started page |
| `docs-madr-template`                            | `foundational` | The decision record template `docs/adr/template.md`                |
| [`docs-adr-index`](docs-adr-index.md)           | `foundational` | The index of decision records, `docs/adr/index.md`                 |
| [`repository-tasks`](repository-tasks.md)       | `foundational` | Root scripts for init, format, lint, test, start, and clean        |
| `docs-markdownlint-config`                      | `foundational` | `.markdownlint.json`, which turns off the line length rule         |
| `repository-prettier-config`                    | `foundational` | `prettier.config.cjs` and Prettier in `package.json`               |
| [`docs-markdown-tasks`](docs-markdown-tasks.md) | `foundational` | A lint step and a format step for Markdown, and markdownlint       |
| [`docs-cspell`](docs-cspell.md)                 | `foundational` | `cspell.json`, a project dictionary, and a lint step for spelling  |
| `lint-staged-markdown`                          | `foundational` | lint-staged with a task for staged Markdown files                  |
| [`docs-arc42`](docs-arc42.md)                   | `core`         | Twelve architecture pages with a context and a container diagram   |
| [`docs-adr-exception`](docs-adr-exception.md)   | `core`         | A template and a register for exceptions to a rule or a decision   |
| [`docs-link-check`](docs-link-check.md)         | `core`         | `.remarkrc.json` and a lint step for links between Markdown files  |

The pack itself adds four marked sections:

| File                         | Section                                                             |
| ---------------------------- | ------------------------------------------------------------------- |
| `README.md`                  | A Documentation heading that links `docs/index.md` and the tutorial |
| `docs/index.md`              | A Decision records heading that links `docs/adr/index.md`           |
| `docs/architecture/index.md` | A Decisions heading that links `docs/adr/index.md`                  |
| `.gitignore`                 | A line that ignores `node_modules/`                                 |

The links are part of this pack because the packs that they connect do not
depend on each other. Installing `docs-structure` or `docs-adr-index` on its
own adds none of these links.

### Checks from the root tasks

The lint task runs these steps in this order, and the format task runs the
last one in the table:

| Step                                 | Tier           | Checks                                        |
| ------------------------------------ | -------------- | --------------------------------------------- |
| `eng/tasks/lint.d/40-markdown.ps1`   | `foundational` | markdownlint rules and Prettier formatting    |
| `eng/tasks/lint.d/50-cspell.ps1`     | `foundational` | Spelling                                      |
| `eng/tasks/lint.d/60-link-check.ps1` | `core`         | Links to files and headings in the repository |
| `eng/tasks/format.d/40-markdown.ps1` | `foundational` | Nothing. It rewrites Markdown files in place. |

Every step works on the same files in every scope: files whose name ends in
`.md` in lower case, in every folder, also in one whose name starts with a
dot. A file in a `node_modules` folder is never selected.

| Scope              | Files                                                                  |
| ------------------ | ---------------------------------------------------------------------- |
| `all`, the default | Markdown files that Git tracks, and new ones that Git does not ignore. |
| `-Scope staged`    | Markdown files that are staged for the next commit.                    |
| `-Scope changed`   | Markdown files that differ from the base branch, and new ones.         |

A file named `NOTES.MD` or `page.mdx` is not checked in any scope. In a folder
that is not a Git repository, the `all` scope takes every Markdown file below
the root.

The lint task stops at the first step that fails. Correct what it reports and
run it again to see the findings of the next step.

### Checks before a commit

`lint-staged-markdown` adds lint-staged and this task to `package.json`:

```json
{
  "lint-staged": {
    "*.{md,mdx}": ["markdownlint --fix", "prettier --write"]
  }
}
```

This pack installs no Git hook. The task runs before each commit only when a
hook starts lint-staged, which
[`foundation-repository`](foundation-repository.md) sets up with Husky. With
both foundations installed, a commit then does this to each staged Markdown
file:

- markdownlint corrects what it can, and the commit stops when a finding is
  left.
- Prettier then formats the file.

markdownlint runs first. A table whose columns are not aligned therefore stops
the commit with the rule MD060, although Prettier could align it. Run
`./format.ps1 -Scope staged`, stage the file again, and commit.

The hook runs **no spelling check and no link check**. A commit with an
unknown word or a broken link goes through. Run `./lint.ps1` before you push,
and run it in your pipeline.

## Parameters

| Parameter | Type | Required | Default        | Values                             |
| --------- | ---- | -------- | -------------- | ---------------------------------- |
| `tier`    | enum | No       | `foundational` | `foundational`, `core`, `advanced` |

This is the only parameter that the pack declares. The packs it installs keep
their own optional parameters, which you pass in the same command:

| Parameter             | Pack                | Use                                              |
| --------------------- | ------------------- | ------------------------------------------------ |
| `projectName`         | `repository-readme` | The title of `README.md`. Empty adds no title.   |
| `additionalLanguages` | `docs-cspell`       | Languages to check in addition to English: `de`. |

Luna accepts such a parameter only in the install that adds its pack. When
the pack is already installed, the install stops and changes nothing:

```text
error: Parameter 'projectName' is not declared by the resolved pack graph.
```

Leave the parameter out then.

### Check German as well

`docs-cspell` always checks English. To check German in addition:

```powershell
luna install foundation-documentation@1.0.0 -p additionalLanguages=de
```

This adds the dictionary package `@cspell/dict-de-de` to `package.json`. That
package has the license LGPL-3.0. Your package manager downloads it; the pack
does not contain it. See [`docs-cspell`](docs-cspell.md) for what the
parameter writes and for how to change the languages later.

## How it shares files

Every file that several packs write is merged, not replaced. `README.md`,
`.gitignore`, and each `index.md` under `docs/` receive marked sections.
`package.json`, `cspell.json`, and `.remarkrc.json` receive JSON keys.
Existing content of these files stays. See [Share files between packs](../../explanation/shared-files.md).

The install stops without changing anything when the repository already has a
`.markdownlint.json`, a `prettier.config.cjs`, a `docs/adr/template.md`, one
of the root task scripts, or a step script with the same name, with other
content:

```text
error: Target '.markdownlint.json' already exists and is not managed by LunaPack.
```

Luna keeps an existing glossary, getting-started page, architecture page,
exception register, or `cspell-dictionary.txt` unchanged and reports it as
skipped.

## Install with foundation-repository

The pack installs together with
[`foundation-repository`](foundation-repository.md), in either order. Both
install `repository-readme`, which owns the title of the README, so name the
project in the first of the two installs only:

```powershell
luna install foundation-repository@1.0.0 -p projectName="My project"
luna install foundation-documentation@1.0.0
```

```powershell
luna install foundation-documentation@1.0.0 -p projectName="My project"
luna install foundation-repository@1.0.0
```

In both orders, `README.md` starts with the title, and `./lint.ps1` passes
after the install command of your package manager. Use two commands when you
name the project. One command that names both packs and `projectName` installs
the first pack and then stops at the second with the error above.

## Known findings of `npm audit`

The checks are development tools. They are not part of what you ship. On
2026-12-25, `npm audit` reported these findings for the packages that a fresh
install adds, and each pinned version was the newest release of its package:

| Tier           | Findings          | Through                                              |
| -------------- | ----------------- | ---------------------------------------------------- |
| `foundational` | 4 low             | `markdownlint-cli`, which brings `katex`             |
| `core`         | 4 low, 9 moderate | In addition `remark-cli` and `remark-validate-links` |

The remark packages bring `unified-engine` with older versions of `glob` and
`minimatch`, and npm prints a deprecation warning for `glob` during the
install. No newer release of a pinned tool was available that removes a
finding. This page does not say that the findings are harmless. Run
`npm audit` to see the current state, and decide whether it is acceptable for
your repository.

## Move to a higher tier

Luna does not apply a new `tier` value to an installed pack. A second install
with another tier stops and changes nothing:

```text
error: Parameter 'tier' is not declared by the resolved pack graph.
```

To move up, install the packs that the tier adds:

```powershell
luna install docs-arc42@1.0.0 docs-adr-exception@1.0.0 docs-link-check@1.0.0
```

## What uninstall leaves

`luna uninstall foundation-documentation` removes the marked sections and the
copied files of every pack it installed. It leaves:

- `package.json`, `cspell.json`, and `.remarkrc.json` with the keys that the
  packs merged into them;
- files that only had a marked section, such as `docs/index.md`, as empty
  files;
- `node_modules/` and the lock file of your package manager;
- everything that was in the repository before the install.

Uninstall stops and changes nothing when you edited a file that Luna created
or added a marked section to, also when the edit is outside the section. This
is the normal case here: the pages are starting points, and you are meant to
fill them in. Luna names the first such file:

```text
error: Managed target 'docs/development/getting-started.md' has changed.
```

Luna deletes none of your text. To uninstall anyway:

1. Commit or save your current files.
2. Restore each file that Luna names to its content right after the install,
   for example with `git restore --source <commit> -- <path>` from the commit
   that added the foundation.
3. Run `luna uninstall foundation-documentation` again. Repeat step 2 when
   Luna names another file.
4. Put your own pages back.
