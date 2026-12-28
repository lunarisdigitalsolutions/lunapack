# dotnet-nuget-policy

```powershell
luna install dotnet-nuget-policy@1.0.0
```

The pack includes `dotnet-project` and has no parameters. A new `nuget.config`
clears inherited feeds and maps `*` to nuget.org. The five-day minimum age
applies when SDK 11 or later selects versions for package additions or
updates. SDK 10 and ordinary restores do not enforce it.

Luna keeps an existing `nuget.config`. Check for differently capitalized
filenames on case-sensitive systems and consolidate them before restoring.
Map private prefixes to their own feed before using private packages.

`eng/build/nuget-policy.props` enables lock files and audits direct and
transitive packages. Findings at every severity fail restore. If you already
have `Directory.Build.props`, make sure it imports `eng/build/*.props`.

1. Run `dotnet restore` locally in the solution directory.
2. Review and commit each project's `packages.lock.json`.
3. Run `dotnet restore --locked-mode` in CI. Setting `CI=true` also enables
   locked mode. After an intentional dependency change, repeat steps 1 and 2.

`luna uninstall dotnet-nuget-policy` removes the pack's unchanged files.
Generated lock files remain. The shared build pack also enables lock files
and locked CI restores while installed.
