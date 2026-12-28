# web-npm-policy

Sets the rules for npm in a repository: which Node.js and npm versions it
uses, that versions are saved exactly, that a new release waits five days,
and that install scripts need a review. It also adds two checks of the
installed packages.

```powershell
luna install web-npm-policy@1.0.0
```

## What it installs

| File                                                      | Adds                                                               |
| --------------------------------------------------------- | ------------------------------------------------------------------ |
| `.nvmrc`                                                  | Node.js 26, the active long-term support line                      |
| A section in `.npmrc`                                     | The settings in the next table                                     |
| Keys in `package.json`                                    | `engines.node` and `packageManager`                                |
| `eng/security/npm-signatures.ps1`                         | A check of the registry signatures of installed packages           |
| [`security-dependency-scan`](security-dependency-scan.md) | The check for known vulnerabilities. This pack adds no second one. |

| Setting                     | Effect                                                               |
| --------------------------- | -------------------------------------------------------------------- |
| `save-exact=true`           | `npm install <package>` saves the version without `^` or `~`.        |
| `engine-strict=true`        | npm stops when a package does not support your Node.js version.      |
| `min-release-age=5`         | npm does not resolve a version published less than five days ago.    |
| `strict-allow-scripts=true` | npm stops when a package has an install script that nobody reviewed. |

`save-exact` works for packages that you add from now on. Existing ranges in
`package.json` stay.

### The Node.js version

`.nvmrc` names the version for development and pipelines. nvm, fnm, and the
`node-version-file` input of `actions/setup-node` read it. `engines.node`
names the versions that the tools of the web packs support:
`^22.22.2 || ^24.15.0 || >=26.0.0`. `packageManager` names npm 11.21.3, which
is part of Node.js 26. npm itself does not enforce that field.

A repository that pins Node.js in `.node-version` also gets `.nvmrc`, and the
two pins can disagree. Keep one: delete `.nvmrc` and keep `.node-version`, or
the other way round. If a tool needs both, give them the same version.

## What enforces the wait of five days

npm enforces it in `npm install` and `npm update`, from version 11.10.0 on.
A version that is too new ends the install with `ETARGET`, also when
`package.json` names it exactly.

- **An older npm ignores the setting.** Node.js 22 comes with npm 10. Install
  a newer npm there, or use the version in `.nvmrc`.
- **`npm ci` does not wait.** It installs what the lock file names. The wait
  protects the moment when a version enters the lock file.
- **An update tool needs its own setting.**
  [`github-dependabot`](github-dependabot.md) and
  [`repository-renovate-config`](repository-renovate-config.md) have the same
  five days.

For a security fix that cannot wait, pass `--min-release-age=0` to that one
install. To exempt your own packages, add
`min-release-age-exclude=@your-scope/*` to `.npmrc` outside the marked
section. `min-release-age-exclude` needs npm 11.17.0 or later.

## Install scripts

When an install stops with `ESTRICTALLOWSCRIPTS`, read the script of the
package that npm names. Then record your decision, and commit `package.json`:

```powershell
npm approve-scripts esbuild
npm deny-scripts esbuild
```

This setting needs npm 11.16.0 or later. An older npm ignores it and runs the
scripts. From npm 11.18.0, the same commands are also available as
`npm install-scripts approve` and `npm install-scripts deny`.

## Check the installed packages

```powershell
./eng/security/dependency-scan.ps1
./eng/security/npm-signatures.ps1
```

Both need PowerShell 7 and the network, and neither is part of `./lint.ps1`.
`npm-signatures.ps1` runs `npm audit signatures` in the repository root, which
covers npm workspaces.

| Exit code | Meaning of `npm-signatures.ps1`                                             |
| --------- | --------------------------------------------------------------------------- |
| `0`       | Every signature is valid, or there is no `package.json`.                    |
| `1`       | A package has no valid signature.                                           |
| `2`       | The check could not run: no lock file, no installed packages, or no answer. |

## In a repository that already has files

An existing `.nvmrc` stays. An existing `.npmrc` keeps its lines, and the
section goes to the end. npm uses the last value of a setting, so the section
wins over an earlier line. `engines.node` and `packageManager` in
`package.json` are **replaced**. Do not install this pack in a repository that
uses pnpm or Yarn.

## What uninstall leaves

Uninstall removes the section and the script, and `.nvmrc` when the pack
created it. The two keys stay in `package.json`.
