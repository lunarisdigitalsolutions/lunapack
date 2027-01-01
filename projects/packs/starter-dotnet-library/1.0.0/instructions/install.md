## Check the new library

Use Git, PowerShell 7.4 or later and the .NET 10 SDK selected by `global.json`.
In a repository with npm hooks, install the Node.js packages first. The
library alone needs no npm setup.

```powershell
pwsh ./init.ps1
dotnet build -c Release
pwsh ./format.ps1
pwsh ./lint.ps1
pwsh ./test.ps1
pwsh ./eng/github/workflow-hygiene.ps1
pwsh ./eng/github/pack-nuget.ps1
```

Review the archive and `bom.json` in `artifacts/nuget/`. Move this directory
before packing again. Commit the solution, tests, both `packages.lock.json`
files, shared build settings and workflows. Review the line endings, README
and update configuration. Enable Renovate separately if you selected it.

Replace the sample API and review the package ID, version, authors, license,
description and `PACKAGE.md`. Record changes in `CHANGELOG.md`. The release
notes workflow can draft a GitHub release for review.

The install changes no GitHub settings. A push to `main` checks the package.
Before requesting publication, protect the `nuget` environment with reviewers
and a `main` branch rule, set its `NUGET_USER` variable and configure trusted
publishing on NuGet.org for this repository, `publish-nuget.yml` and that
environment. Publication needs a manual run from `main` with `publish` selected.
