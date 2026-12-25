## Lint and format Markdown

Run the install command of the repository's Node package manager, such as
`npm install`. It installs markdownlint and Prettier. Then use the root tasks:

```sh
pwsh ./format.ps1
pwsh ./lint.ps1
```

`format.ps1` rewrites Markdown files in place. `lint.ps1` changes nothing and
fails when a file breaks a markdownlint rule or is not formatted. Add
`-Scope staged` or `-Scope changed` to work on fewer files.
