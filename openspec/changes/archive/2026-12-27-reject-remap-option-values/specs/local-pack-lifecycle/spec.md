<!-- markdownlint-disable MD041 -->

## MODIFIED Requirements

### Requirement: Reject lifecycle option values that start with a dash

`luna install`, `luna update`, and `luna uninstall` SHALL reject a
`--destination`, `--parameter`, `--skip-variable`, or `--scripts` value that
starts with `-` or a typographic dash before they process the first reference.
`luna install` and `luna update` SHALL also reject such values for
`--remap-file` and `--remap-directory`. A remapping source that starts with a
dash remains available with a `./` prefix. The part of a parameter value after
`=` MAY start with a dash.

#### Scenario: Reject an unknown option as a remapping

- **WHEN** a user runs install or update with `--remap-file --bogus=x` or
  `--remap-directory --bogus=x`
- **THEN** LunaPack reports the missing value, returns exit code `1`, and changes nothing

#### Scenario: Accept an escaped remapping source

- **WHEN** a user remaps a source starting with a dash using `./`, such as
  `--remap-file ./--name.txt=renamed.txt`
- **THEN** LunaPack applies the mapping to the source named `--name.txt`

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
