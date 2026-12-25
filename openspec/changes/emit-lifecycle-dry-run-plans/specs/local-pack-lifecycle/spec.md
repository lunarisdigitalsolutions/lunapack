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
