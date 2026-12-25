<!-- BEGIN Lunapack repository tasks -->

## Tasks

Run the tasks of this repository with PowerShell 7 or later (`pwsh`), from the
repository root:

| Command        | What it does                                    |
| -------------- | ----------------------------------------------- |
| `./init.ps1`   | Prepares a fresh clone for work.                |
| `./format.ps1` | Formats files in place.                         |
| `./lint.ps1`   | Checks files without changing them.             |
| `./test.ps1`   | Runs the automated tests.                       |
| `./start.ps1`  | Starts the software locally.                    |
| `./clean.ps1`  | Removes build output and other generated files. |

`format.ps1` and `lint.ps1` work on every file by default. Add
`-Scope staged` for the files staged for the next commit, or `-Scope changed`
for the files that differ from `origin/main`. Name another base with `-Base`,
for example `./lint.ps1 -Scope changed -Base origin/release`.

See [eng/tasks/README.md](eng/tasks/README.md) for how to add a step to a
task.

<!-- END Lunapack repository tasks -->
