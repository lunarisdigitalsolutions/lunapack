# starter-dotnet-library

Start a .NET 10 library in an empty Git repository. The first build produces
a library and a test assembly. The packaging step produces a local NuGet
archive and an inventory. Publishing is a separate, opt-in GitHub job.

Use PowerShell 7.4 or later, Git, and SDK 10.0.405 or a later patch in that
feature band. From the repository root:

```powershell
luna install starter-dotnet-library@1.0.0 --scripts skip
pwsh ./init.ps1
dotnet build -c Release
pwsh ./format.ps1
pwsh ./lint.ps1
pwsh ./test.ps1
pwsh ./eng/github/pack-nuget.ps1
```

`init.ps1` restores tools and activates Husky. The sample runs seven test
cases. Look in `artifacts/test-results/` for coverage and `artifacts/nuget/`
for `Example.Library.1.0.0.nupkg` and `bom.json`. Move the package directory
before packing again. Review and commit both `packages.lock.json` files with
the installed files. Build outputs stay out of Git.

## What it installs

- [The solution and sample](dotnet-library.md) live in `Library.slnx`, `src/`
  and `tests/`. The library has XML documentation, a package guide and a
  changelog. Replace the page-counting example with your own API.
- [The .NET repository](dotnet-repository.md) supplies shared build settings,
  analyzers, NuGet policy, CSharpier, editor settings and Git hooks. The
  starter also adds a README overview and Git attributes.
- [The testing foundation](foundation-dotnet-testing.md) runs TUnit and
  collects line and branch coverage. Its tier matches the starter.
- [The .NET CI workflow](github-ci-dotnet.md) checks pull requests. The
  [workflow checks](github-workflow-hygiene.md) verify action pins and run
  actionlint and zizmor. Run `pwsh ./eng/github/workflow-hygiene.ps1` to
  check them locally. The first run downloads both tools.
- [The package workflow](github-publish-nuget.md) checks the public API,
  archive contents and version. [Release notes](release-notes.md) can draft
  a GitHub release on request.

## Choices

The default `tier=foundational` includes the working unit tests. `tier=core`
adds integration, API and architecture testing support. `tier=advanced` also
adds Stryker for manual mutation tests. The library, CI and publishing
workflow are identical across tiers. No tier starts a database for the sample.

```powershell
luna install starter-dotnet-library@1.0.0 -p tier=core -p testDatabase=postgresql -p updater=renovate --scripts skip
```

- `projectName` sets the README title, default `Example Library`. It never
  becomes a package ID, file path or C# identifier. The editor's `solutionPath`
  defaults to `.`.
- `testDatabase` selects `sqlserver` (default) or `postgresql` at `core` and
  `advanced`. Tests that use the database helpers need a Linux container engine.
- `updater` selects `dependabot` (default), `renovate` or `none`. The first
  two wait five days for routine updates. Enable Renovate separately. The
  NuGet configuration records 120 hours; the .NET 10 SDK does not enforce this
  setting. Review lock changes, including transitive packages.
- `ecosystems` defaults to `github-actions` and `nuget` for Dependabot. Repeat
  `-p ecosystems=<name>` for each value to replace the list. `npm` and `docker`
  are also available.

## Alongside other packs

The library alone needs no npm packages. To include the documentation,
security and agent setup of [the repository starter](starter-repository.md),
install it first in a fresh repository:

```powershell
luna install starter-repository@1.0.0 -p projectName="Page count" -p ecosystems=github-actions -p ecosystems=npm -p ecosystems=nuget --scripts skip
luna install starter-dotnet-library@1.0.0 --scripts skip
npm install
pwsh ./init.ps1
```

Activate the npm hooks before .NET initialization. Commit `package-lock.json`
as well. The library keeps existing settings, including a testing foundation's
database choice. Use `-p updater=none` if another service already manages
updates. Existing Dependabot files stay unchanged; add NuGet there if needed.
Use matching [testing pack versions](foundation-dotnet-testing.md#changes-in-101).

## Release and removal

Change the example ID and review the version, authors, license, description,
package guide and release notes. Follow [the publishing setup](github-publish-nuget.md#enable-publishing)
to authorize a release. The install changes no GitHub or registry settings.

Before `luna uninstall starter-dotnet-library`, follow the [Husky cleanup steps](dotnet-husky.md)
if removing the active hook manager. Save your work first. Uninstall removes
unchanged managed files and sections and keeps separately installed packs.
It can leave empty section files, JSON entries in `global.json`,
`dotnet-tools.json` and `.vscode/`, generated lock files and build output.
Review those files and any modified sample files before deleting them.
