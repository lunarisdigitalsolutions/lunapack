## Use the npm policy

Install the Node.js version in `.nvmrc`, for example with `nvm install`, and
run `npm install`. Commit `package-lock.json`. Pipelines run `npm ci`.

The wait of five days needs npm 11.10.0 or later. An older npm ignores the
setting. `npm ci` installs what the lock file names and does not wait.

Check the packages with PowerShell 7 or later. Both scripts need the network:

```sh
pwsh ./eng/security/dependency-scan.ps1
pwsh ./eng/security/npm-signatures.ps1
```

When an install stops with `ESTRICTALLOWSCRIPTS`, read the install script of
the package that npm names. Then approve it with
`npm install-scripts approve <package>` or deny it with
`npm install-scripts deny <package>`, and commit `package.json`.
