# Use LunaPack in automation

Run Luna in CI with pinned inputs and explicit noninteractive policies. The
examples and matrix below target the published **v1.13.0** CLI. The reference
also describes later changes that may not yet be in a published release.

## Prerequisites

- Install an exact Luna version from npm, NuGet, a release archive, or the
  container image.
- Make Git available when the workflow uses Git sources.
- Use a clean fixture workspace for installation tests. `luna init` refuses to
  overwrite existing project documents.

## Isolate user settings

Set `LUNAPACK_USER_PROFILE` to a job-owned directory. Luna stores user settings
beneath that directory's `.lunapack` folder instead of reading the runner's
normal profile.

```powershell
$env:LUNAPACK_USER_PROFILE = "$PWD/.ci-profile"
```

Do not cache this directory across untrusted jobs. It can contain persisted
source and pack trust decisions, plus source-ignore preferences.

Committed project trust does not authorize hooks by itself. Project trust also
requires an acknowledgement in the selected user profile for the canonical
workspace path and exact source identity. A fresh job must review and establish
that acknowledgement with the matching `luna trust ... --project` command, use
another explicit script policy, or skip scripts. Reusing a profile across
checkout paths does not transfer project acknowledgement.

## Preview a pack

In a new, empty fixture directory, initialize a project, add a source pinned to
a full commit ID, validate a pinned release, then preview it. This example uses
PowerShell 7 and Luna v1.13.0. Review the source and pack before using them:

```powershell
$env:LUNAPACK_USER_PROFILE = "$PWD/.ci-profile"
$sourceCommit = '30a2164ba52bcc1be7a0ac1bea22ecb05755957e'
luna init --suppress-next-steps
if ($LASTEXITCODE -ne 0) { throw 'init failed' }
luna sources add github engineering `
  lunarisdigitalsolutions/lunapack `
  --ref $sourceCommit `
  --path projects/packs --suppress-next-steps
if ($LASTEXITCODE -ne 0) { throw 'source registration failed' }
luna validate dotnet-gitignore@1.0.0 --format json `
  --suppress-next-steps 1> validate.json 2> validate.err
$code = $LASTEXITCODE
if ($code -ne 0) { throw "validate failed ($code); see validate.err" }
$validation = Get-Content -Raw validate.json | ConvertFrom-Json
if ($validation.schemaVersion -ne 1 -or $validation.command -ne 'validate' -or
    $validation.result.valid -ne $true) { throw 'unexpected validation result' }
luna install dotnet-gitignore@1.0.0 `
  --dry-run `
  --skip-parameters `
  --scripts skip `
  --skip-instructions `
  --suppress-next-steps
if ($LASTEXITCODE -ne 0) { throw 'preview failed' }
```

The dry run resolves and preflights changes without writing managed files or changing
LunaPack state. `--skip-parameters` suppresses prompts but still applies declared
defaults and explicit values; the preview fails if a required parameter remains
unresolved. Initialization and source registration do write `lunapack.yml` and
`lunapack-lock.yml` in the fixture.

When a pack declares additional Git sources, `luna install` and `luna update` fail
in a noninteractive job until the sources are approved. This also applies when a
new pack version adds or changes a source. Add `--accept-sources` only after
reviewing them. It approves conflict-free source additions; it does not bypass
Git authentication, path validation, lifecycle trust, or rollback.

Luna delegates source authentication to the installed Git client. Configure
credential helpers, SSH state, or other Git authentication for the job before
invoking Luna; Luna does not implement login or token refresh. GitHub shorthand
uses HTTPS. See [Understand Git source behavior](advanced/git-source-behavior.md)
for the complete boundary.

## Choose lifecycle behavior

Use `--scripts skip` when the job does not require lifecycle scripts and project
policy permits that mode. Use `--scripts run` only after reviewing the exact
source and hook arguments; hooks run with the job's filesystem, process,
network, and credential access. Neither option overrides blocking project
policy, and `--scripts run` does not override persisted script denial.
`--scripts prompt` is the default and can require interactive consent, so do
not rely on it in unattended jobs.

Noninteractive instruction hooks print all prepared content without pausing.
Add `--skip-instructions` when the job must suppress that output or performs the
manual steps elsewhere. This option does not change script behavior.

## Command matrix for v1.13.0

| Command | JSON and exit behavior | Offline or combination limits |
| --- | --- | --- |
| `discover`, `search` | `--format json`; `0` includes empty results, failures are nonzero. | Catalog loading can access configured sources. |
| `validate <pack>` | `--format json`; `0` for valid, nonzero for invalid or failed validation. | The separate `pack validate` has no `--format`. |
| `audit` | `--format json` is report-only; findings alone do not fail it. | `--strict --format json` is rejected in v1.13.0. |
| `audit --strict` | Text only: `0` clean, `2` missing or modified targets or an unwaived blocking policy finding, `1` invalid usage or unreadable state. | `--fail-fast` requires `--strict`. |
| `outdated` | `--format json`; `0` for a completed check, nonzero for failure. | `--offline` avoids remote checks; `remoteRefsChecked` is `false`, so it is not proof of freshness. |
| `install`, `update` | Text output, including `--dry-run`; `0` success, nonzero failure. | `--format` and link previews are unsupported. |
| `uninstall` | Text output; `0` success, nonzero failure. | `--dry-run` and `--format` are unsupported. Do not pass them: uninstall can change state before reporting an error. |
| `sbom` | Raw standards-based JSON, not the diagnostic envelope; `0` success, nonzero failure. | Reads lock state without remote access or rehashing files. |

Commands using `--format json` write the envelope to stdout and diagnostics to
stderr. Keep the streams separate: never merge stderr into JSON or assume an
error has a usable result. Check the process exit code and `schemaVersion`
before consuming an envelope result; validation can produce `result: null`
on failure. SBOM documents use their own format and version fields. See the
[machine-readable contract](cli/commands.md#machine-readable-command-output)
for fields, compatibility and command-specific errors. Protect diagnostic logs
and output artifacts: paths and source details can be sensitive.

For an offline check in the same fixture:

```powershell
luna outdated --offline --format json --suppress-next-steps `
  1> outdated.json 2> outdated.err
$code = $LASTEXITCODE
if ($code -ne 0) { throw "outdated failed ($code); see outdated.err" }
$report = Get-Content -Raw outdated.json | ConvertFrom-Json
if ($report.schemaVersion -ne 1 -or $report.command -ne 'outdated' -or
    $null -eq $report.result -or $report.result.remoteRefsChecked -ne $false) {
  throw 'unexpected offline result'
}
```

For a strict integrity gate on an installed workspace, run
`luna audit --strict`; distinguish exit `2` from operational failure `1`.
Ordinary audit findings are not a substitute for this gate.

## Later CLI changes

After v1.13.0, strict audit JSON ([#148](https://github.com/lunarisdigitalsolutions/lunapack/issues/148)),
uninstall previews, and lifecycle dry-run JSON
([#149](https://github.com/lunarisdigitalsolutions/lunapack/issues/149)) were
implemented on the development line. Check the release notes and installed help
before relying on them. Their contracts and restrictions are documented in
[strict audit JSON](advanced/audit-and-recover.md#read-strict-findings-as-json)
and [lifecycle plans](cli/commands/lifecycle.md#read-a-plan-as-json).
Install and update previews can plan a new external source without accepting it;
the real operation still requires approval. A preview is not proof that the real
update stops at the same place. Source switches still require interactive
confirmation. These changes do not make a preview an authorization to apply.

## Handle results

Successful commands return exit code `0`. Invalid input, validation or
resolution failures, denied trust, and Git, filesystem, or state-write failures
return a nonzero code. Retain the human-readable logs for diagnosis.

Add `--workspace <directory>` when the project is not the process working
directory. Add `--suppress-next-steps` to omit contextual guidance from logs.
Use `--log-level debug` only for diagnosis because it produces more detailed
output.

The preview succeeds when Luna prints a complete plan and the process returns
`0`. Remove `--dry-run` only when the job is intended to apply managed files and
commit or publish the resulting workspace state.

To publish changed pack directories from GitHub Actions, install the matching
generic OCI, ACR, or GHCR workflow pack. See
[Publish packs from GitHub Actions](advanced/publish-private-packs.md).

See [Scripts and trust](cli/trust-and-scripts.md) for policy scopes and
[Command reference](cli/commands.md) for all options and failure behavior.
