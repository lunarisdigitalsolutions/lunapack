# Spec Delta

## ADDED Requirements

### Requirement: Report strict audit as structured data

`luna audit --strict --format json` SHALL emit the version-1 audit envelope with
a strict-only `result` that contains `mode`, `outcome`, `policy`, `integrity`,
and `counts`. It SHALL NOT contain the arrays or findings of the report-only
audit. Array properties SHALL remain present when empty.

#### Scenario: Expose the strict result fields

- **WHEN** strict audit completes in JSON mode
- **THEN** its result contains these fields:

  - `mode` is `strict`.
  - `outcome` is `violations` when at least one finding is blocking and `clean`
    otherwise.
  - `policy` contains `enforcement` (`report`, `block`, or `null` when the
    project has no policy) and `complete`.
  - `integrity` contains `failFast`, `complete`, `targetsRecorded`,
    `targetsInspected`, and `targets`.
  - Target entries contain `owner` (`kind`, `name`, `version`), `targetPath`,
    and `status` (`current`, `missing`, or `modified`). The `version` of a link
    owner is `null`.
  - `counts` contains integer `blocking`, `reportOnly`, and `waived` values that
    match the findings.

#### Scenario: Serialize a clean strict audit

- **WHEN** every locked target matches and no blocking policy finding applies
- **THEN** the result has `outcome: "clean"`, lists every inspected target, and
  the command returns exit code `0`

#### Scenario: Serialize strict violations

- **WHEN** strict audit completes with a drifted target or a blocking policy
  finding
- **THEN** standard output still contains one complete JSON object with
  `outcome: "violations"`, and the command returns exit code `2`

#### Scenario: Identify an incomplete file scan

- **WHEN** `--fail-fast` stops the scan before every recorded target was
  inspected
- **THEN** `integrity.complete` is `false`, `targetsInspected` is lower than
  `targetsRecorded`, and `policy.complete` is `true` with every policy finding
  present

#### Scenario: Identify a complete scan with fail-fast

- **WHEN** `--fail-fast` is supplied and the only drifted target is the last
  recorded one
- **THEN** `integrity.complete` is `true`

#### Scenario: Represent a strict audit that could not run

- **WHEN** strict audit encounters invalid usage, invalid policy, or unreadable
  project or target state
- **THEN** the JSON object has `result: null` and no findings, the error is
  written to standard error, and the command returns exit code `1`

### Requirement: Classify strict audit findings

Each strict audit finding SHALL contain a `disposition` of `blocking`,
`report-only`, or `waived` and an `origin` that names the owner or configuration
entry it applies to. `code` and `subject` SHALL together identify a finding
within one result; `origin` is descriptive text and not part of that identity. A
waived finding SHALL contain a `waiver` object with `reason` and `expiresOn`. Findings of the report-only audit SHALL NOT contain
these fields. Policy findings SHALL precede integrity findings, and both SHALL
keep a deterministic order.

#### Scenario: Assign strict codes and severities

- **WHEN** strict audit reports a finding
- **THEN** it uses the matching code, severity, and disposition:

  | State | Code | Severity | Disposition |
  | --- | --- | --- | --- |
  | Missing managed target | `audit.strict.target-missing` | `error` | `blocking` |
  | Modified managed target | `audit.strict.target-modified` | `error` | `blocking` |
  | Policy finding under `block` | `audit.policy.<rule>` | `error` | `blocking` |
  | Policy finding under `report` | `audit.policy.<rule>` | `warning` | `report-only` |
  | Policy finding with an active waiver | `audit.policy.<rule>` | `info` | `waived` |

#### Scenario: Identify strict finding subjects

- **WHEN** strict audit reports a finding
- **THEN** the subject of a pack-owned target has kind `managed-file` with the
  project-relative path as `id` and `path`, plus the owning `packId`
- **AND** the subject of a link-owned target has kind `link-file` with the link
  name as `id` and the project-relative path as `path`
- **AND** a policy subject has kind `policy-subject` with the canonical policy
  subject that a waiver names as `id`

#### Scenario: Distinguish owners of the same target

- **WHEN** several packs or links record the same drifted target path
- **THEN** strict audit reports one finding for each owner, and their subjects
  differ

#### Scenario: Keep an expired waiver blocking

- **WHEN** the waiver for a policy finding under `block` has expired
- **THEN** the finding has disposition `blocking` and no `waiver`

## MODIFIED Requirements

### Requirement: Preserve audit data as structured fields

Without `--strict`, the audit result SHALL expose packs, links, external sources,
and external files as arrays of stable camel-case fields. Array properties SHALL
remain present when empty.

#### Scenario: Serialize an audit result

- **WHEN** `luna audit --format json` completes its inspection
- **THEN** its result contains packs, links, external sources, and external
  files as structured data, and the JSON object contains findings and summary

  - Pack entries contain `id`, `version`, `sourcePath`, `packPath`,
    `dependencies` (`id`, `version`), and `managedFiles` (`targetPath`,
    `sha256`).
  - Link entries contain `name`, `sourceName`, `resolvedCommit`, and `files`
    (`targetPath`, `status`).
  - External-source entries contain `packId`, `packVersion`, `alias`,
    `workspaceSourceName`, `fingerprint`, `ref`, `resolvedCommit`, and
    `status`.
  - External-file entries contain external-source fields plus `sourcePath`,
    `targetPath`, and `sha256`.
  - Status values are `current`, `missing-workspace-source`,
    `invalid-workspace-source`, `configuration-drift`, `missing-target`,
    `modified-target`, or `conflicting-owner`.
  - Unavailable optional `sourcePath` or `resolvedCommit` values are `null`.

### Requirement: Report audit findings with stable codes

Each audit finding SHALL include a stable `code`, `severity` (`info`, `warning`,
or `error`), a `subject` object, and a human-readable `message`. Subject kinds
of the report-only audit are `external-source`, `external-file`, `link-file`,
and `managed-file` for hidden-Unicode findings. Codes and subject identity SHALL
remain stable within schema version 1; consumers SHALL not rely on message
wording.

#### Scenario: Report an external-source finding

- **WHEN** an audited external source is missing, invalid, or differs from its
  locked configuration
- **THEN** Luna emits a coded finding identifying the source alias and owning
  pack in its subject

#### Scenario: Report an external-file finding

- **WHEN** an audited external file target is missing or locally modified
- **THEN** Luna emits a coded finding identifying the project-relative target
  path and owning pack in its subject

#### Scenario: Report a link-file finding

- **WHEN** an audited link target is missing, modified, or has conflicting
  ownership
- **THEN** Luna emits a coded finding identifying the link and target

#### Scenario: Assign stable codes and severities

- **WHEN** audit finds one of the following non-current states
- **THEN** it uses the matching code and severity:

  | State | Code | Severity |
  | --- | --- | --- |
  | Missing workspace source | `audit.external-source.missing-workspace` | `warning` |
  | Invalid workspace source | `audit.external-source.invalid-workspace` | `error` |
  | Source configuration drift | `audit.external-source.configuration-drift` | `warning` |
  | Missing external-file target | `audit.external-file.missing-target` | `warning` |
  | Modified external-file target | `audit.external-file.modified-target` | `warning` |
  | Missing link-file target | `audit.link-file.missing-target` | `warning` |
  | Modified link-file target | `audit.link-file.modified-target` | `warning` |
  | Conflicting link-file owner | `audit.link-file.conflicting-owner` | `error` |

#### Scenario: Summarize findings

- **WHEN** audit produces findings with different severities
- **THEN** `summary.totalFindings` and every `summary.bySeverity` count match
  the findings array
