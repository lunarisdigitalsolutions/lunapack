# docs-adr-exception

Adds a template and a register for exceptions: deliberate departures from a
rule, a guideline, or an accepted decision. Each exception has a reason, a
scope, an owner, an approval, and a date on which it is reviewed.

```powershell
luna install docs-adr-exception@1.0.0
```

## What it installs

| File                             | Content                                                         |
| -------------------------------- | --------------------------------------------------------------- |
| `docs/adr/exception-template.md` | The template for one exception record.                          |
| `docs/adr/exceptions.md`         | The register: one row for each exception that is in effect.     |
| A section in `docs/adr/index.md` | An Exceptions heading that links the template and the register. |

The pack depends on [`docs-adr-index`](docs-adr-index.md), which brings the
index and the template for decision records. It installs nothing outside
`docs/adr/`. An exception is a decision record: it is a file in `docs/adr/` named `NNNN-short-title.md`,
numbered in the same sequence as the other records.

The template has these parts:

| Part                 | Says                                                      |
| -------------------- | --------------------------------------------------------- |
| Rule or Decision     | Which rule or decision record the exception departs from. |
| Reason               | Why the rule cannot be followed, and what was tried.      |
| Scope                | Where exactly the exception applies.                      |
| Risk                 | What can go wrong while it is in effect.                  |
| Compensating Measure | What reduces the risk in the meantime.                    |
| Owner and Approval   | Who answers for the exception, and who accepted it.       |
| Expiry and Review    | The date on which it ends or is decided again.            |
| Way Back             | The steps that remove the need for the exception.         |

The front matter repeats the status, the owner, the approval, and the review
date in the fields `status`, `owner`, `approved-by`, and `review-by`. The
register shows the review date of every exception, so that one look tells
which of them are due. Nothing checks the dates automatically.

## Parameters

None.

## How it shares files

The section in `docs/adr/index.md` uses the `section` merge method, between
`<!-- BEGIN Lunapack exception records -->` and
`<!-- END Lunapack exception records -->`. See [Share files between packs](../../explanation/shared-files.md).

The template is copied. The install stops when
`docs/adr/exception-template.md` already exists with other content. The
register is copied with `skip-if-exists`: an existing `docs/adr/exceptions.md`
stays unchanged and is not managed.

## What uninstall leaves

`luna uninstall docs-adr-exception` deletes the template, removes the section
from the index, and deletes the register while it still has the content that
Luna wrote. Your exception records stay.

You add a row to the register for every exception, so expect uninstall to
stop with `Managed target '<path>' has changed`. To uninstall anyway, save your text elsewhere, restore each file that Luna names to its content right
after the install, for example with `git restore --source <commit> -- <path>`,
uninstall, and put your text back.
