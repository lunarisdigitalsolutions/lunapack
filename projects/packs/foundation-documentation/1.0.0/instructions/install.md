## Finish the documentation setup

Run the install command of the repository's Node package manager, such as
`npm install`. It installs the tools that check the documentation. Every
developer runs it once after cloning. Commit `package.json` and the lock file;
`node_modules/` is ignored.

Then run the checks from the repository root with PowerShell 7 or later:

```sh
pwsh ./format.ps1
pwsh ./lint.ps1
```

`README.md` needs a first-level heading at the top. Add one when the file has
none, because the Markdown check reports a file without a title.

Start writing in `docs/development/getting-started.md`, and replace the
example rows in `docs/domain/glossary.md` and `docs/adr/index.md`.
