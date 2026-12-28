Run `pwsh ./init.ps1` in each clone. Keep the existing hook manager when
one is configured and have it run `.husky/pre-commit.d/*.sh` in order.
Before removal, run `git config --local --unset core.hooksPath '^\.husky/dotnet$'`
if this pack installed the hooks.
