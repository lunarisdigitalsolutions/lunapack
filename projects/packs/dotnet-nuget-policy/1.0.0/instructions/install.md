Review the root NuGet configuration before restoring. Keep one configuration
file and map any private package prefixes to their own feed. Luna preserves
an existing `nuget.config`.

Run `dotnet restore` locally, review and commit each `packages.lock.json`,
then run `dotnet restore --locked-mode` in CI.
