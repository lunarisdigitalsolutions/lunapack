# dotnet-husky

```powershell
luna install dotnet-husky@1.0.0
pwsh ./init.ps1
```

Run initialization in each Git clone with PowerShell 7 and the .NET SDK.
The pack has no parameters. It includes [dotnet-tools](dotnet-tools.md)
and merges Husky 0.9.2 into `dotnet-tools.json`. It needs no `package.json`.

After tool restore, `eng/tasks/init.d/20-dotnet-husky.ps1` installs Husky in
`.husky/dotnet` and configures the clone's Git hooks path. A `.gitignore`
section excludes generated Husky files. The pre-commit hook runs shell steps
in `.husky/pre-commit.d/` in filename order, starting with tool preparation
at `10-dotnet-tools.sh`. A failed step stops the commit.

If another manager owns the Git hooks path, keep its setup and check that it
runs the shared steps. If `.husky/pre-commit` exists but Git still uses its
default hooks folder, initialization stops: prepare that manager first, then
rerun initialization. This avoids silently leaving both managers inactive or
setting up competing managers. The
[repository foundation](foundation-repository.md) already does this.
Initialization stops if it finds custom hooks in Git's default hooks folder.
Review and integrate them first. Set `HUSKY=0` to skip hook installation.

## Removal

If `git config --local --get core.hooksPath` prints `.husky/dotnet`, run
`git config --local --unset core.hooksPath '^\.husky/dotnet$'` in each clone.
Then run `luna uninstall dotnet-husky`. Luna removes its hook, task step,
shared preparation script and ignore section when no other pack needs them.
Remove generated files under `.husky/dotnet` and run `dotnet tool uninstall husky`
if unused. Luna retains merged manifest entries.
