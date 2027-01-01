# dotnet-testing

Gives each .NET test project a role from its name, adds the packages of that
role, and runs the tests from the root `test` task.

```powershell
luna install dotnet-testing@1.0.1
```

The pack has no parameters. It needs the .NET 10 SDK or later, Git, and
PowerShell 7. It includes `dotnet-project` and
[`repository-tasks`](repository-tasks.md).

## Roles

| End of the project name | `TestRole`     | Packages                                                                        |
| ----------------------- | -------------- | ------------------------------------------------------------------------------- |
| `.UnitTests`            | `unit`         | [TUnit](https://tunit.dev/)                                                     |
| `.IntegrationTests`     | `integration`  | TUnit, and those of [`dotnet-integration-tests`](dotnet-integration-tests.md)   |
| `.ApiTests`             | `api`          | The same as `integration`                                                       |
| `.ArchitectureTests`    | `architecture` | TUnit, and those of [`dotnet-architecture-tests`](dotnet-architecture-tests.md) |

The project file only names the project under test:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="../../src/Shop/Shop.csproj" />
  </ItemGroup>
</Project>
```

A test project is not packed, and the analyzer rules `CA2007` and `MA0004`
about `ConfigureAwait` are off in it.

A `PackageReference` that the project file already has for one of these packages
stays as it is.

## The check of the roles

Restore, build and `./test.ps1` check the role. The task validates every
project that imports the pack before it selects roles, including projects
whose names do not end in `Tests`. NuGet package IDs are case insensitive.

| Code          | Reason                                                                             |
| ------------- | ---------------------------------------------------------------------------------- |
| `TESTROLE001` | The name looks like a test project and gives no role or two, such as `Shop.Tests`. |
| `TESTROLE002` | `TestRole` is set to a value that differs from the name.                           |
| `TESTROLE003` | A project without a role references a test framework.                              |
| `TESTROLE004` | A project with a role references another test framework than TUnit.                |

A project that sets up its own tests, such as end-to-end tests or tests that
still use another framework, opts out in its project file:

```xml
<PropertyGroup>
  <TestRole>custom</TestRole>
</PropertyGroup>
```

The project then gets no package from a role, and none from the shared build file
that adds TUnit by name. Reference what it needs. `./test.ps1` does not run it.

## Run the tests

`./test.ps1` runs every test project, also when one fails, and fails at the
end. A project without a test fails. `dotnet test` works as usual.

| Environment variable  | Effect                                                                                       |
| --------------------- | -------------------------------------------------------------------------------------------- |
| `TEST_DOTNET_ROLES`   | Runs only these roles, such as `unit,architecture`. A role without a project fails the task. |
| `TEST_DOTNET_TIMEOUT` | The time limit for one project. The default is `10m`.                                        |

Each run clears `artifacts/test-results/` before looking for projects, even
when every project opts out. Git ignores this directory.

On Linux, directories can contain quotes, tabs and line breaks. The task runs
those projects from their directory with temporary build output. Keep these
characters out of the project file name itself. The SDK can drop them when it
builds, so the task reports the file and asks you to rename it.
The task also rejects a literal backslash anywhere in a project path.
PowerShell treats it as a directory separator even on Linux.

## In a repository that already has files

Luna keeps an existing `Directory.Build.props` and `Directory.Packages.props`.
Add this line before `</Project>` in `Directory.Build.props`:

```xml
<Import Project="$(MSBuildThisFileDirectory)eng/build/*.props" />
```

And this one after the versions in `Directory.Packages.props`, which must turn
on central package management:

```xml
<Import Project="$(MSBuildThisFileDirectory)eng/packages/*.props" />
```

`./test.ps1` fails when the first import is missing. A version that is in your
file before the import wins over the version of the pack.

`global.json` receives `Microsoft.Testing.Platform` as the test runner. This
applies to every test project in the repository. A project that needs VSTest
does not run with `dotnet test` any more.

## What uninstall leaves

The runner in `global.json`. Restore the solution to update the lock files.
