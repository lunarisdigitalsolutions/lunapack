# repository-blame-ignore

Adds a `.git-blame-ignore-revs` file. It lists commits that `git blame` skips,
such as a commit that only reformats files, so that blame keeps showing who
last changed the behavior of a line.

```powershell
luna install repository-blame-ignore@1.0.0
```

The pack matters once the repository has a bulk formatting commit. Before
that, the file is empty and has no effect.

## What it installs

| File                     | Content                                                    |
| ------------------------ | ---------------------------------------------------------- |
| `.git-blame-ignore-revs` | Comments that explain the format. It lists no commits yet. |

The pack runs no script and does not change your Git configuration. After the
install, Luna shows the command that each developer runs once per clone:

```sh
git config blame.ignoreRevsFile .git-blame-ignore-revs
```

Do not set this with `--global`. `git blame` then fails in every repository
that has no file with this name. GitHub reads a file with this name in the
repository root without any setting.

To ignore a commit, add its full 40-character hash on its own line, after the
commit is merged.

## Parameters

None.

## How it shares the file

No other pack writes this file. The pack copies it with `skip-if-exists`: when
the repository already has a `.git-blame-ignore-revs`, Luna keeps it unchanged,
reports it as skipped, and does not manage it.

## What uninstall leaves

`luna uninstall repository-blame-ignore` deletes the file while it still has
the content that Luna wrote. Uninstall stops when you added commits to it. A
file that existed before the install always stays.

The Git setting stays in each clone, and `git blame` fails there when the file
is gone. Remove the setting with
`git config --unset blame.ignoreRevsFile`.
