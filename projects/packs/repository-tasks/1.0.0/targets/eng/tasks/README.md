# Repository tasks

The scripts in the repository root run the tasks of this repository: `init`,
`format`, `lint`, `test`, `start`, and `clean`. They need PowerShell 7 or
later (`pwsh`) on Windows, Linux, and macOS.

Each root script runs the step scripts of its task. A step script is a
`*.ps1` file in the folder `eng/tasks/<task>.d/`. A task without step scripts
succeeds and reports that there is nothing to do.

## Add a step

Add one file to the folder of the task. Do not edit the root scripts or
`Invoke-Task.ps1`.

```text
eng/tasks/
  init.d/
    20-restore-packages.ps1
  lint.d/
    50-markdown.ps1
```

- Steps run in file name order, compared by character code: digits come before
  uppercase letters, and uppercase letters before lowercase letters. Start the
  name with a two-digit number, and leave gaps so that another step fits in
  between.
- Steps run with the repository root as the current directory and with
  `$ErrorActionPreference = 'Stop'`.
- A step fails when it throws an error, calls `exit` with a non-zero code, or
  ends while `$LASTEXITCODE` is not zero. The exit code of the last program
  that the step started therefore counts. The task stops at the first step that
  fails and returns its exit code.

## Use the context

Each step receives one argument with these properties:

| Property         | Value                                                                    |
| ---------------- | ------------------------------------------------------------------------ |
| `Task`           | The task name, such as `lint`.                                           |
| `Scope`          | `all`, `staged`, or `changed`. Always `all` except for format and lint.  |
| `Files`          | `$null` for `all`. Otherwise the files to work on, relative to the root. |
| `RepositoryRoot` | The full path of the folder that has the root scripts.                   |
| `Arguments`      | The arguments that the root script did not use itself.                   |

`Files` uses forward slashes, is sorted by character code, and lists only
files that exist. With `staged` and `changed`, steps do not run at all when no
file is in scope.

The root scripts can be in a subfolder of the Git repository. `Files` then
lists only files in that subfolder, relative to it.

`Arguments` has every argument that is not `-Scope` or `-Base` with its value.
`./lint.ps1 docs -Scope staged --fix` gives the steps `docs` and `--fix`. An
argument without a name never becomes the scope.

This step checks Markdown files and honors the scope:

```powershell
param($Context)

if ($null -eq $Context.Files) {
    npx markdownlint-cli '**/*.md' --ignore node_modules
    return
}

$files = @($Context.Files | Where-Object { $_ -like '*.md' })
if ($files.Count -gt 0) {
    npx markdownlint-cli @files
}
```

A step that has no use for the context leaves out the `param` line.

## Call the tasks from a pipeline

Call the same root scripts in the pipeline that developers call locally, so
that both run the same steps:

```sh
pwsh ./init.ps1
pwsh ./lint.ps1 -Scope changed -Base origin/main
pwsh ./test.ps1
```

`-Scope changed` needs the base ref in the clone. Fetch it first when the
pipeline makes a shallow clone. A task ends with exit code `2` and one line
that names the reason when the scope cannot be read: the base ref is missing,
or the folder is not in a Git repository.
