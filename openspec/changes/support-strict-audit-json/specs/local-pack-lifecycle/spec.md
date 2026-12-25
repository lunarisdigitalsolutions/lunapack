# Spec Delta

## REMOVED Requirements

### Requirement: Distinguish strict audit outcomes

**Reason**: It rejected `--strict` with `--format json`. The replacement below
keeps every other scenario.

**Migration**: Use `luna audit --strict --format json`. Exit codes for text
output do not change.

## ADDED Requirements

### Requirement: Distinguish strict audit outcomes in every format

`luna audit --strict` SHALL return exit code `0` when all locked targets match,
`2` when one or more targets are missing or modified, and `1` for invalid usage
or unreadable project or target state. It SHALL report unreadable state as an
operation error, not as an integrity violation. The `text` and `json` formats
SHALL use the same evaluation and return the same exit code for the same project
state and options.

#### Scenario: Return success for matching targets

- **WHEN** strict audit can read project state and every locked target matches
  its recorded digest
- **THEN** it returns exit code `0`

#### Scenario: Return the integrity-violation code

- **WHEN** strict audit completes with one or more missing or modified targets
- **THEN** it returns exit code `2`

#### Scenario: Return the operation-error code

- **WHEN** strict audit encounters invalid command usage or cannot read project
  or target state, including explicit-null required collections
- **THEN** it reports the operation error and returns exit code `1`

#### Scenario: Return the same exit code for JSON output

- **WHEN** a user combines `--strict` with `--format json`
- **THEN** LunaPack writes the strict audit result as JSON and returns the exit
  code that text output returns for the same project state and options
