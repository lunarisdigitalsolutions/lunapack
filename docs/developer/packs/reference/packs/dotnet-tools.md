# dotnet-tools

```powershell
luna install dotnet-tools@1.0.0
pwsh ./init.ps1
```

The pack combines `dotnet-csharpier` with
[repository-tasks](repository-tasks.md). It takes no parameters. CSharpier
1.4.3 shares the root `dotnet-tools.json` manifest with other local tools.
The JSON merge keeps unrelated tool entries.

With PowerShell 7 and the .NET SDK installed, run initialization after cloning
or changing the manifest. `eng/tasks/init.d/10-dotnet-tools.ps1` runs
`dotnet tool restore --tool-manifest dotnet-tools.json`. A failed restore
stops initialization before hook setup.

`luna uninstall dotnet-tools` removes the restore step when no other install
needs it. Luna retains merged JSON keys. Use `dotnet tool uninstall csharpier`
if the repository no longer needs it.
