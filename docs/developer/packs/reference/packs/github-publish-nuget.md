# github-publish-nuget

Build a NuGet package, inspect its contents and compare its public API with
the latest stable version on NuGet.org. The workflow runs on pushes to `main`
and on manual dispatch. Both keep the package as an artifact by default.

```powershell
luna install github-publish-nuget@1.0.0
pwsh ./init.ps1
dotnet build -c Release
pwsh ./test.ps1
pwsh ./eng/github/pack-nuget.ps1
```

The last command checks the existing Release build. It writes the archive and
a CycloneDX inventory (`bom.json`) to `artifacts/nuget/`. Move that directory
before running it again. The script has no upload command.

## Requirements

Use PowerShell 7.4 or later and a root .NET 10 solution with `global.json`,
one library at `src/<name>/<name>.csproj`, and tests that write TRX reports.
The [example library](dotnet-library.md) provides this layout. Commit the
NuGet lock file for every project. The pack includes
[`github-ci-dotnet`](github-ci-dotnet.md) and [`dotnet-tools`](dotnet-tools.md)
and adds no parameters.

If the shared `init.ps1` or `test.ps1` tasks use Node.js tools, commit the root
`package-lock.json` as well. The workflow installs those dependencies before
initialization and runs only the dependency install scripts approved in
`package.json`. Without an npm lock file, the workflow skips Node.js setup.

The library targets one framework. Set a stable `major.minor.patch` version,
generate XML documentation and pack `PACKAGE.md` at the archive root. Review
the package metadata, license, release notes and file list before distribution.

## What stops a release

- The workflow requires a locked restore, a Release build without warnings and
  at least one executed test. It checks the current run's reports.
- `Example.Library` is for local use. It skips the registry lookup and cannot
  be published. For any other package ID, the script reads public version
  metadata from NuGet.org. A missing package or a history with only previews
  has no stable baseline. A failed lookup stops the build.
- Within the same major version, the .NET SDK compares the public API with the
  latest stable package. A breaking change fails validation. Use a new major
  version for an intentional break and document the migration. An older
  version fails; a repeat of the current version can only be checked.
- Each archive must contain exactly the NuGet metadata, one library DLL,
  its XML documentation and `PACKAGE.md`. Review `eng/github/pack-nuget.ps1`
  before changing the package layout.

## Enable publishing

1. Protect the GitHub environment `nuget` with reviewers and allow only `main`.
   Set its `NUGET_USER` variable to the NuGet.org account name.
2. Configure [NuGet trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)
   for that account, repository, `publish-nuget.yml` and environment.
3. In GitHub Actions, choose **Check and publish NuGet**, select `main` and
   request `publish`. Inspect the `nuget-package` artifact of that run before
   approving the environment. The job obtains a short-lived key and uploads
   that archive. The workflow keeps the artifact for 30 days.

`luna uninstall github-publish-nuget` removes the unmodified workflow, script
and ignore section. Luna retains merged tool entries in `dotnet-tools.json`.
Remove unused tools, local artifacts and the registry policy separately.
