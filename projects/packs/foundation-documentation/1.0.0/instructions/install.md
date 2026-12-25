## Finish the documentation setup

Run the install command of the repository's Node package manager, such as
`npm install`. It installs the tools that check the documentation. They need
Node.js 22.22.1 or later. Every developer runs it once after cloning. Commit
`package.json` and the lock file; `node_modules/` is ignored.

Then run the tasks from the repository root with PowerShell 7 or later:

```sh
pwsh ./format.ps1
pwsh ./lint.ps1
```

`format.ps1` is needed once when `README.md` existed before the install,
because the section that Luna appends follows your last line without an empty
line in between.

`README.md` has a title when you passed `projectName` or when the file had one
before the install. The Markdown check reports a README without a first-level
heading at its top.

Start writing in `README.md` and `docs/development/getting-started.md`, and
replace the example rows in `docs/domain/glossary.md` and `docs/adr/index.md`.
