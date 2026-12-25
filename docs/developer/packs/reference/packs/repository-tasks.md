# repository-tasks

Adds one root script for each task that developers and pipelines run in a
repository: `init`, `format`, `lint`, `test`, `start`, and `clean`. Other
packs, and you, add the steps of a task as separate files, without editing a
shared script.

```powershell
luna install repository-tasks@1.0.0
```

The scripts need PowerShell 7 or later (`pwsh`) on Windows, Linux, and macOS.
They need Git for the `staged` and `changed` scopes. The pack adds no package
manager and no other dependency.

## What it installs

| File                                             | Purpose                                                    |
| ------------------------------------------------ | ---------------------------------------------------------- |
| `init.ps1`, `test.ps1`, `start.ps1`, `clean.ps1` | Root scripts that run the steps of their task.             |
| `format.ps1`, `lint.ps1`                         | Root scripts that also take a scope.                       |
| `eng/tasks/Invoke-Task.ps1`                      | Finds and runs the step scripts. The root scripts call it. |
| `eng/tasks/README.md`                            | Explains how to add a step.                                |
| A section in `README.md`                         | Lists the commands under a Tasks heading.                  |

## Run a task

```powershell
./init.ps1
./lint.ps1
./lint.ps1 -Scope staged
./format.ps1 -Scope changed -Base origin/release
```

From another shell, start the script with `pwsh ./lint.ps1`. The scripts have
no shebang line and are not installed as executable files.

| Scope     | Files                                                                                                                                                               |
| --------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `all`     | Every file. This is the default.                                                                                                                                    |
| `staged`  | Files staged for the next commit.                                                                                                                                   |
| `changed` | Files that differ from the merge base of `HEAD` and the base ref, including uncommitted and untracked files. The base ref is `origin/main` unless you pass `-Base`. |

Deleted files are never in scope, and neither is a staged file that is no
longer on disk. A renamed file is in scope under its new name. Files are
sorted by character code, and names that differ only in case stay separate
files.

Only `format.ps1` and `lint.ps1` take `-Scope` and `-Base`, and only by name.
Every root script passes every other argument on to the steps, also an
argument without a name: `./lint.ps1 docs -Scope staged --fix` runs the
`staged` scope and gives the steps `docs` and `--fix`.

The root scripts can be in a subfolder of the Git repository, for example in a
repository that holds several projects. The scopes then select only files in
that subfolder, with paths relative to it.

| Exit code | Meaning                                                                                                                                                     |
| --------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `0`       | Every step succeeded, or there was nothing to do.                                                                                                           |
| `2`       | The files for the scope could not be read: the base ref does not exist, or the folder is not in a Git repository. The task prints one line with the reason. |
| Other     | The exit code of the first step that failed, or `1` when it threw an error.                                                                                 |

A task has nothing to do when it has no step scripts, or when no file is in
the `staged` or `changed` scope. It says so and succeeds.

## Add a step

A step is a `*.ps1` file in `eng/tasks/<task>.d/`. Steps run in file name
order, compared by character code, with the folder of the root scripts as the
current directory. The task stops at the first step that fails.

```powershell
# eng/tasks/lint.d/50-markdown.ps1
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

`$Context.Files` is `$null` for the `all` scope, and otherwise the files to
work on, relative to the repository root. A step fails when it throws, calls
`exit` with a non-zero code, or ends while `$LASTEXITCODE` is not zero. The
installed `eng/tasks/README.md` lists every context property.

## Parameters

None.

## How it shares files

The pack owns the root scripts and `eng/tasks/Invoke-Task.ps1`. It copies
them, so the install stops when one of these files already exists with other
content.

A pack that adds a step copies one file into `eng/tasks/<task>.d/` and depends
on `repository-tasks`. Start the file name with a two-digit number and the
name of the pack's concern, such as `50-markdown.ps1`, so that steps of
different packs do not collide and run in a known order. This is the fragment
way of [sharing files between packs](../../explanation/shared-files.md).

The Tasks section in `README.md` uses the `section` merge method, between the
lines `<!-- BEGIN Lunapack repository tasks -->` and
`<!-- END Lunapack repository tasks -->`. An existing `README.md` keeps its
content.

## What uninstall leaves

`luna uninstall repository-tasks` deletes the files it copied and removes the
Tasks section from `README.md`. Step scripts that you or other packs added
stay in `eng/tasks/<task>.d/`, but nothing runs them any more.

Uninstall stops when `README.md` or one of the copied scripts was edited after
the install.
