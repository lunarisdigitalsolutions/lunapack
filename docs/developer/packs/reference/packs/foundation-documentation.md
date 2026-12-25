# foundation-documentation

Sets up the documentation of a repository: a folder structure with an index
for each section, decision records, and checks for Markdown style, formatting,
and spelling that run from the root task scripts.

```powershell
luna install foundation-documentation@1.0.0
```

The checks use Node.js packages, so the repository gets a `package.json`.
After the install, run the install command of your Node package manager, such
as `npm install`. Every developer runs it once after cloning. The tasks need
PowerShell 7 or later (`pwsh`).

To check the result, run the tasks from the repository root:

```powershell
./format.ps1
./lint.ps1
```

`lint.ps1` succeeds on the files that the pack installed, with one condition:
`README.md` has a first-level heading at its top. Run `./format.ps1` once when
`README.md` existed before the install, because the section that Luna appends
can follow your last line without an empty line in between.

## Tiers

The `tier` parameter selects how much the pack installs. Each tier includes
the tiers before it.

| Tier           | Install it                                | Adds                                                    |
| -------------- | ----------------------------------------- | ------------------------------------------------------- |
| `foundational` | Before the first feature is built         | The structure, decision records, and the three checks   |
| `core`         | Before the first production release       | The arc42 skeleton, exception records, and a link check |
| `advanced`     | Later, when scale or maturity asks for it | Nothing yet. `advanced` installs the same as `core`.    |

```powershell
luna install foundation-documentation@1.0.0 -p tier=core
```

## What it installs

| Pack                                            | Tier           | Adds                                                               |
| ----------------------------------------------- | -------------- | ------------------------------------------------------------------ |
| [`docs-structure`](docs-structure.md)           | `foundational` | `docs/` with four sections, a glossary, and a getting-started page |
| `docs-madr-template`                            | `foundational` | The decision record template `docs/adr/template.md`                |
| [`docs-adr-index`](docs-adr-index.md)           | `foundational` | The index of decision records, `docs/adr/index.md`                 |
| [`repository-tasks`](repository-tasks.md)       | `foundational` | Root scripts for init, format, lint, test, start, and clean        |
| `docs-markdownlint-config`                      | `foundational` | `.markdownlint.json`, which turns off the line length rule         |
| `repository-prettier-config`                    | `foundational` | `prettier.config.cjs` and Prettier in `package.json`               |
| [`docs-markdown-tasks`](docs-markdown-tasks.md) | `foundational` | A lint step and a format step for Markdown, and markdownlint       |
| [`docs-cspell`](docs-cspell.md)                 | `foundational` | `cspell.json`, a project dictionary, and a lint step for spelling  |
| [`docs-arc42`](docs-arc42.md)                   | `core`         | Twelve architecture pages with a context and a container diagram   |
| [`docs-adr-exception`](docs-adr-exception.md)   | `core`         | A template and a register for exceptions to a rule or a decision   |
| [`docs-link-check`](docs-link-check.md)         | `core`         | `.remarkrc.json` and a lint step for links between Markdown files  |

The pack also adds a section to `.gitignore` that ignores `node_modules/`,
between the lines `# BEGIN Lunapack documentation tool ignores` and
`# END Lunapack documentation tool ignores`.

The lint task then runs these steps in this order, and the format task runs
the first of them:

| Step                                 | Tier           | Checks                                        |
| ------------------------------------ | -------------- | --------------------------------------------- |
| `eng/tasks/lint.d/40-markdown.ps1`   | `foundational` | markdownlint rules and Prettier formatting    |
| `eng/tasks/lint.d/50-cspell.ps1`     | `foundational` | Spelling                                      |
| `eng/tasks/lint.d/60-link-check.ps1` | `core`         | Links to files and headings in the repository |
| `eng/tasks/format.d/40-markdown.ps1` | `foundational` | Nothing. It rewrites Markdown files in place. |

Every step works on `*.md` files and honors `-Scope staged` and
`-Scope changed`.

## Parameters

| Parameter | Type | Required | Default        | Values                             |
| --------- | ---- | -------- | -------------- | ---------------------------------- |
| `tier`    | enum | No       | `foundational` | `foundational`, `core`, `advanced` |

This is the only parameter that the pack declares. The packs it installs keep
their own optional parameters, which you pass in the same command.

### Check another language

`docs-cspell` checks English unless you pass its `language` parameter. Repeat
the parameter for each language:

```powershell
luna install foundation-documentation@1.0.0 -p language=en -p language=de
```

The value applies when `docs-cspell` is installed, so pass it in the first
install. When `docs-cspell` is already installed with another language, the
foundation keeps that choice. See [`docs-cspell`](docs-cspell.md) for how to
change the language later.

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

The pack installs together with
[`foundation-repository`](foundation-repository.md), in either order. Install
`foundation-repository` first when the repository has no `README.md` yet, and
pass its `projectName` parameter. The title that it writes is then at the top
of the file.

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
or added a marked section to. This is the normal case here: the pages are
starting points, and you are meant to fill them in. Luna names the first such
file:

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
