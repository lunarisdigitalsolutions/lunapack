# foundation-dotnet-testing

Sets up the tests of a .NET repository. The name of a test project selects its
packages, and `./test.ps1` runs all test projects and prints the coverage.

```powershell
luna install foundation-dotnet-testing@1.0.1
luna install foundation-dotnet-testing@1.0.1 -p tier=core -p testDatabase=postgresql
```

## What it installs

| Pack                                                        | Tier               | Adds                                                 |
| ----------------------------------------------------------- | ------------------ | ---------------------------------------------------- |
| [`dotnet-testing`](dotnet-testing.md)                       | Every tier         | Roles from project names, TUnit, and the `test` step |
| [`dotnet-coverage`](dotnet-coverage.md)                     | Every tier         | Line and branch coverage without a limit             |
| [`dotnet-integration-tests`](dotnet-integration-tests.md)   | `core`, `advanced` | A database in a container, and a host for API tests  |
| [`dotnet-architecture-tests`](dotnet-architecture-tests.md) | `core`, `advanced` | ArchUnitNET for rules about layers and dependencies  |
| [`dotnet-mutation-tests`](dotnet-mutation-tests.md)         | `advanced`         | Stryker.NET, run on demand. The result is advisory   |

## Parameters

| Parameter      | Type | Default        | Values                                                     |
| -------------- | ---- | -------------- | ---------------------------------------------------------- |
| `tier`         | enum | `foundational` | `foundational`, `core`, `advanced`. Each installs more     |
| `testDatabase` | enum | `sqlserver`    | `sqlserver`, `postgresql`. Only with `core` and `advanced` |

Luna does not apply a new value to an installed pack. To move to a higher tier
later, install the pack that you need on its own, for example
`luna install dotnet-integration-tests@1.0.1`.

## Changes in 1.0.1

- `dotnet-testing` checks roles before filtering projects, recognizes TUnit
  regardless of package ID casing and clears reports even for an empty run.
  Paths with special characters and paths differing only by case stay distinct.
- `dotnet-integration-tests` limits database packages and C# helpers to the
  relevant projects, including projects at the root. The helpers work without
  implicit usings and hold a database until the test instance finishes cleanup.
- `dotnet-coverage`, `dotnet-architecture-tests` and `dotnet-mutation-tests`
  each require `dotnet-testing@1.0.1`. `foundation-dotnet-testing` selects the
  matching versions at every tier.

Keep the foundation and any separately installed testing packs at the same
version. When upgrading from `1.0.0`, check that each application which uses a
database driver declares [its own version](dotnet-integration-tests.md#what-it-adds).

Repeat any non-default choices on update. Otherwise Luna uses the defaults
and can remove higher-tier files. For example, for an advanced installation
with PostgreSQL:

```powershell
luna update foundation-dotnet-testing@1.0.1 --parameter tier=advanced --parameter testDatabase=postgresql
```

## Requirements

- The .NET 10 SDK or later, Git, and PowerShell 7.
- For integration and API tests, Docker or a compatible engine that runs Linux
  containers.

## Install next to other packs

The pack installs next to [`dotnet-repository`](dotnet-repository.md) and
[`starter-repository`](starter-repository.md):

```powershell
luna install starter-repository@1.0.0 -p projectName="My project"
luna install dotnet-repository@1.1.0
luna install foundation-dotnet-testing@1.0.1 -p tier=core
```

It does not select an SDK version. `dotnet-repository` does.

In a repository that already has `Directory.Build.props` or
`Directory.Packages.props`, add
[the two imports](dotnet-testing.md#in-a-repository-that-already-has-files).

## What uninstall leaves

`luna uninstall foundation-dotnet-testing` removes the files of the packs. Luna
does not remove merged JSON values: the runner in `global.json`, and with
`advanced` the entries `dotnet-stryker` and `csharpier` in `dotnet-tools.json`.
Your test projects stay and lose the packages that their role added. Restore
the solution to update the lock files.
