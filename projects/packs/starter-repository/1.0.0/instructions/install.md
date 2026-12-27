## Finish the repository setup

This list is the one to follow. The notes above it come from the parts
inside the foundations, and they describe each part on its own.

The install wrote files only. It changed nothing on GitHub.

### Now

Run these commands from the repository root, with PowerShell 7.4 or later:

```sh
npm install
pwsh ./init.ps1
pwsh ./lint.ps1
```

`npm install` installs the tools, enables the Git hooks in this clone, and
writes `package-lock.json`. Every developer runs it once after cloning.
Commit `package.json`, `package-lock.json`, and the installed files with a
conventional message, such as `build: Add the repository starter`. The
checks of a pull request and the update tool read the lock file.

### After the first push

Open a first pull request, and wait until the job `Required checks` has
reported once. Then look at the difference between the ruleset file and
GitHub, and apply the file when the difference is what you want. `-Apply`
needs admin rights on the repository:

```sh
pwsh ./eng/github/apply-ruleset.ps1
pwsh ./eng/github/apply-ruleset.ps1 -Apply
```

Do the same for the labels:

```sh
pwsh ./eng/github/sync-labels.ps1
pwsh ./eng/github/sync-labels.ps1 -Apply
```

When you run a failed job of a pull request again, run the job
`Required checks` again as well. It does not start on its own.

### What is left to you

- Fill in the sections of `README.md` and the project rules in `AGENTS.md`,
  below the line `<!-- END Lunapack agent instructions -->`.
- State in `README.md` who owns the repository, or add a licence file. The
  starter installs no licence, because that is a legal decision.
{{~ if updater == "dependabot" }}
- Add an entry to `.github/dependabot.yml` when the repository gets another
  package ecosystem. Dependabot starts when the file is on the default
  branch.
{{~ else if updater == "renovate" }}
- Set up Renovate for the repository. `renovate.json` configures Renovate and
  does not run it.
{{~ else }}
- Decide how the repository gets its dependency updates. The starter
  installed no update tool.
{{~ end }}
- Add a server to `.mcp.json` only with an exact version and without a
  secret.
{{~ if tier != "foundational" }}
- Review `SECURITY.md` and `eng/security/license-policy.json`. No workflow
  runs the licence check yet, and `pwsh ./eng/security/license-check.ps1`
  reports three packages of the installed tools. The page of the pack shows
  how to turn the check on.
{{~ end }}
{{~ if defaultOwner != "" }}
- Add narrower rules to `.github/CODEOWNERS`, below the line
  `# END Lunapack code owners`. The ruleset file requires a review by a code
  owner.
{{~ else }}
- No file names a reviewer for `AGENTS.md`, `.mcp.json`, or any other file.
  The pack `repository-codeowners` adds one later. The page of the pack shows
  the two steps.
{{~ end }}

The page of the pack `starter-repository` says what each part does and what
the starter leaves out.
