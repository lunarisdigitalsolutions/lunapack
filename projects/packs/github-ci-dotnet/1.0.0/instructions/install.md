## Prepare the repository before the first run

The job fails on a repository that is not ready. Commit these before you merge
the workflow:

1. A .NET project, and a solution that contains every project.
2. The `packages.lock.json` of every project. Set `RestorePackagesWithLockFile`
   to `true`, as the pack `dotnet-repository` does, and run `dotnet restore`.
3. A test project, for example with the pack `foundation-dotnet-testing`.
4. When the repository has a `package.json`, its `package-lock.json`. Run
   `npm install` to create it. Without that file the job skips `npm ci`, and
   lint steps that need Node.js tools fail.
