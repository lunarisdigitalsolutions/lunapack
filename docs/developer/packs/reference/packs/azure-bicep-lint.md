# azure-bicep-lint

Runs the Bicep linter on `eng/infrastructure/` from the root lint task, and
fails on secrets in parameters and outputs and on fixed locations.

```powershell
luna install azure-bicep-lint@1.0.0
```

The pack has no parameters. It includes
[`repository-tasks`](repository-tasks.md). It deploys nothing and needs no
Azure sign-in.

| File                                  | Adds                                                  |
| ------------------------------------- | ----------------------------------------------------- |
| `eng/infrastructure/bicepconfig.json` | The rules. Luna keeps an existing file.               |
| `eng/tasks/lint.d/70-bicep.ps1`       | The step that lints every `.bicep` file in the folder |

## Rules

| Rule                                 | Level   |
| ------------------------------------ | ------- |
| `no-hardcoded-location`              | Error   |
| `outputs-should-not-contain-secrets` | Error   |
| `secure-parameter-default`           | Error   |
| `secure-secrets-in-params`           | Error   |
| `use-recent-api-versions`            | Warning |

The other rules keep the level that Bicep gives them. Only an error fails the
task. Microsoft describes every rule in the
[linter reference](https://learn.microsoft.com/azure/azure-resource-manager/bicep/linter).

## Run it

`./lint.ps1` runs the step. With `-Scope staged` or `-Scope changed` it lints
all Bicep files when one file in `eng/infrastructure/` is in the scope, because
a changed module can break its callers. A deleted file counts too, and
`-Scope changed` therefore always lints. A commit or change that only deletes
files runs no lint step, so run `./lint.ps1` then.

| Situation                            | Result                                    |
| ------------------------------------ | ----------------------------------------- |
| No `.bicep` file in the folder       | The step succeeds and needs no Bicep CLI  |
| `bicep` is on the `PATH`             | The step uses it                          |
| Only Azure CLI, with Bicep installed | The step uses `az bicep lint`             |
| No Bicep CLI                         | The step fails and says how to install it |

The step never installs Bicep. The Ubuntu runners of GitHub have it.
[`github-ci-dotnet`](github-ci-dotnet.md) and
[`github-ci-documentation`](github-ci-documentation.md) run the root lint task
on every pull request. Without them, call `./lint.ps1` in your pipeline.

Bicep downloads modules from a registry when it lints a file that uses them.
Parameter files (`.bicepparam`) are not linted.

## In a repository that already has rules

Luna keeps an existing `eng/infrastructure/bicepconfig.json`, and the step uses
it. Set the rules of the table below `analyzers.core.rules` yourself:

```json
{
  "no-hardcoded-location": { "level": "error" },
  "outputs-should-not-contain-secrets": { "level": "error" },
  "secure-parameter-default": { "level": "error" },
  "secure-secrets-in-params": { "level": "error" },
  "use-recent-api-versions": { "level": "warning" }
}
```

Bicep reads only the nearest `bicepconfig.json` and does not merge two files.
When your file is in a folder above, such as the root, the new file hides it
for `eng/infrastructure/`. Copy your settings, such as module aliases, into the
new file.

## What uninstall leaves

`luna uninstall azure-bicep-lint` removes the step, and `bicepconfig.json` when
Luna created it. It stops with `Managed target '<path>' has changed` when you
edited the file that Luna created. See
[what every page says about uninstall](index.md#what-every-page-says-about-uninstall).
