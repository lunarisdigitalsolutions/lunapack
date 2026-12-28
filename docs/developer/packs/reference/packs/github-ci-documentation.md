# github-ci-documentation

Runs `Check documentation` on every pull request, including changes to
files that Markdown links point to. The pack adds
`.github/workflows/ci-documentation.yml` and takes no parameters.

```powershell
luna install github-ci-documentation@1.0.0
```

## Choose the checks

The Ubuntu job runs `./lint.ps1` from the repository root. Add the
[documentation foundation](foundation-documentation.md) for Markdown and
spelling checks. Its core tier also checks links. Commit `package-lock.json`
when using npm tools. With that file present the job selects Node.js 26
and runs `npm ci --ignore-scripts` before linting.

Without a lock file the job goes straight to linting. The
[root task](repository-tasks.md) runs every installed lint step, including
web checks in a mixed project. With no steps it succeeds without checking
any files. Run `./lint.ps1` locally to see what the project checks.

## Connect the gate

The pack includes [github-format-check](github-format-check.md) and
[github-required-check](github-required-check.md), both at `1.0.0`.
Formatting runs separately as `Check formatting`. The job `Required checks`
reads workflow runs, checks and statuses for the pull request head commit.
It discovers the documentation and formatting jobs automatically, along
with [web CI](github-ci-web.md) when present. Require `Required checks`
in your branch ruleset. Installation changes no GitHub settings.

The [starter](starter-repository.md) and web CI use the same formatting
and gate workflows. `luna uninstall github-ci-documentation` removes the
documentation workflow and keeps dependencies still in use. Installation
stops if a different workflow already occupies the destination path.
