# Spec Delta

## REMOVED Requirements

### Requirement: Distinguish strict audit outcomes

**Reason**: It rejected `--strict` with `--format json`. The requirement is
replaced, not dropped: the one below keeps every other scenario and also names
the policy outcomes. OpenSpec does not let a renamed or modified requirement drop
a scenario, so this delta removes the old one and adds the new one.

**Migration**: Use `luna audit --strict --format json`. Exit codes for text
output do not change.

## ADDED Requirements

### Requirement: Distinguish strict audit outcomes in every format

`luna audit --strict` SHALL return exit code `0` when all locked targets match and
no blocking policy finding applies, `2` when a target is missing or modified or a
blocking policy finding applies, and `1` for invalid usage, invalid policy, or
unreadable project or target state. It SHALL report unreadable state as an
operation error, not as an integrity violation. The `text` and `json` formats
SHALL use the same evaluation and return the same exit code for the same project
state and options.

#### Scenario: Return success for matching targets

- **WHEN** strict audit can read project state, every locked target matches its
  recorded digest, and no blocking policy finding applies
- **THEN** it returns exit code `0`

#### Scenario: Return the integrity-violation code

- **WHEN** strict audit completes with one or more missing or modified targets or
  blocking policy findings
- **THEN** it returns exit code `2`

#### Scenario: Return the operation-error code

- **WHEN** strict audit encounters invalid command usage or invalid policy, or
  cannot read project or target state, including explicit-null required
  collections
- **THEN** it reports the operation error and returns exit code `1`

#### Scenario: Return the same exit code for JSON output

- **WHEN** a user combines `--strict` with `--format json`
- **THEN** LunaPack writes the strict audit result as JSON and returns the exit
  code that text output returns for the same project state and options
