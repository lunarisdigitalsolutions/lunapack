# docs-adr-index

Adds an index for architecture decision records. The index says when to write
a record, how to number it, and lists the records in a table.

```powershell
luna install docs-adr-index@1.0.0
```

## What it installs

| Pack or file                     | Adds                                                     |
| -------------------------------- | -------------------------------------------------------- |
| `docs-madr-template`             | The record template `docs/adr/template.md`.              |
| A section in `docs/adr/index.md` | The rules for adding a record, and the table of records. |

Records live in `docs/adr/`, the folder that `docs-madr-template` uses. A
record is a copy of the template named `NNNN-short-title.md`, with a
four-digit number that is never used twice.

The pack writes only below `docs/adr/`. It does not depend on
[`docs-structure`](docs-structure.md) and adds no link from another page.
[`foundation-documentation`](foundation-documentation.md) installs both and
adds a link to the index in `docs/index.md` and in
`docs/architecture/index.md`. When you install the two packs on their own, add
such a link yourself.

## Parameters

None.

## How it shares files

The section uses the `section` merge method, between
`<!-- BEGIN Lunapack decision record index -->` and its `END` line in
`docs/adr/index.md`. [`docs-adr-exception`](docs-adr-exception.md) adds its
own section to the same file. See [Share files between packs](../../explanation/shared-files.md).

## What uninstall leaves

`luna uninstall docs-adr-index` removes the section. `docs/adr/index.md`
stays as an empty file when it had nothing else.

You add a row to the table for every record, and the table is inside the
section. Expect uninstall to stop with `Managed target '<path>' has changed`. Your records and your index
are never deleted.
