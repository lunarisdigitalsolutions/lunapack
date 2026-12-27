## Finish the repository setup

The install wrote files only. It changed nothing on GitHub.

### Now

Run these commands from the repository root, with PowerShell 7.4 or later:

```sh
npm install
pwsh ./init.ps1
pwsh ./lint.ps1
```

`npm install` installs the tools and enables the Git hooks in this clone.
Every developer runs it once after cloning. Commit `package.json`, the lock
file, and the installed files with a conventional message, such as
`build: Add the repository starter`.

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

### What is left to you

- Fill in the sections of `README.md` and the project rules in `AGENTS.md`.
{{~ if updater == "dependabot" }}
- Add an entry to `.github/dependabot.yml` when the repository gets another
  package ecosystem.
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
- Review `SECURITY.md` and `eng/security/license-policy.json`.
{{~ end }}
{{~ if tier == "advanced" }}
- Add narrower rules to `.github/CODEOWNERS`, below the section of the
  default owner.
{{~ end }}

The page of the pack `starter-repository` says what each part does and what
the starter leaves out.
