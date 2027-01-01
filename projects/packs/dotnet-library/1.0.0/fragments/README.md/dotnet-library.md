<!-- BEGIN Lunapack .NET library -->

## Build the library

Run these commands at the root of a Git clone with the .NET 10 SDK and
PowerShell 7:

```powershell
pwsh ./init.ps1
dotnet build Library.slnx
pwsh ./format.ps1
pwsh ./lint.ps1
pwsh ./test.ps1
dotnet pack Library.slnx -c Release
```

The last command creates a local package in the library's `bin/Release`
folder. Review and commit each `packages.lock.json` with dependency changes.
Record changes for package users in [the changelog](CHANGELOG.md).

<!-- END Lunapack .NET library -->
