# Spec Delta

## ADDED Requirements

### Requirement: Reject invalid lifecycle options before processing references

`luna install`, `luna update`, and `luna uninstall` SHALL reject an unknown
option, and an option of the command in place of a required option value, before
they process the first reference. The rejected command SHALL return exit code `1`
and SHALL NOT change project files, project state, or user state.

#### Scenario: Reject an unknown option

- **WHEN** a user runs `luna uninstall <pack> --dry-run`, or passes any other
  option that the command does not define, before, between, or after references
- **THEN** LunaPack reports the unrecognized option and changes nothing

#### Scenario: Reject an option in place of a value

- **WHEN** an option that requires a value is followed by an option of the command,
  such as `luna install <pack> --destination --dry-run`
- **THEN** LunaPack names the option without a value and the option it found, and
  changes nothing

### Requirement: Validate every lifecycle reference before processing any

`luna install`, `luna update`, and `luna uninstall` SHALL accept references of the
form `<id>` or `<id>@<version>` with pack-ID syntax and a semantic version. When
any reference has another form, the command SHALL return exit code `1` without
processing a reference. A reference with valid syntax that fails later SHALL NOT
revert the references processed before it.

#### Scenario: Reject an invalid reference among valid references

- **WHEN** one of several references has invalid syntax, such as `/D`,
  `pack@latest`, or an option written with a typographic dash
- **THEN** LunaPack reports that reference and processes none of the references

#### Scenario: Keep earlier results when a valid reference fails

- **WHEN** every reference has valid syntax and a later one names an unknown pack
- **THEN** LunaPack returns a non-success result and keeps the results of the
  references processed before it
