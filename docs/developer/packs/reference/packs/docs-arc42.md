# docs-arc42

Adds a skeleton for architecture documentation that follows the arc42
outline: twelve numbered pages, a system context diagram, a container diagram,
and a table for the quality goals.

```powershell
luna install docs-arc42@1.0.0
```

## What it installs

Twelve pages in `docs/architecture/`, and a section in
`docs/architecture/index.md` that lists them:

| File                              | Content                                                         |
| --------------------------------- | --------------------------------------------------------------- |
| `01-introduction-and-goals.md`    | Purpose, the quality goals table, and stakeholders.             |
| `02-architecture-constraints.md`  | What the team cannot decide freely.                             |
| `03-context-and-scope.md`         | The system context diagram and the neighboring systems.         |
| `04-solution-strategy.md`         | The basic choices, one for each top goal.                       |
| `05-building-block-view.md`       | The container diagram and the responsibility of each container. |
| `06-runtime-view.md`              | One flow as a sequence diagram.                                 |
| `07-deployment-view.md`           | Environments and the production setup.                          |
| `08-crosscutting-concepts.md`     | Rules that hold in every part of the system.                    |
| `09-architecture-decisions.md`    | A link to the decision records in `docs/adr/`.                  |
| `10-quality-requirements.md`      | Quality scenarios that make the goals checkable.                |
| `11-risks-and-technical-debts.md` | Known risks and what is done about them.                        |
| `12-glossary.md`                  | A link to `docs/domain/glossary.md`, and technical terms.       |

Each page has one short note on what to write, and example rows to replace.
Delete a page that does not apply to your system, together with its line in
the index.

The pack depends on two packs. [`docs-structure`](docs-structure.md) brings
the title of `docs/architecture/index.md` and the glossary that page 12 links.
[`docs-adr-index`](docs-adr-index.md) brings the decision record template and
the index that page 9 links.

### Diagrams

The context diagram and the container diagram show the first two levels of
the [C4 model](https://c4model.com/). They are Mermaid `flowchart` blocks, in
which each box names the element, its kind in square brackets, and what it
does. GitHub and Azure DevOps draw such a block when they show the page, and
no tool has to be installed. Mermaid also has a diagram type for C4. The
skeleton does not use it, because Mermaid describes it as experimental.

### Attribution

The outline and the twelve section titles come from the
[arc42 template](https://arc42.org/) by Dr. Gernot Starke and Dr. Peter
Hruschka, which is licensed under
[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). The notes on
the pages were written for this pack and are not taken from the template. The
installed index carries the same note. Keep it when you keep the outline.

## Parameters

None.

## How it shares files

The list of pages is a section in `docs/architecture/index.md`, added with the
`section` merge method between `<!-- BEGIN Lunapack arc42 sections -->` and
`<!-- END Lunapack arc42 sections -->`. See [Share files between packs](../../explanation/shared-files.md).

The twelve pages are copied with `skip-if-exists`. When a page with the same
name exists, Luna keeps it unchanged, reports it as skipped, and does not
manage it.

## What uninstall leaves

`luna uninstall docs-arc42` deletes each page that still has the content that
Luna wrote, and removes the section from the index.

You are meant to fill in the pages, so expect uninstall to stop with
`Managed target '<path>' has changed` and change nothing. Luna deletes none of your text. To
uninstall anyway, save your text elsewhere, restore each file that Luna names to its content right
after the install, for example with `git restore --source <commit> -- <path>`,
uninstall, and put your text back.
