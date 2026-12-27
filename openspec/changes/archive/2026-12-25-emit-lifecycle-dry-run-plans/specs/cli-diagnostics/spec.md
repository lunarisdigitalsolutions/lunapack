# Spec Delta

## MODIFIED Requirements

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

## ADDED Requirements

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
