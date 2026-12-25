# github-license-check-workflow

Checks the licences of dependencies against the licence policy in GitHub
Actions, for every pull request and every push to the default branch. The job
fails when a package has a licence that the policy does not allow.

```powershell
luna install github-license-check-workflow@1.0.0
```

## What it installs

| Pack or file                                          | Adds                                                       |
| ----------------------------------------------------- | ---------------------------------------------------------- |
| [`security-license-check`](security-license-check.md) | The check script and `eng/security/license-policy.json`.   |
| `.github/workflows/license-check.yml`                 | The workflow `License check` with the job `license-check`. |

The job runs `./eng/security/license-check.ps1`, the same script that
developers run.

| Property    | Value                                                                                 |
| ----------- | ------------------------------------------------------------------------------------- |
| Runs on     | Every pull request, every push to `main`, and on request                              |
| Runner      | `ubuntu-latest`, which has PowerShell 7, npm, and a .NET SDK                          |
| Permissions | `contents: read`                                                                      |
| Actions     | `actions/checkout` 7.0.1 and `actions/setup-dotnet` 6.1.0, pinned to full commit SHAs |
| Fails when  | A package does not pass the policy, or the check cannot run                           |

When the repository has a `global.json`, the job installs the .NET SDK that it
names. Otherwise the check uses the SDK of the runner.

### After the install

- When your default branch is not `main`, change the branch name under
  `push` in the workflow file.
- To stop a merge on a finding, make the job `Check dependency licences` a
  required status check of the default branch. The pack cannot change
  repository settings.
- When a NuGet feed needs credentials, add a step that signs in before the
  check, with a secret of the repository.

## Parameters

None.

## Known limits

The limits of [`security-license-check`](security-license-check.md#known-limits)
apply.

The job does not install the npm packages. npm writes no licence into the lock
file for a package that states its licence in an older form, and the check
then reads it from the installed package. Without the installed package, such
a package does not pass, and the report says that it is not installed. Add a
step that runs `npm ci --ignore-scripts` before the check, or record an
exception for the package in the policy.

## What uninstall leaves

`luna uninstall github-license-check-workflow` deletes the workflow file, and
the files of `security-license-check` when no other installed pack needs them.
Uninstall stops with `Managed target '<path>' has changed` when you edited the
workflow file.
