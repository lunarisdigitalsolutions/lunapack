# web-stylelint-config

Lints CSS and SCSS with [Stylelint](https://stylelint.io/) and formats them
with Prettier, from the root `lint` and `format` tasks.

```powershell
luna install web-stylelint-config@1.0.0
```

Run `npm install`, then `./format.ps1` and `./lint.ps1`. The steps need
PowerShell 7.

## What it installs

| File                                       | Content                                                                        |
| ------------------------------------------ | ------------------------------------------------------------------------------ |
| `stylelint.config.mjs`                     | `stylelint-config-standard`, and `stylelint-config-standard-scss` for `*.scss` |
| `30-stylelint.ps1` in `lint.d`, `format.d` | The steps in `eng/tasks/`                                                      |
| Keys in `package.json`                     | Stylelint and the two configurations at exact versions                         |

The pack also installs `repository-prettier-config` and
[`repository-tasks`](repository-tasks.md).

A warning fails the lint step. A comment that turns a rule off must be needed
and must give a reason after `--`. The steps do not read styles inside HTML,
Vue, or JavaScript files.

`stylelint.config.mjs` belongs to the project. Change the rules there.

## In a repository that already has files

An existing `stylelint.config.mjs` stays. Stylelint also reads a `stylelint`
key in `package.json` and `.stylelintrc` files. When the repository has one,
keep only one of the two configurations. Versions of the same packages in
`package.json` are replaced.

## What uninstall leaves

The keys in `package.json`, and a `stylelint.config.mjs` that existed before.
Uninstall stops when you edited the file that the pack created.

Luna does not remove merged JSON values. If `lint-staged` in `package.json`
runs `stylelint`, for example because
[`foundation-web-quality`](foundation-web-quality.md) added the entries
`*.css` and `*.scss`, **remove those entries or take `stylelint` out of
them, or commits of these files fail** without a configuration file. Then
remove `stylelint`, `stylelint-config-standard`, and
`stylelint-config-standard-scss` from `devDependencies`, unless you use them
yourself.
