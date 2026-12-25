# foundation-repository

Sets up what any repository needs, whatever its technology: line endings,
ignore rules, editor settings, a README, task scripts, commit rules, and Git
hooks.

```powershell
luna install foundation-repository@1.0.0
```

The hooks and the commit rules use Node.js packages, so the repository gets a
`package.json`. After the install, run the install command of your Node
package manager, such as `npm install`.

## Tiers

The `tier` parameter selects how much the pack installs. Each tier includes
the tiers before it.

| Tier           | Install it                                | Adds                                                           |
| -------------- | ----------------------------------------- | -------------------------------------------------------------- |
| `foundational` | Before the first feature is built         | Everything in the table below except `repository-blame-ignore` |
| `core`         | Before the first production release       | `repository-blame-ignore`                                      |
| `advanced`     | Later, when scale or maturity asks for it | Nothing yet. `advanced` installs the same as `core`.           |

```powershell
luna install foundation-repository@1.0.0 -p tier=core
```

## What it installs

| Pack                                                      | Tier           | Adds                                                           |
| --------------------------------------------------------- | -------------- | -------------------------------------------------------------- |
| [`repository-gitattributes`](repository-gitattributes.md) | `foundational` | Line-ending rules and binary markers in `.gitattributes`       |
| `repository-gitignore`                                    | `foundational` | Operating-system and editor ignores in `.gitignore`            |
| `repository-editorconfig`                                 | `foundational` | General editor settings in `.editorconfig`                     |
| [`repository-readme`](repository-readme.md)               | `foundational` | A README skeleton with purpose, build, run, and test           |
| [`repository-tasks`](repository-tasks.md)                 | `foundational` | Root scripts for init, format, lint, test, start, and clean    |
| `repository-commitlint`                                   | `foundational` | Commitlint rules for conventional commit messages, and a guide |
| `husky-lint-staged`                                       | `foundational` | Husky with a pre-commit hook that runs lint-staged             |
| [`repository-blame-ignore`](repository-blame-ignore.md)   | `core`         | A `.git-blame-ignore-revs` file                                |

`repository-commitlint` has a post-install script that installs Commitlint
with npm. Luna asks before it runs the script. Pass `--scripts skip` to
install the files only.

## Parameters

| Parameter | Type | Required | Default        | Values                             |
| --------- | ---- | -------- | -------------- | ---------------------------------- |
| `tier`    | enum | No       | `foundational` | `foundational`, `core`, `advanced` |

This is the only parameter that the pack declares. The packs it installs keep
their own optional parameters, which you pass in the same command:
`projectName` sets the README title, `scopes` sets the allowed commit scopes,
and `prepareCommand` sets the command of the `prepare` script.

```powershell
luna install foundation-repository@1.0.0 -p projectName="Order service" -p scopes=api -p scopes=docs
```

## How it shares files

Every file that several packs write is merged, not replaced. `.gitattributes`,
`.gitignore`, `.editorconfig`, `README.md`, and `.husky/pre-commit` receive
marked sections, and `package.json` receives JSON keys. Existing content of
these files stays. See
[Share files between packs](../explanation/shared-files.md).

The install stops without changing anything when the repository already has a
`.commitlintrc.cjs`, a `docs/developer/conventional-commits.md`, or one of the
root task scripts with other content.

## Move to a higher tier

Luna does not apply a new `tier` value to an installed pack: a second
`luna install` is rejected, and `luna update` reports the pack as current. To
move up, install the pack that the tier adds:

```powershell
luna install repository-blame-ignore@1.0.0
```

## What uninstall leaves

`luna uninstall foundation-repository` removes the marked sections and the
copied files of every pack it installed. It leaves:

- `package.json` with the keys that the packs merged into it;
- files that only had a marked section, as empty files;
- everything that was in the repository before the install.

Uninstall stops with `Managed target '<path>' has changed` when you edited one
of the files after the install. `README.md` is the likely case. See
[repository-readme](repository-readme.md#what-uninstall-leaves) for how to
proceed.
