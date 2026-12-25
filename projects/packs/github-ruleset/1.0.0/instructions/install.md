## Compare and apply the ruleset

The install wrote `.github/rulesets/default-branch.json`. It changed nothing
on GitHub, and no hook or workflow applies the file.

Show the difference between the file and the repository on GitHub:

```sh
pwsh ./eng/github/apply-ruleset.ps1
```

This is a dry run. It needs PowerShell 7.4 or later, the GitHub CLI (`gh`),
and a sign-in that can read the repository.

The ruleset requires the status check `Required checks`, or the name that you
passed as `requiredCheck`. Apply the ruleset only when a workflow reports that
check for every pull request, for example the workflow of the pack
`github-required-check`. Without it, no pull request can merge.

Apply the file when the difference is what you want. This needs admin rights
on the repository:

```sh
pwsh ./eng/github/apply-ruleset.ps1 -Apply
```
