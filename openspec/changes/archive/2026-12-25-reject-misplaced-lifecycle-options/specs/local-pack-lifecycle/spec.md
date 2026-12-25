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
- **AND** it does the same for short aliases, bundled short options, and values
  attached with `=` or `:`, such as `-d -D`, `-d -Da`, `-d=-D`, and `-d:-D`

#### Scenario: Reject conflicting pack options before a link changes

- **WHEN** a user runs `luna install <link> <pack>` with options that packs
  cannot combine, such as `--no-variables --skip-variable <name>`
- **THEN** LunaPack changes neither the link nor the pack

### Requirement: Reject lifecycle option values that start with a dash

`luna install`, `luna update`, and `luna uninstall` SHALL reject a
`--destination`, `--parameter`, `--skip-variable`, or `--scripts` value that
starts with `-` or a typographic dash before they process the first reference. A
remapping source and the part of a parameter value after `=` MAY start with a
dash.

#### Scenario: Reject a destination that starts with a dash

- **WHEN** a user runs `luna install <pack> --destination --bogus`, or passes
  another destination that starts with `-` or a typographic dash
- **THEN** LunaPack changes nothing and explains that `./--bogus` selects a
  directory with that name

#### Scenario: Accept an escaped destination

- **WHEN** a user runs `luna install <pack> --destination ./--bogus`
- **THEN** LunaPack installs the pack into the directory `--bogus`

#### Scenario: Accept a dash inside a parameter value

- **WHEN** a user runs `luna install <pack> --parameter level=-1`
- **THEN** LunaPack passes `-1` as the value of the parameter `level`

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
