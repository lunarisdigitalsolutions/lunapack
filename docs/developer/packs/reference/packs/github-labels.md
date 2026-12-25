# github-labels

Keeps the labels of a GitHub repository in a file, and adds a script that
shows the difference between the file and the repository. The script changes
labels only when you pass `-Apply`.

```powershell
luna install github-labels@1.0.0
```

The install writes two files and changes nothing on GitHub. No hook and no
workflow runs the script.

## What it installs

| File                         | Adds                                                |
| ---------------------------- | --------------------------------------------------- |
| `.github/labels.json`        | A list of labels with name, color, and description. |
| `eng/github/sync-labels.ps1` | The script that compares the file and syncs it.     |

The file starts with ten labels. Change it to the labels of your project.

| Label                                                 | For                                  |
| ----------------------------------------------------- | ------------------------------------ |
| `bug`, `enhancement`, `documentation`                 | The kind of an issue or pull request |
| `priority: high`, `priority: medium`, `priority: low` | The order of work                    |
| `needs-triage`, `blocked`                             | The state of an issue                |
| `dependencies`                                        | Updates of dependencies              |
| `security`                                            | Work that concerns security          |

The names fit the other packs: the forms of `github-issue-forms` set `bug`
and `enhancement`, Dependabot sets `dependencies`, and the configuration of
[`repository-renovate-config`](repository-renovate-config.md) sets
`dependencies` and `security`.

Each entry has three properties:

```json
{
  "name": "bug",
  "color": "d73a4a",
  "description": "Something does not work as described."
}
```

`color` is six hexadecimal digits. `description` has at most 100 characters.

## Compare and sync

The script needs PowerShell 7.4 or later and the
[GitHub CLI](https://cli.github.com) with a sign-in (`gh auth login`).
Earlier versions of PowerShell change an empty description and a text with
quotes on the way to `gh`, so the script does not start with them.

```powershell
./eng/github/sync-labels.ps1
```

This is a dry run. It prints what `-Apply` would do:

```text
  + create 'needs-triage' (#ededed): Nobody has looked at this yet.
  ~ update 'enhancement': color #ffffff -> #a2eeef
  = keep 'wontfix', which is not in the file
sync-labels: 1 to create, 1 to update, 0 to delete in example-org/example.
sync-labels: this was a dry run, and nothing was changed. Run the script with -Apply to change the repository.
```

```powershell
./eng/github/sync-labels.ps1 -Apply
```

`-Apply` creates the labels that are missing and updates those with another
color or description. A second run finds nothing to do.

A label that is on GitHub and not in the file stays. Only `-Apply -Prune`
deletes such labels. Deleting a label removes it from every issue and pull
request, and GitHub cannot bring it back.

| Option        | Use                                                                                |
| ------------- | ---------------------------------------------------------------------------------- |
| `-Apply`      | Change the repository. Without it nothing changes.                                 |
| `-Prune`      | Count labels that are not in the file as a difference. With `-Apply`, delete them. |
| `-Repository` | The repository as `owner/name`. The default is the one of this folder.             |
| `-File`       | Another labels file.                                                               |

| Rights                   | Needed for  |
| ------------------------ | ----------- |
| Read access              | The dry run |
| The Write role or higher | `-Apply`    |

The Triage role is not enough. It can put a label on an issue or a pull
request, and it cannot create, edit, or delete a label. See
[Repository roles for an organization](https://docs.github.com/en/organizations/managing-user-access-to-your-organizations-repositories/managing-repository-roles/repository-roles-for-an-organization).

| Exit code | Meaning                                                                            |
| --------- | ---------------------------------------------------------------------------------- |
| `0`       | GitHub matches the file, or `-Apply` succeeded.                                    |
| `1`       | The dry run found a difference.                                                    |
| `2`       | The script could not run: no `gh`, no sign-in, no rights, or a file with an error. |

## Parameters

None.

## How it shares files

`.github/labels.json` belongs to the project. Luna creates it when it is
missing and keeps an existing file unchanged.

## Known limits

- **Renaming.** The script finds a label by its name, without regard to upper
  and lower case. A label with a new name in the file is a new label. Rename
  the label on GitHub first, then in the file.
- **1000 labels.** The script reads the first 1000 labels of a repository.
- **Names.** A name can start with `-`. A name that is empty, has a space at
  an end, or is longer than 50 characters stops the script.
- **Labels of an organization.** Default labels of an organization apply to
  new repositories only. The script does not change them.
- **`ready-to-merge`.** The file does not have the label that
  `github-pull-request-gate-workflow` starts on. Add it when you use that
  pack.

## What uninstall leaves

`luna uninstall github-labels` deletes the script. It deletes
`.github/labels.json` only when Luna created it and you did not change it.
Labels on GitHub stay. Uninstall stops with
`Managed target '.github/labels.json' has changed` when you edited the file
that Luna created. Rename the file, run the uninstall again, and give the
file its name back when you want to keep it.
