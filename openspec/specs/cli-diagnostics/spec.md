# CLI Diagnostics Specification

## Purpose

Defines the Luna CLI's versioned JSON results, diagnostic streams, and
interactive source progress.

## Requirements

### Requirement: Select a diagnostic output format

The root `luna audit`, `luna discover`, `luna install`, `luna outdated`,
`luna search <term>`, `luna uninstall`, `luna update`, and
`luna validate <pack-reference>` commands SHALL accept `--format text|json`.
Omitting the option SHALL select text output. The separate local-manifest
`luna pack validate` command is not part of this contract.

#### Scenario: Preserve text output by default

- **WHEN** a user runs a supported command without `--format`
- **THEN** Luna emits the existing text presentation and retains the command's
  existing exit behavior

#### Scenario: Select JSON output

- **WHEN** a user runs a supported command with `--format json`
- **THEN** Luna emits that command's versioned JSON result

#### Scenario: Reject an unsupported format

- **WHEN** a user supplies a `--format` value other than `text` or `json`
- **THEN** Luna returns a non-success result, writes the format error to
  standard error, and writes no command output to standard output

### Requirement: Emit a versioned command result

In JSON mode, each supported command SHALL emit one JSON object with integer
`schemaVersion` 1, `command` set to `audit`, `discover`, `install`, `outdated`,
`search`, `uninstall`, `update`, or `validate`, and a command-specific `result`.
Audit, install, uninstall, and update JSON objects SHALL also contain top-level
`findings` and `summary` properties.

#### Scenario: Emit one versioned envelope

- **WHEN** a supported command completes in JSON mode
- **THEN** its standard output contains one JSON object with
  `schemaVersion: 1`, the matching `command` value, and its command-specific
  `result`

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

### Requirement: Preserve outdated data as structured fields

The outdated result SHALL expose update, link, OCI-integrity, and unchecked-OCI
data as arrays, plus a Boolean `remoteRefsChecked`. Array properties SHALL
remain present when empty.

#### Scenario: Serialize outdated results

- **WHEN** `luna outdated --format json` completes its check
- **THEN** its result contains available pack updates, outdated links, OCI
  integrity violations, unchecked OCI packs, and whether remote refs were
  checked as structured data
  - Update entries contain `id`, `currentVersion`, `latestVersion`, and
    `reason`.
  - Outdated-link entries contain `name` and `reasons`.
  - Integrity-violation entries contain `id`, `version`, `sourceName`,
    `lockedManifestDigest`, and `observedManifestDigest`.
  - Unchecked-OCI entries contain `id`, `version`, and `sourceName`.
  - `remoteRefsChecked` is false when `--offline` is supplied.
  - Unavailable `sourceName` or `observedManifestDigest` values are `null`.

#### Scenario: Refuse incomplete remote evidence

- **WHEN** an outdated check cannot completely inspect every configured remote
  source or the selected source returns partial release discovery
- **THEN** Luna treats the command as unable to produce a result, writes
  `result: null` to standard output, writes the incomplete-source diagnostic
  to standard error, and returns a non-success status
  - Luna SHALL NOT emit `remoteRefsChecked: true` from partial evidence.

### Requirement: Preserve catalog data as structured fields

The discover and search results SHALL expose catalog pack releases as arrays of
stable camel-case fields. Array properties SHALL remain present when empty.

#### Scenario: Serialize discovered packs

- **WHEN** `luna discover --format json` completes catalog loading
- **THEN** its result contains a `packs` array in the same order as the text
  table
  - Pack entries contain `id`, `version`, `name`, `description`, `tags`,
    `draft`, `composite`, and `sourceName`.
  - Unavailable `name` or `description` values are `null`.

#### Scenario: Serialize search results

- **WHEN** `luna search <term> --format json` completes catalog loading
- **THEN** its result contains the trimmed `term`, a `packs` array with the
  discovered-pack fields, and a `links` array whose entries contain `name`,
  `source`, `target`, and `status`

#### Scenario: Report an empty catalog match

- **WHEN** discover or search finds no matching packs or links in JSON mode
- **THEN** Luna writes empty arrays and returns a success status

#### Scenario: Serialize pack validation status

- **WHEN** `luna validate <pack-reference> --format json` completes validation
- **THEN** its result contains a Boolean `valid` value

#### Scenario: Represent invalid pack validation

- **WHEN** a selected pack fails validation
- **THEN** the JSON result contains `valid: false`, validation issues are
  written to standard error, and the existing non-success exit behavior remains

#### Scenario: Preserve parseable output when a command fails

- **WHEN** a supported command starts in JSON mode but cannot produce its
  result
- **THEN** Luna writes a valid JSON object with `result` set to `null` and
  reports the human-readable failure on standard error
  - An audit error also returns an empty `findings` array and zero-valued
    counts for every severity.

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

### Requirement: Identify audit subjects and summarize findings

External-source and external-file subjects SHALL contain alias `id` and owning
`packId`; link-file subjects SHALL contain link-name `id`. File subjects SHALL
include a project-relative `path`. The summary SHALL contain integer
`totalFindings` and integer `bySeverity` counts for all three severities,
including zeroes.

#### Scenario: Expose stable subject fields and severity counts

- **WHEN** audit emits external-source, external-file, or link-file findings
- **THEN** each subject includes its required identifiers and project-relative
  file path, and the summary includes zero or positive integer counts for
  `info`, `warning`, and `error`

### Requirement: Keep JSON output separate from human-readable diagnostics

In JSON mode, standard output SHALL contain only the command's JSON object,
without tables, banners, progress messages, or ANSI sequences. Human-readable
diagnostics and logs SHALL be written to standard error. Structured audit
findings SHALL remain in the JSON object.

#### Scenario: Separate audit findings from logs

- **WHEN** audit emits JSON findings and a human-readable diagnostic
- **THEN** standard output remains one parseable JSON object and the diagnostic
  appears on standard error

#### Scenario: Keep failure status independent of severity

- **WHEN** JSON output contains findings
- **THEN** the command retains its existing exit-code semantics

#### Scenario: Route JSON-mode help away from machine output

- **WHEN** a supported command is invoked with `--format json --help`
- **THEN** generated help is written to standard error, standard output is
  empty, and help retains the normal successful exit status

#### Scenario: Reject an invalid format before help

- **WHEN** a supported command is invoked with an unsupported `--format` and
  `--help`
- **THEN** Luna writes only the format error to standard error, leaves standard
  output empty, and returns a non-success status

### Requirement: Preserve compatibility of the text and JSON contracts

The text format SHALL remain the default and preserve existing command behavior.
Within JSON schema version 1, changes SHALL be additive; removing, renaming, or
changing the type or meaning of an existing field or finding code SHALL require
a new schema version.

#### Scenario: Preserve the current default for scripts

- **WHEN** an existing script invokes a supported command without `--format`
- **THEN** the command continues to use its existing text output

#### Scenario: Extend a compatible JSON schema

- **WHEN** a later compatible release adds a field or finding code
- **THEN** it retains schema version 1 and preserves existing fields and codes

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
entry it applies to. A waived finding SHALL contain a `waiver` object with
`reason` and `expiresOn`. Findings of the report-only audit SHALL NOT contain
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
- **AND** `code` and `subject` together identify the finding within one result,
  while `origin` is descriptive text

#### Scenario: Distinguish owners of the same target

- **WHEN** several packs or links record the same drifted target path
- **THEN** strict audit reports one finding for each owner, and their subjects
  differ

#### Scenario: Keep an expired waiver blocking

- **WHEN** the waiver for a policy finding under `block` has expired
- **THEN** the finding has disposition `blocking` and no `waiver`

### Requirement: Describe a lifecycle plan as structured data

A pack install, update, or uninstall dry run in JSON mode SHALL emit a `result`
with `mode`, `outcome`, `complete`, `packs`, `remappings`, `files`, `sources`,
`policy`, and `hooks`. Array properties SHALL remain present when empty, and
unavailable values SHALL be `null`. Text and JSON SHALL render the same plan.

#### Scenario: Expose the plan fields

- **WHEN** a lifecycle dry run produces a plan
- **THEN** its result contains these fields:

  - `mode` is `dry-run`.
  - Pack entries contain `id`, `previousId`, `change`, `fromVersion`,
    `toVersion`, and `direct`.
  - Remapping entries contain `packId`, `declaredTargetPath`, `targetPath`, and
    `origin`. `targetPath` is `null` for an ignored target.
  - File entries contain `targetPath`, `previousTargetPath`, `owner` (`kind`,
    `name`, `version`), `action`, `localModification`, and `backupPath`.
    `owner` is `null` for a target that stays unmanaged.
  - Source entries contain `name`, `type`, `change`, `packId`, `previousName`, and
    `approvalRequired`. `packId` and `previousName` are `null` unless `change` is
    `switch`.
  - `policy` contains `enforcement` and `complete`.
  - Hook entries contain `packId`, `version`, `event`, `position`, `type`,
    `disposition`, and `condition`.

#### Scenario: Order plan entries

- **WHEN** a plan contains several entries
- **THEN** packs are ordered by ID, remappings by pack and declared target, files
  by target path and owner, sources by name, and hooks by execution order, using
  ordinal comparison
- **AND** policy findings precede other findings and are ordered by code and
  origin

#### Scenario: Mark content that LunaPack did not write

- **WHEN** an existing target differs from the content that LunaPack recorded for
  it, or has no record
- **THEN** `localModification` says whether the plan overwrites, deletes, merges,
  backs up, or preserves that content

#### Scenario: Describe a source switch

- **WHEN** an update selects a release of a pack from another configured source
- **THEN** a source entry with `change` `switch` names the new source, the previous
  source, and the pack
- **AND** the finding `plan.source.switch-confirmation-required` with disposition
  `report-only` says that only a terminal can confirm the switch

#### Scenario: Describe a pack that stays as a dependency

- **WHEN** an uninstall names a pack that another installed pack requires
- **THEN** the plan lists the pack with `change` `keep-as-dependency` and equal
  versions, and lists no files

#### Scenario: Describe a dependency promoted to a requested pack

- **WHEN** an install preview promotes an installed dependency
- **THEN** the plan lists the dependency with `change` `promote`, `direct` set to
  `true`, and both versions set to the locked release
- **AND** the files, remappings, sources, and hooks arrays are empty

#### Scenario: State approval independently of options

- **WHEN** a plan adds or switches a source
- **THEN** `approvalRequired` is `true`, also with `--accept-sources`

#### Scenario: Plan an update that adds a source without approval

- **WHEN** an update preview needs a new external source and has no other
  planning blocker or undetermined part
- **THEN** the JSON preview has outcome `planned` and exit code `0` with
  `approvalRequired: true` for the new source, even without `--accept-sources`
- **AND** the real update still requires approval

#### Scenario: List conditional hooks

- **WHEN** a hook has a condition that uses only parameters
- **THEN** the plan omits the hook if the condition is false, and otherwise lists
  it with `condition` `null`
- **AND** a condition that uses the state of scripts is `met`, `not-met`, or
  `runtime-dependent`

#### Scenario: Extend an enumeration

- **WHEN** a later compatible release adds a value to an enumerated plan field
- **THEN** it retains schema version 1, and consumers treat an unknown value as
  unsupported instead of assuming a meaning

### Requirement: Distinguish lifecycle plan outcomes

`outcome` SHALL be `planned` for a complete plan, `partial` for a valid plan with
an undetermined part, and `rejected` when the command would refuse to run.
`complete` SHALL be true only for `planned`. The exit code SHALL be `0` for
`planned` and `partial` and `1` for `rejected`, as in text output.

#### Scenario: Plan without changes

- **WHEN** an update has nothing to change
- **THEN** the outcome is `planned` and `files` is empty

#### Scenario: Report an undetermined hook

- **WHEN** a hook condition depends on the result of an earlier script, or
  uninstall hooks cannot be loaded from their source
- **THEN** the outcome is `partial` and the command returns exit code `0`

#### Scenario: Reject a plan

- **WHEN** planning stops because the command would refuse the request
- **THEN** the result has outcome `rejected` and contains what was determined
  before, a finding with disposition `blocking` names the reason, and the command
  returns exit code `1`

#### Scenario: Represent a plan that could not start

- **WHEN** the command line is invalid or project state cannot be read
- **THEN** the JSON object has `result: null` and no findings, the error is
  written to standard error, and the command returns exit code `1`

### Requirement: Classify lifecycle plan findings

A lifecycle plan SHALL report each policy finding as `plan.policy.<rule>` with
its disposition and waiver, and the first rejection with a stable `plan.` code.
A rejection without its own code SHALL use `plan.rejected`. Messages SHALL be
fixed texts without paths, locations, or values.

#### Scenario: Assign rejection codes

- **WHEN** planning is rejected for one of these reasons
- **THEN** the finding uses the matching code:

  | Reason | Code |
  | --- | --- |
  | A target exists and is not managed | `plan.conflict.unmanaged-target` |
  | A target to remove was modified | `plan.conflict.modified-target` |
  | Another pack or link owns a target | `plan.conflict.owned-target` |
  | The strategy forbids replacing a target | `plan.conflict.target-exists` |
  | Contents cannot be merged | `plan.conflict.merge-failed` |
  | A source identifier is in use | `plan.source.identifier-conflict` |
  | A configured source changed its identity | `plan.source.drift` |
  | The pack is already installed | `plan.pack.already-installed` |
  | The pack is not installed | `plan.pack.not-installed` |
  | The installed version conflicts | `plan.pack.version-conflict` |
  | The pack is not available | `plan.pack.unavailable` |
  | The pack is not directly installable | `plan.pack.not-directly-installable` |
  | A required parameter has no value | `plan.parameter.required` |
  | Content contains hidden characters | `plan.content.hidden-characters` |
  | The resulting state cannot be saved | `plan.state.invalid` |

#### Scenario: Identify plan finding subjects

- **WHEN** a lifecycle plan reports a finding
- **THEN** its subject has kind `file`, `source`, `pack`, `parameter`,
  `policy-origin`, `policy-subject`, or `workspace`
- **AND** a policy finding for a source has kind `policy-origin` with its origin as
  `id`, which is not the canonical policy subject that a waiver names
- **AND** `policy-subject` always has the canonical policy subject as `id`

#### Scenario: Report only the first rejection

- **WHEN** a request has several conflicts
- **THEN** the plan reports the one that stopped planning

#### Scenario: Reject by policy

- **WHEN** blocking project policy findings stop planning
- **THEN** these findings are the rejection, and no further rejection is added

### Requirement: Keep sensitive plan data out of standard output

A lifecycle plan in JSON mode SHALL NOT contain source locations, local or
absolute paths, credentials, parameter values, hook commands, arguments, or
environment, digests, or file contents. File paths SHALL be relative to the
project. Detailed messages SHALL be written to standard error.

#### Scenario: Preview a pack with a script hook

- **WHEN** a plan contains a script hook whose arguments render a parameter
- **THEN** standard output names the pack, event, position, and disposition of
  the hook, but neither its command nor the parameter value

#### Scenario: Identify a denied source

- **WHEN** project policy denies a configured source
- **THEN** the finding names the configured source and not its location

### Requirement: Report slow source operations interactively

Luna SHALL report progress for Git and OCI catalog discovery and pack
materialization, external Git sources, Git links and OCI publishing.
Updates SHALL go to standard error in interactive text invocations at info
verbosity or higher. Each update SHALL include a safe configured source
alias or a fixed fallback, an allowlisted phase and elapsed time. Luna SHALL
show completed and total counts when known.

#### Scenario: An interactive source operation takes at least two seconds

- **WHEN** a source operation is still active after two seconds in an eligible invocation
- **THEN** Luna reports its current phase and elapsed time and refreshes no more than once per second across active operations
- **AND** Luna does not report estimated percentages or update while a prompt is active

#### Scenario: Periodic updates are suppressed

- **WHEN** the operation completes within two seconds, streams are redirected, the invocation is noninteractive, JSON is selected, or info logging is disabled
- **THEN** Luna writes no periodic source progress updates

### Requirement: Give safe source failure guidance

At info verbosity or higher, a failed, cancelled or timed-out source operation
SHALL add its last phase and phase-specific next step to standard error.
Source progress and guidance SHALL omit credentials, raw URLs, query strings,
paths and subprocess messages. These diagnostics SHALL preserve the provider
outcome, command exit behavior and JSON result.

#### Scenario: A provider fails while processing a source

- **WHEN** a provider fails, times out or is cancelled
- **THEN** Luna stops updating that operation and reports safe guidance for its last phase
- **AND** the additional guidance does not appear on JSON standard output
