# dotnet-library

Build, test and pack a .NET 10 class library locally. Start in a Git clone
with PowerShell 7 and SDK 10.0.405 or a later patch in that feature band.

```powershell
luna install dotnet-library@1.0.0
pwsh ./init.ps1
dotnet build Library.slnx
pwsh ./format.ps1
pwsh ./lint.ps1
pwsh ./test.ps1
dotnet pack Library.slnx -c Release
```

The package is `src/Example.Library/bin/Release/Example.Library.1.0.0.nupkg`.
The test assembly stays out of it. Review and commit the `packages.lock.json`
files created by the first build.

## What you get

- `Library.slnx` contains a project under `src/` and a TUnit project under
  `tests/`. The sample counts pages, including a partial last page. Tests
  cover empty and invalid inputs and a count near the integer limit.
- [`dotnet-repository`](dotnet-repository.md) supplies the SDK selection,
  build settings, NuGet policy, tools and Husky. [`dotnet-testing`](dotnet-testing.md)
  supplies the test runner. The library adds no parameters of its own.
- `format.ps1` runs CSharpier on `src/` and `tests/`. `lint.ps1` checks
  formatting. Both honor `-Scope staged` and `-Scope changed` for C# source
  and project files. The pre-commit step runs the staged lint checks. The
  compiler and analyzers run during the build.
- The package includes XML documentation and `src/Example.Library/PACKAGE.md`.
  The repository README gets a separate build section. Keep `CHANGELOG.md`
  for your release history.

Replace the example and set the package ID, version, authors, license,
description and release notes in the library project before distribution.
If you rename a project, update the solution, project reference and namespaces
together. Keep the `.UnitTests` suffix.

## Existing files and removal

The solution, sample files and changelog keep existing files at the same
paths. Review how they fit together if any already existed. A collision at a
new task or hook path stops the install. If npm already manages the hooks,
install its packages before `init.ps1`.

Before `luna uninstall dotnet-library`, follow the [Husky cleanup steps](dotnet-husky.md)
if this install activated the hooks. Keep a copy of your work: Luna protects
modified managed files and removes unchanged sample files it created. It
leaves generated lock files, merged JSON settings and any empty file left
after a section is removed.
