# github-dependency-scan-workflow

Checks dependencies for known vulnerabilities in GitHub Actions, for every
pull request and once a day. The job fails on a finding of severity high or
critical.

```powershell
luna install github-dependency-scan-workflow@1.0.0
```

## What it installs

| Pack or file                                              | Adds                                                           |
| --------------------------------------------------------- | -------------------------------------------------------------- |
| [`security-dependency-scan`](security-dependency-scan.md) | The scan script and the exceptions file.                       |
| `.github/workflows/dependency-scan.yml`                   | The workflow `Dependency scan` with the job `dependency-scan`. |

The job runs `./eng/security/dependency-scan.ps1`, the same script that
developers run.

| Property    | Value                                                                                 |
| ----------- | ------------------------------------------------------------------------------------- |
| Runs on     | Every pull request, every day at 04:23 UTC on the default branch, and on request      |
| Runner      | `ubuntu-latest`, which has PowerShell 7, npm, and a .NET SDK                          |
| Permissions | `contents: read`                                                                      |
| Actions     | `actions/checkout` 7.0.1 and `actions/setup-dotnet` 6.1.0, pinned to full commit SHAs |
| Fails when  | A finding of severity high or critical is not accepted, or a scan cannot run          |

The daily run exists because a new advisory can affect code that did not
change. GitHub sends the result of a scheduled run to the person who last
changed the schedule of the workflow. Decide who reads it.

When the repository has a `global.json`, the job installs the .NET SDK that it
names. Otherwise the scan uses the SDK of the runner. The job installs no
Node.js version, because `npm audit` reads only the lock file.

### After the install

- To stop a merge on a finding, make the job `Scan dependencies` a required
  status check of the default branch. The pack cannot change repository
  settings.
- When a registry or a feed needs credentials, add a step that signs in
  before the scan, with a secret of the repository.

## Parameters

None.

## Known limits

- A new advisory fails the pull requests of everyone until the package is
  updated or the advisory is accepted in
  `eng/security/dependency-scan-exceptions.json`.
- GitHub turns off the schedule of a workflow in a public repository that had
  no activity for 60 days.
- The limits of [`security-dependency-scan`](security-dependency-scan.md#known-limits)
  apply.

## What uninstall leaves

`luna uninstall github-dependency-scan-workflow` deletes the workflow file,
and the files of `security-dependency-scan` when no other installed pack needs
them. Uninstall stops with `Managed target '<path>' has changed` when you
edited the workflow file.
