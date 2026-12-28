# Audit ownership and recover drift

Use `luna audit` to inspect resolved ownership, external-source provenance, and
the current state of installed Luna Links before changing project state by
hand.

## Inspect recorded state

Run the audit from the project workspace:

```powershell
luna audit
```

The resolved-packs table identifies each exact release, source path, direct
dependencies, and managed targets. External pack content adds source and file
records with fingerprints, refs, commits, digests, and status. Installed Luna
Links include each target's status.

Audit also screens existing valid UTF-8 managed targets. A finding includes the
installed project-relative path, line, Unicode-scalar column, code point, and
severity. Bidi controls and U+200B are high-confidence findings; other Unicode
format characters and orphan variation selectors are warnings. Opaque
NUL-containing or invalid UTF-8 content can still expose recoverable controls.
Audit remains read-only, so these findings do not change its exit status and
never modify files, configuration, or lock state.

## Automate the audit

Use JSON when a script or CI job must inspect the result:

```powershell
luna audit --format json
```

JSON goes to standard output; diagnostics go to standard error. The result
contains `packs`, `links`, `externalSources`, and `externalFiles` arrays.
Top-level `findings` provide stable identifiers, and `summary` provides
`totalFindings` plus `info`, `warning`, and `error` counts. Audit does not change
its exit behavior because a finding has a particular severity. See the
[command reference](../cli/commands.md#machine-readable-command-output) for
the complete envelope and compatibility policy.

JSON status values are stable tokens:

| Result          | JSON status values                                                                       |
| --------------- | ---------------------------------------------------------------------------------------- |
| External source | `current`, `missing-workspace-source`, `invalid-workspace-source`, `configuration-drift` |
| External file   | `current`, `missing-target`, `modified-target`                                           |
| Link file       | `current`, `missing-target`, `modified-target`, `conflicting-owner`                      |

Each finding includes `code`, `severity`, `subject`, and a human-readable
`message`. External-source and external-file subjects use the source alias as
`id` and include the owning `packId`. External-file and link-file subjects
include the project-relative `path`; link-file subjects use the link name as
`id`. Hidden-Unicode findings use the managed-file path as `id` and also
include stable `line`, `column`, and `codePoint` fields. Message wording is not
a stable contract.

Findings of the report-only audit use these schema-version-1 identifiers:

| Code                                        | Severity  |
| ------------------------------------------- | --------- |
| `audit.external-source.missing-workspace`   | `warning` |
| `audit.external-source.invalid-workspace`   | `error`   |
| `audit.external-source.configuration-drift` | `warning` |
| `audit.external-file.missing-target`        | `warning` |
| `audit.external-file.modified-target`       | `warning` |
| `audit.hidden-unicode.high-confidence`      | `error`   |
| `audit.hidden-unicode.warning`              | `warning` |
| `audit.hidden-unicode.omitted`              | `warning` |
| `audit.link-file.missing-target`            | `warning` |
| `audit.link-file.modified-target`           | `warning` |
| `audit.link-file.conflicting-owner`         | `error`   |

## Interpret statuses

External source records use these statuses:

| Status                     | Meaning                                                    |
| -------------------------- | ---------------------------------------------------------- |
| `current`                  | Configured source identity matches locked provenance.      |
| `missing workspace source` | Locked source name is absent from `lunapack.yml`.          |
| `invalid workspace source` | Current source configuration cannot form a valid identity. |
| `configuration drift`      | Current source identity differs from the locked identity.  |

External managed files use `current`, `missing target`, or `locally modified`.
Luna Link targets use `ok`, `missing`, `modified`, or `conflicting`.

The resolved-packs table does not assign a current/modified status to ordinary
pack files. Their paths and recorded ownership remain visible; lifecycle
commands apply each file's declared strategy when planning changes.

## Gate CI on managed-file integrity

Run strict mode when automation must fail for missing or modified managed
content or an unwaived blocking project-policy finding:

```powershell
luna audit --strict
```

Strict mode reads every pack and Luna Link target recorded in
`lunapack-lock.yml`, computes its SHA-256 digest, and reports the owner, path,
and `current`, `missing`, or `modified` status. Before opening a target, Luna
normalizes it beneath the selected workspace and rejects symbolic links or
reparse-point ancestors and targets. It does not follow audit paths outside the
workspace, resolve a current source, or change project files or lock state.

Add `--fail-fast` to stop after the first missing or modified target:

```powershell
luna audit --strict --fail-fast
```

`--fail-fast` requires `--strict`. Without `--strict`, audit keeps its existing
report-only behavior and successful exit status for managed-content findings.

Strict audit exit codes distinguish content violations from command failures:

| Exit code | Meaning                                                         |
| --------- | --------------------------------------------------------------- |
| `0`       | Recorded targets match and no blocking policy finding applies.  |
| `1`       | Command usage or project or target state could not be read.     |
| `2`       | A recorded target drifted or a blocking policy finding applies. |

Source-provenance drift and ownership conflicts do not by themselves change the
strict integrity outcome. They remain informational audit statuses. Unsafe
paths, malformed collection state, inaccessible targets, and filesystem aliases
are operation errors and return `1`.

## Read strict findings as JSON

This contract is newer than the published v1.13.0 release, which rejects
`--strict --format json`. Use strict text output with that release.

Add `--format json` to enforce the audit and read its findings from one run:

```powershell
luna audit --strict --format json
```

The command returns the same exit code as text output. Standard output contains
one JSON document for every exit code. Standard error does not repeat the
findings of a result:

| Exit code | Standard error                                                       |
| --------- | -------------------------------------------------------------------- |
| `0`       | Empty, also when the result has report-only or waived findings.      |
| `2`       | One line with the number of violations.                              |
| `1`       | The reason. The document has `result: null` and an empty `findings`. |

If a target cannot be read, policy is already evaluated but there is no result.
Standard error then also lists the policy findings.

This is the result of `luna audit --strict --fail-fast --format json` for a
project with a waived policy finding, a blocking policy finding, and a missing
target:

```json
{
  "schemaVersion": 1,
  "command": "audit",
  "result": {
    "mode": "strict",
    "outcome": "violations",
    "policy": { "enforcement": "block", "complete": true },
    "integrity": {
      "failFast": true,
      "complete": false,
      "targetsRecorded": 2,
      "targetsInspected": 1,
      "targets": [
        {
          "owner": { "kind": "pack", "name": "example", "version": "1.0.0" },
          "targetPath": "pack.txt",
          "status": "missing"
        }
      ]
    },
    "counts": { "blocking": 2, "reportOnly": 0, "waived": 1 }
  },
  "findings": [
    {
      "code": "audit.policy.source-denied",
      "severity": "info",
      "subject": { "kind": "policy-subject", "id": "local:catalog" },
      "message": "The source matches a project policy deny selector.",
      "disposition": "waived",
      "origin": "pack example@1.0.0",
      "waiver": { "reason": "Catalog migration", "expiresOn": "2099-01-01" }
    },
    {
      "code": "audit.policy.source-denied",
      "severity": "error",
      "subject": { "kind": "policy-subject", "id": "local:link-source" },
      "message": "The source matches a project policy deny selector.",
      "disposition": "blocking",
      "origin": "link linked"
    },
    {
      "code": "audit.strict.target-missing",
      "severity": "error",
      "subject": {
        "kind": "managed-file",
        "id": "pack.txt",
        "packId": "example",
        "path": "pack.txt"
      },
      "message": "Managed target 'pack.txt' of pack 'example@1.0.0' is missing.",
      "disposition": "blocking",
      "origin": "pack example@1.0.0"
    }
  ],
  "summary": {
    "totalFindings": 3,
    "bySeverity": { "info": 1, "warning": 0, "error": 2 }
  }
}
```

The result contains:

| Field                                                     | Meaning                                                                                   |
| --------------------------------------------------------- | ----------------------------------------------------------------------------------------- |
| `mode`                                                    | Always `strict`. The report-only result has no `mode`.                                    |
| `outcome`                                                 | `clean` for exit code `0`, `violations` for exit code `2`.                                |
| `policy.enforcement`                                      | `report`, `block`, or `null` when the project has no policy.                              |
| `policy.complete`                                         | Always `true`. `--fail-fast` does not shorten the policy evaluation.                      |
| `integrity.complete`                                      | `false` when `--fail-fast` left recorded targets uninspected.                             |
| `integrity.targetsRecorded`, `integrity.targetsInspected` | Number of targets in the lock file and number of inspected targets.                       |
| `integrity.targets`                                       | Every inspected target with its owner and the status `current`, `missing`, or `modified`. |
| `counts`                                                  | Number of findings for each `disposition`.                                                |

Strict findings use these codes:

| Code                                   | Finding                                           |
| -------------------------------------- | ------------------------------------------------- |
| `audit.strict.target-missing`          | A recorded pack or link target does not exist.    |
| `audit.strict.target-modified`         | A target differs from its locked digest.          |
| `audit.policy.source-denied`           | A source matches a `deny` selector.               |
| `audit.policy.source-not-allowed`      | A source matches no `allow` selector.             |
| `audit.policy.git-commit-pin-required` | A Git source does not use a full commit as `ref`. |

`disposition` says whether a finding fails the audit:

| Disposition   | Severity  | Meaning                                                                          |
| ------------- | --------- | -------------------------------------------------------------------------------- |
| `blocking`    | `error`   | Causes exit code `2`. Includes a policy finding whose waiver has expired.        |
| `report-only` | `warning` | Policy finding of a project that uses `enforcement: report`.                     |
| `waived`      | `info`    | Policy finding with an active waiver. `waiver` has its `reason` and `expiresOn`. |

`code` and `subject` together identify a finding. If a pack and a link record the
same target, each gets its own finding with a different `subject`:

| Finding            | `subject.kind`   | `subject.id`                              | Other subject fields |
| ------------------ | ---------------- | ----------------------------------------- | -------------------- |
| Pack-owned target  | `managed-file`   | Project-relative target path              | `packId`, `path`     |
| Link-owned target  | `link-file`      | Link name                                 | `path`               |
| Policy finding     | `policy-subject` | Value that a waiver uses as its `subject` | None                 |

For example, a missing link target has this subject:

```json
{ "kind": "link-file", "id": "linked", "path": "linked/link.txt" }
```

LunaPack reports one policy finding for each rule and subject. `origin` is
descriptive text, not an identifier. For a policy finding it names one affected
source, pack, or link, even when several use the same subject.

Strict output has these limits:

- It does not contain the `packs`, `links`, `externalSources`, and
  `externalFiles` arrays, hidden-Unicode findings, or source drift. Run
  `luna audit --format json` for them.
- With `integrity.complete: false`, a target that is not listed was not
  inspected. Run the audit without `--fail-fast` to inspect every target.
- Earlier Luna versions reject `--strict --format json` with exit code `1` and
  `result: null`.

## Share a local edit with its pack author

From the consuming workspace, run:

```shell
luna export-patch dotnet-gitignore > dotnet-gitignore.patch
```

Use a shell that preserves redirected native output as bytes (for example
Bash or PowerShell 7.4 and later). Review the patch before sending it: it
contains the changed lines and nearby context, which may include secrets or
other private project content. Treat the patch like the files it came from.

Tell the author the owning pack and locked release shown in the patch. From
the release's repository root, the author can check the patch before applying
it. For a pack in a subdirectory, use
`git apply --check --directory=path/to/pack dotnet-gitignore.patch`. Omit
`--directory` when the pack is at the repository root. If you have edits for
several packs, export each pack separately so each patch has one application
directory. Check standard error for skipped files.

See the [export patch reference](../cli/commands.md#export-patch) for eligible
files and how Luna verifies the baseline.

## Recover deliberately

- For configuration drift, compare the source URL, ref, and base path with the
  locked fingerprint. Restore the intended source configuration or reinstall
  from an explicitly reviewed source. Do not edit fingerprints by hand.
- For a missing target, decide whether to restore it through `luna update` or
  remove its owning root with `luna uninstall`.
- For modified content, review the local diff before update or uninstall.
  Update behavior depends on the managed-file strategy.
- For conflicting Luna Link ownership, inspect `luna links show <name>` and the
  other reported owner before changing either definition.

Preview `luna update --dry-run` after reconciliation. Keep
`lunapack-lock.yml` under version control when the project commits generated
ownership state, and review unexpected lock changes rather than manufacturing
new digests.

See the [lock file reference](../cli/lock-file.md) for every recorded field and
[Troubleshooting](../troubleshooting.md) for common failure paths.
