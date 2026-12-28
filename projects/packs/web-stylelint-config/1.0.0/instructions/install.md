## Lint CSS and SCSS

Run `npm install`, and then the tasks:

```sh
pwsh ./format.ps1
pwsh ./lint.ps1
```

Change the rules in `stylelint.config.mjs`. When that file existed before the
install, Luna did not change it. A `stylelint` key in `package.json` or a
`.stylelintrc` file takes precedence over `stylelint.config.mjs`.
