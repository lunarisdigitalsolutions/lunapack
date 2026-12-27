# Spec Delta

## ADDED Requirements

### Requirement: Preview a pack uninstall

`luna uninstall` SHALL accept `--dry-run` (`-D`) for packs. The preview SHALL use
the removal plan of the real command. It SHALL report removed packs, the action
for each of their managed files, hook handling, and external sources that lose
their last consumer. It SHALL NOT ask for script consent, run a hook, or change
project files or state.

#### Scenario: Preview an uninstall

- **WHEN** a user runs `luna uninstall <pack> --dry-run` for an installed pack
- **THEN** LunaPack lists the packs and files that the command would remove and
  returns exit code `0` without changing the workspace

#### Scenario: Show files that stay

- **WHEN** a removed pack recorded a target that another installed pack still
  uses, or content merged by lines or as JSON
- **THEN** the preview says that the file stays in the project

#### Scenario: Preview an uninstall of a required pack

- **WHEN** another installed pack requires the requested pack
- **THEN** the preview says that the pack stays installed and that only its entry in
  `lunapack.yml` is removed

#### Scenario: Reject a modified target in the preview

- **WHEN** a file that the uninstall would remove was modified
- **THEN** the preview fails with the message and exit code of the real command

#### Scenario: Preview without the pack source

- **WHEN** the installed release cannot be loaded from its source
- **THEN** the preview warns that uninstall hooks are unavailable and still lists
  the packs and files that would be removed

#### Scenario: Preview several packs

- **WHEN** a text preview names several packs
- **THEN** LunaPack plans each of them against the current state

### Requirement: Check the resulting state in lifecycle previews

A pack install, update, or uninstall preview SHALL fail when the resulting project
state could not be saved, with the message of the real command. It SHALL NOT write
this state. An update that would save nothing SHALL NOT be checked.

#### Scenario: Preview a state that exceeds a limit

- **WHEN** the lock file that an install would write exceeds its resource limit
- **THEN** the text preview and the install fail with the same message and exit code
  `1`
- **AND** a JSON plan is `rejected` with the finding `plan.state.invalid`

#### Scenario: Preview a source-only update that exceeds a limit

- **WHEN** a named or all-packs update would only add an external source, and
  the resulting project configuration exceeds its resource limit
- **THEN** the preview and an update with source approval fail with the same
  message and exit code `1`
- **AND** a JSON plan is `rejected` with the finding `plan.state.invalid`

### Requirement: Limit JSON lifecycle output to one dry run

`luna install`, `luna update`, and `luna uninstall` SHALL reject
`--format json` without `--dry-run`, with more than one reference, or with an
option that requires prompts, before planning starts. `luna update` without a
reference SHALL produce one plan for all installed packs.

#### Scenario: Reject JSON for a real change

- **WHEN** a user runs `luna install <pack> --format json` without `--dry-run`
- **THEN** LunaPack changes nothing, writes a JSON object with `result: null`,
  and returns exit code `1`

#### Scenario: Reject several references

- **WHEN** a user requests a JSON plan for two packs
- **THEN** LunaPack rejects the command with `result: null` and exit code `1`

#### Scenario: Plan all updates

- **WHEN** a user runs `luna update --dry-run --format json`
- **THEN** LunaPack emits one plan that covers every installed pack

#### Scenario: Reject prompting options

- **WHEN** a user combines `--format json` with `--prompt` or
  `--prompt-parameters`
- **THEN** LunaPack rejects the command with `result: null` and exit code `1`

#### Scenario: Plan without prompting

- **WHEN** a JSON dry run runs in an interactive terminal and a parameter has a
  default
- **THEN** LunaPack uses the default without asking

#### Scenario: Require a missing parameter

- **WHEN** a JSON dry run needs a required parameter that has no value
- **THEN** the plan is rejected, and standard error names the `--parameter`
  option to pass
