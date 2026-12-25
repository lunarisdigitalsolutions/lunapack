# docs-adr-index

Adds an index for architecture decision records and links it from the
architecture documentation. The index says when to write a record, how to
number it, and lists the records in a table.

```powershell
luna install docs-adr-index@1.0.0
```

## What it installs

| Pack or file                              | Adds                                                          |
| ----------------------------------------- | ------------------------------------------------------------- |
| `docs-madr-template`                      | The record template `docs/adr/template.md`.                   |
| [`docs-structure`](docs-structure.md)     | The documentation skeleton with `docs/architecture/index.md`. |
| A section in `docs/adr/index.md`          | The rules for adding a record, and the table of records.      |
| A section in `docs/architecture/index.md` | A Decisions heading that links the index.                     |

Records live in `docs/adr/`, the folder that `docs-madr-template` uses. A
record is a copy of the template named `NNNN-short-title.md`, with a
four-digit number that is never used twice.

## Parameters

None.

## How it shares files

Both sections use the `section` merge method, between
`<!-- BEGIN Lunapack decision record index -->` and its `END` line in
`docs/adr/index.md`, and between
`<!-- BEGIN Lunapack architecture decisions -->` and its `END` line in
`docs/architecture/index.md`. [`docs-adr-exception`](docs-adr-exception.md)
adds its own section to `docs/adr/index.md`. See [Share files between packs](../../explanation/shared-files.md).

## What uninstall leaves

`luna uninstall docs-adr-index` removes the two sections. `docs/adr/index.md`
stays as an empty file when it had nothing else.

You add a row to the table for every record, and the table is inside the
section. Expect uninstall to stop with `Managed target '<path>' has changed`. Your records and your index
are never deleted.
