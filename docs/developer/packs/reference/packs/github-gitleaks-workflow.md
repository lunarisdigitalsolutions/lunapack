# github-gitleaks-workflow

Scans the Git history for secrets in GitHub Actions, for every pull request
and every push to the default branch. The job fails on a finding.

```powershell
luna install github-gitleaks-workflow@1.0.0
```

## What it installs

| Pack or file                                                                | Adds                                                    |
| --------------------------------------------------------------------------- | ------------------------------------------------------- |
| [`security-secret-scanning-gitleaks`](security-secret-scanning-gitleaks.md) | The scan script, `.gitleaks.toml`, and the ignore rule. |
| `.github/workflows/secret-scan.yml`                                         | The workflow `Secret scan` with the job `gitleaks`.     |

The job checks out the full history and runs
`./eng/security/secret-scan.ps1`, the same script that developers run. The
script downloads Gitleaks 8.30.1 and checks its SHA-256 checksum. The workflow
uses no Gitleaks action and needs no licence key and no secret.

| Property    | Value                                                   |
| ----------- | ------------------------------------------------------- |
| Runs on     | Every pull request, and every push to `main`            |
| Runner      | `ubuntu-latest`, which has PowerShell 7                 |
| Permissions | `contents: read`                                        |
| Actions     | `actions/checkout` 7.0.1, pinned to its full commit SHA |
| Fails when  | The scan reports a finding, or the scan cannot run      |

The scan reads the whole history each time, not only the commits of the pull
request. A finding in an old commit therefore fails every run until you
handle it. See
[Allow a value that is not a secret](security-secret-scanning-gitleaks.md#allow-a-value-that-is-not-a-secret).

### After the install

- When your default branch is not `main`, change the branch name under
  `push` in the workflow file.
- To stop a merge on a finding, make the job `Scan for secrets` a required
  status check of the default branch. The pack cannot change repository
  settings.

## Parameters

None.

## Known limits

- A secret that a pull request contains is already on GitHub when the job
  runs. The job stops the merge, not the leak. Revoke the secret.

## What uninstall leaves

`luna uninstall github-gitleaks-workflow` deletes the workflow file, and the
files of `security-secret-scanning-gitleaks` when no other installed pack
needs them. Uninstall stops with `Managed target '<path>' has changed` when
you edited the workflow file, for example to change the branch name. Restore
the installed content first, or delete the file after you moved it away and
uninstalled.
