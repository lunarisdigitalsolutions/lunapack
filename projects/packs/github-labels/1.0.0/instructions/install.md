## Compare and sync the labels

The install wrote `.github/labels.json`. It changed nothing on GitHub, and no
hook or workflow syncs the file.

Change the file to the labels that your project uses. Then show the
difference between the file and the repository on GitHub:

```sh
pwsh ./eng/github/sync-labels.ps1
```

This is a dry run. It needs the GitHub CLI (`gh`) and a sign-in that can read
the repository.

Create the missing labels and update the others. This needs the Triage role
or higher on the repository:

```sh
pwsh ./eng/github/sync-labels.ps1 -Apply
```

Labels that are not in the file stay. The script deletes them only with
`-Apply -Prune`.
