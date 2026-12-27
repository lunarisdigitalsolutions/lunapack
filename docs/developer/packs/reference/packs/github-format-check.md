# github-format-check

Fails a pull request when the format task would change a file. The job
commits and pushes nothing, so the author formats the files and pushes again.

```powershell
luna install github-format-check@1.0.0
```

## What it installs

| Pack or file                              | Adds                                                          |
| ----------------------------------------- | ------------------------------------------------------------- |
| [`repository-tasks`](repository-tasks.md) | The root script `format.ps1`, which runs the format steps.    |
| `.github/workflows/format-check.yml`      | The workflow `Format check` with the job `Check formatting`.  |
| `eng/github/format-check.ps1`             | The script that runs the format task and looks at the result. |

The format steps have no mode that only checks. The script therefore runs
`./format.ps1` in the checkout of the job and asks Git which files are
different afterwards.

| Property    | Value                                                                                  |
| ----------- | -------------------------------------------------------------------------------------- |
| Runs on     | Every pull request, also from a fork                                                   |
| Runner      | `ubuntu-latest`, which has PowerShell 7                                                |
| Permissions | `contents: read`                                                                       |
| Actions     | `actions/checkout` 7.0.1, `actions/setup-node` 7.2.0, and `actions/setup-dotnet` 6.1.0 |
| Pins        | Each action is pinned to its full commit SHA                                           |
| Checks      | The files that the pull request changed                                                |
| Fails when  | The format task changes a file, or the check cannot run                                |

The job prepares the tools that format steps usually need, each only when
its file exists:

| File in the repository                             | Step of the job                          |
| -------------------------------------------------- | ---------------------------------------- |
| `package.json`                                     | Sets up Node.js 24                       |
| `package-lock.json`                                | Runs `npm ci --ignore-scripts`           |
| `global.json`                                      | Sets up the .NET SDK that the file names |
| `dotnet-tools.json` or `.config/dotnet-tools.json` | Runs `dotnet tool restore`               |

The pack adds no format step of its own. The steps come from other packs,
such as `foundation-documentation`, or from you. Without any step, the job
passes.

## Run the check yourself

```powershell
./eng/github/format-check.ps1
./eng/github/format-check.ps1 -Scope changed -Base origin/main
```

The script needs PowerShell 7 or later, Git, and a working folder without
uncommitted changes. It leaves the formatted files in the working folder.
Commit them, or discard them with `git checkout -- .`.

| Option   | Use                                                                 |
| -------- | ------------------------------------------------------------------- |
| `-Scope` | `all` for every file, which is the default, or `changed`.           |
| `-Base`  | The ref that `changed` compares with. The default is `origin/main`. |

| Exit code | Meaning                                                                             |
| --------- | ----------------------------------------------------------------------------------- |
| `0`       | The format task changed no file.                                                    |
| `1`       | The format task changed at least one file. The script lists the files.              |
| `2`       | The check could not run: no Git, uncommitted changes, or a format step that failed. |

### After the install

- To stop a merge on a file that is not formatted, make the job a required
  status check, or install
  [`github-required-check`](github-required-check.md), which waits for it.
- When a format step needs another tool, add a step to the workflow file that
  sets it up.

## Parameters

None.

## Known limits

- **Code of the pull request runs.** The job runs the format steps and the
  tool configuration of the pull request. It has a read-only token and no
  secrets, also for a pull request from a fork. Do not add a secret to this
  workflow.
- **Package scripts.** `npm ci` runs with `--ignore-scripts`. A format tool
  that needs an install script of a package does not work.
- **Other package managers.** The job installs Node.js packages only from
  `package-lock.json`. For pnpm or Yarn, change the workflow file.
- **Line endings.** A format tool that changes line endings reports every
  file. Set the line endings in `.gitattributes`.

## What uninstall leaves

`luna uninstall github-format-check` deletes the workflow file and the
script, and the files of `repository-tasks` when no other installed pack needs
them. Uninstall stops with `Managed target '<path>' has changed` when you
edited the workflow file, for example to set up another tool. Restore the
installed content first, or delete the file after you moved it away and
uninstalled.
