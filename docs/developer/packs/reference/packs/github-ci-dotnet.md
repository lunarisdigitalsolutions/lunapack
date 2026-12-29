# github-ci-dotnet

Restores, builds, lints and tests a .NET repository on every pull request and
in a merge queue. The job is called `Check .NET solution`.

```powershell
luna install github-ci-dotnet@1.0.0
```

The pack has no parameters. It includes
[`github-format-check`](github-format-check.md), which brings the
[root tasks](repository-tasks.md), and
[`github-required-check`](github-required-check.md).

| File                              | Adds                                                        |
| --------------------------------- | ----------------------------------------------------------- |
| `.github/workflows/ci-dotnet.yml` | The workflow `.NET CI`                                      |
| `eng/github/ci-dotnet.ps1`        | The locked restore, the build, and the check that tests ran |

## Prepare the repository

1. Install [`dotnet-repository`](dotnet-repository.md) for lock files, NuGet
   audit and analyzers, and
   [`foundation-dotnet-testing`](foundation-dotnet-testing.md) for the test and
   coverage steps. The workflow also runs with a setup of your own.
2. Run `dotnet restore`, and commit the `packages.lock.json` of every project.
3. Commit a solution that contains every project. The job restores and builds
   each `.sln` and `.slnx` file, or each project when there is no solution.
4. Add at least one test project.
5. When the repository has a `package.json`, for example from
   [`starter-repository`](starter-repository.md), run `npm install` and commit
   `package-lock.json`. Without that file the job skips `npm ci`, and lint
   steps that need Node.js tools fail.

Do this before you merge the workflow. The install shows the same steps.

## What runs

| Step                 | Command                                  | Fails when                                                                           |
| -------------------- | ---------------------------------------- | ------------------------------------------------------------------------------------ |
| Restore              | `./eng/github/ci-dotnet.ps1 restore`     | A lock file is not committed or stale, or your NuGet audit settings report a finding |
| Initialize           | `./init.ps1`                             | A local tool cannot be restored. Git hooks are not set up                            |
| Build and analyze    | `./eng/github/ci-dotnet.ps1 build`       | There is an error or a warning of the compiler, an analyzer or the build             |
| Lint                 | `./lint.ps1`                             | A lint step of another pack fails                                                    |
| Remove old results   | `./eng/github/ci-dotnet.ps1 clear-tests` | `artifacts/test-results/` cannot be removed                                          |
| Test                 | `./test.ps1`                             | A test fails                                                                         |
| Check that tests ran | `./eng/github/ci-dotnet.ps1 check-tests` | The TRX reports of this run count no executed test                                   |

The build and the tests use the default configuration, `Debug`, so that the
project is built once. `actions/setup-dotnet` installs the SDK of
`global.json`.

## Node.js packages

When the repository has a `package-lock.json`, the job also sets up Node.js 26
and npm 11.21.3, as [`github-ci-web`](github-ci-web.md) does, and runs
`npm ci --strict-allow-scripts --dangerously-allow-all-scripts=false` after the
locked restore. The install script of a package runs only when
`allowScripts` in `package.json` allows it, and a denied one is skipped. A
package with a script that nobody reviewed fails the job, with or without
[`web-npm-policy`](web-npm-policy.md). Run `npm install-scripts approve` or
`npm install-scripts deny` for it, and commit `package.json`. The setting
`dangerously-allow-all-scripts` in `.npmrc` has no effect in this job.

The Ubuntu runner has Docker, so tests with a database in a container run
without more setup.

The test step sets `TestingPlatformCommandLineArguments` to `--report-trx`, so
that each test project of the test step writes a TRX report. A project that sets
this property itself must keep that option.

Download `dotnet-test-results` from the workflow run. It has the test reports
and the Cobertura files, also after a failed test, for seven days.

## Without lock files or tests

The job fails in both cases, and the message says what to add.

- **No committed lock file.** `dotnet restore --locked-mode` accepts a missing lock file
  and writes a new one. The script therefore looks for the file of every
  committed project first, also of a project that is in no solution.
- **No executed test.** `./test.ps1` succeeds when there is nothing to run. The
  job does not, because a build without tests says little about a change.
  Skipped tests do not count, and results from before the run are removed. A
  test step of your own must write TRX reports to `artifacts/test-results/`.
- **No project at all.** The job fails until the first project is committed.

## Share the checks

`Required checks` waits for this job without more setup. Require only that job
in the ruleset. The install changes no setting on GitHub.

[`github-ci-web`](github-ci-web.md) can be installed next to this pack. Both
jobs run the root tasks, so each of them runs the .NET and the web steps. The
job of `github-ci-web@1.0.0` sets up no .NET SDK. Its .NET steps fail when the
runner image does not have an SDK that `global.json` accepts.

## Known limits

- The job runs code of the pull request. It has a read-only token and no
  secrets. Do not add one.
- `NuGetLockFilePath` is not supported. The lock file must be next to the
  project.
- A project that is in no solution is not built, unless it is a test project
  that the test step finds.
- A private feed needs a sign-in that the workflow does not have.

## What uninstall leaves

`luna uninstall github-ci-dotnet` removes the workflow and the script. Checks
that another pack uses stay, and so do the lock files.
