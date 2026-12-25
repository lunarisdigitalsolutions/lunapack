# Maintained pack pages

Each page describes one maintained pack: what it installs, which parameters it
has, how it shares files with other packs, and what uninstall leaves behind.

The [maintained pack catalog][catalog] lists every pack. A pack has a page here
once its behavior needs more than the one-line description in the catalog.

## Repository foundation

Install [`foundation-repository`](foundation-repository.md) to set up a
repository before the first feature. It combines the packs below with packs
for ignore rules, editor settings, and lint-staged. Each of the packs below
also installs on its own.

- [`repository-gitattributes`](repository-gitattributes.md): line endings,
  binary files, and generated lock files.
- [`repository-readme`](repository-readme.md): a README skeleton with purpose,
  build, run, and test.
- [`repository-tasks`](repository-tasks.md): root scripts for init, format,
  lint, test, start, and clean.
- [`husky-commitlint`](husky-commitlint.md): a Git hook that checks every
  commit message.
- [`repository-blame-ignore`](repository-blame-ignore.md): a list of commits
  that `git blame` skips.

## Documentation foundation

Install [`foundation-documentation`](foundation-documentation.md) to set up
the documentation of a repository: a structure, decision records, and checks
for Markdown. Each of the packs below also installs on its own.

- [`docs-structure`](docs-structure.md): a `docs/` skeleton with an index for
  each section, a glossary, and a getting-started page.
- [`docs-adr-index`](docs-adr-index.md): an index for architecture decision
  records.
- [`docs-arc42`](docs-arc42.md): an arc42 architecture skeleton with context
  and container diagrams.
- [`docs-adr-exception`](docs-adr-exception.md): a template and a register for
  exceptions to a rule or a decision.
- [`docs-markdown-tasks`](docs-markdown-tasks.md): markdownlint and Prettier
  for Markdown in the lint and format tasks.
- [`docs-cspell`](docs-cspell.md): a spelling check with a project dictionary.
- [`docs-link-check`](docs-link-check.md): a check of links between Markdown
  files.

## What every page says about uninstall

Luna removes a file or a marked section only while the file still has the
content that Luna wrote. When you edited the file after the install,
`luna uninstall` stops with `Managed target '<path>' has changed` and changes
nothing. This also holds for a file that only received a marked section: a
line that you add outside the section is an edit. See
[Ownership and safety](../../explanation/ownership-and-safety.md) for the
rules. The pack pages name the files where this is likely.

[catalog]: https://github.com/lunarisdigitalsolutions/lunapack/blob/main/CATALOG.md
