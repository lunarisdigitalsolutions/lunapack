## Build and test the library

Run `pwsh ./init.ps1`, `dotnet build Library.slnx`, `pwsh ./format.ps1`,
`pwsh ./lint.ps1` and `pwsh ./test.ps1` in a Git clone. Commit the NuGet
lock files. If an npm hook manager owns the hooks, install its packages
before running `init.ps1`.

Use `dotnet pack Library.slnx -c Release` to make a local package. Review the
example code, package ID, authors, license, description, package guide and
release notes before distributing anything.
