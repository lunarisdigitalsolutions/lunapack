# husky-gitleaks

Scans what is staged for secrets before every commit, from the Husky
`pre-commit` hook. Git does not create the commit when the scan reports a
finding.

```powershell
luna install husky-gitleaks@1.0.0
```

The pack needs Node.js 18 or later for Husky 9.1.7, a Node package manager,
PowerShell 7 or later, and Git. After the install, run the install command of
your package manager, such as `npm install`. It installs Husky and enables the
hook in the clone. Every developer runs it once after cloning. In a repository
without a `package.json`, the install creates one that holds only Husky.

## What it installs

| Pack or file                                                                | Adds                                                    |
| --------------------------------------------------------------------------- | ------------------------------------------------------- |
| `husky`                                                                     | Husky, the `prepare` script, and the `pre-commit` hook. |
| [`security-secret-scanning-gitleaks`](security-secret-scanning-gitleaks.md) | The scan script, `.gitleaks.toml`, and the ignore rule. |
| `.husky/pre-commit.d/20-gitleaks.sh`                                        | The step that runs the scan on what is staged.          |

The step runs `eng/security/secret-scan.ps1 -Scope staged`. A commit with a
finding stops like this, without the secret in the output:

```text
Finding:     token = "REDACTED
Secret:      REDACTED
RuleID:      github-pat
File:        config/settings.ini
Line:        1
Fingerprint: config/settings.ini:github-pat:1

WRN leaks found: 1
secret-scan: the scan found a secret. Revoke it and replace it. See .gitleaks.toml for how to allow a value that is not a secret.
```

Remove the value from the file, stage the file again, and commit. A secret
that was only staged never reached the history. See
[Allow a value that is not a secret](security-secret-scanning-gitleaks.md#allow-a-value-that-is-not-a-secret)
for a value that only looks like one.

### When the scan cannot run

The hook does not let a commit through when it could not scan:

- **PowerShell is missing.** The hook prints one line that says so and where
  to get PowerShell, and the commit stops.
- **Gitleaks could not be downloaded.** The first commit in a clone downloads
  Gitleaks and needs the network. Without it, the script reports the failed
  download, and the commit stops. Run `./eng/security/secret-scan.ps1` once
  while you are online.

The pack has no setting that turns the scan off. Git itself can skip all hooks
for one commit with `git commit --no-verify`. A scan in the pipeline, such as
[`github-gitleaks-workflow`](github-gitleaks-workflow.md), still finds what
such a commit brings in.

## Parameters

None of its own. `husky` has the optional `prepareCommand` parameter.

## How it shares files

The step is a fragment of the `pre-commit` hook, which the `husky` pack owns.
The hook runs every `*.sh` file in `.husky/pre-commit.d/` in file name order
and stops at the first one that fails. The number 20 places the scan before
steps that change files, such as lint-staged at 50. See
[Share files between packs](../../explanation/shared-files.md).

## What uninstall leaves

`luna uninstall husky-gitleaks` deletes the step, and the files of `husky` and
`security-secret-scanning-gitleaks` when no other installed pack needs them.
It leaves `package.json` with the keys that `husky` merged into it, and
`.husky/pre-commit` as an empty file when it only had the marked section.
