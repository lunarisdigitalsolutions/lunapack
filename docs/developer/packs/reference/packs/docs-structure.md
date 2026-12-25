# docs-structure

Adds a documentation skeleton under `docs/`: four sections with an index
each, a glossary, and a getting-started page. Every page says what belongs
there, and you replace that note with your own content.

```powershell
luna install docs-structure@1.0.0
```

## What it installs

| File                                  | Content                                                           |
| ------------------------------------- | ----------------------------------------------------------------- |
| `docs/index.md`                       | The entry page, with a table of the four sections.                |
| `docs/architecture/index.md`          | How the system is built, and why.                                 |
| `docs/domain/index.md`                | What the system does for the business.                            |
| `docs/domain/glossary.md`             | A table of business terms, their names in code, and a definition. |
| `docs/development/index.md`           | How to work on the system.                                        |
| `docs/development/getting-started.md` | Headings for the way from a fresh clone to passing tests.         |
| `docs/operations/index.md`            | How to run the system.                                            |

The pack adds no tool and writes only below `docs/`. The pages are plain
Markdown and pass the default markdownlint rules.
[`foundation-documentation`](foundation-documentation.md) adds a link to the
entry page to `README.md`. When you install this pack on its own, add such a
link yourself.

## Parameters

None.

## How it shares files

Each `index.md` receives a marked section with the `section`
merge method. An `index.md` is a shared file: a pack that adds pages to a
folder adds its own section with links to the index of that folder.
[`docs-arc42`](docs-arc42.md) does that for `docs/architecture/index.md`, and
[`foundation-documentation`](foundation-documentation.md) adds a link to the
decision records to `docs/index.md` and to `docs/architecture/index.md`. See [Share files between packs](../../explanation/shared-files.md).

| File                         | Section marker                                       |
| ---------------------------- | ---------------------------------------------------- |
| `docs/index.md`              | `<!-- BEGIN Lunapack documentation sections -->`     |
| `docs/architecture/index.md` | `<!-- BEGIN Lunapack architecture documentation -->` |
| `docs/domain/index.md`       | `<!-- BEGIN Lunapack domain documentation -->`       |
| `docs/development/index.md`  | `<!-- BEGIN Lunapack development documentation -->`  |
| `docs/operations/index.md`   | `<!-- BEGIN Lunapack operations documentation -->`   |

An existing file keeps its content, and the section is added at its end. The
section of an `index.md` starts with a first-level heading, so an index that
already had a title then has two. Delete the one that you do not want.

The glossary and the getting-started page are copied with `skip-if-exists`.
When the repository already has one of them, Luna keeps it unchanged, reports
it as skipped, and does not manage it.

## What uninstall leaves

`luna uninstall docs-structure` removes its sections and deletes the two
copied pages, but only while each file still has the content that Luna wrote.
A file that only had a section stays as an empty file.

You are meant to edit all of these files, so expect uninstall to stop with
`Managed target '<path>' has changed` and change nothing. Luna deletes none of your text. To uninstall anyway,
save your text elsewhere, restore each file that Luna names to its content right
after the install, for example with `git restore --source <commit> -- <path>`,
uninstall, and put your text back.
