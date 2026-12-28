# dotnet-repository

Use this composite for a .NET 10 repository. It installs the SDK pin, ignore
rules, EditorConfig, CSharpier, shared build and package settings, and VS Code
configuration from version 1.0.0. Version 1.1.0 adds four packs:

- [dotnet-nuget-policy](dotnet-nuget-policy.md) restricts feeds, locks CI
  restores and fails restores on vulnerability findings.
- [dotnet-banned-apis](dotnet-banned-apis.md) rejects direct clock reads in C#.
- [dotnet-tools](dotnet-tools.md) restores local tools during initialization.
- [dotnet-husky](dotnet-husky.md) runs pre-commit steps without requiring npm.

```powershell
luna install dotnet-repository@1.1.0
pwsh ./init.ps1
```

Run initialization in a Git clone with PowerShell 7 and SDK 10.0.405 or a
later patch in the same feature band. Check the NuGet configuration before
restoring tools or packages, especially if you use private feeds. For an
existing build configuration, check that `Directory.Build.props` imports
`eng/build/*.props` and review `Directory.Packages.props` for missing versions.
Restore the solution locally and commit the resulting lock files.

The composite adds no parameters or tiers. The VS Code pack still accepts
`solutionPath` (default `.`). To keep the earlier behavior, install
`dotnet-repository@1.0.0`.

Before `luna uninstall dotnet-repository`, follow the [hook cleanup
instructions](dotnet-husky.md). Luna keeps merged JSON values, files that
were already present and dependencies still required by other installs.
Review lock files separately after changing the build dependencies.
