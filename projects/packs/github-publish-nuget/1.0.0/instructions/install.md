## Check a NuGet package

Commit the solution, the library under `src/`, tests and lock files. A push
to `main` builds and checks the package. A manual run also stops there by
default. Review the archive and `bom.json` before a release.

Replace the example package ID and metadata. Protect a GitHub environment
named `nuget` with reviewers and a `main` branch rule. Set its `NUGET_USER`
variable to the NuGet.org account and configure trusted publishing for this
repository, `publish-nuget.yml` and that environment. Only a manual run from
`main` with `publish` selected can send the package to NuGet.org.
