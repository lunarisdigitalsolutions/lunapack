## ADDED Requirements

### Requirement: Reject option-like lifecycle remap values

`luna install` and `luna update` SHALL reject `--remap-file` and
`--remap-directory` values starting with `-` or a typographic dash before
processing references. Dash-prefixed source paths SHALL remain available with
the `./` prefix.

#### Scenario: Unknown option as a remap value

- **WHEN** install or update receives `--remap-file --bogus=x` or
  `--remap-directory --bogus=x`
- **THEN** it reports the missing value, exits with code `1`, and changes nothing

#### Scenario: Escaped remap source

- **WHEN** a user supplies `--remap-file ./--name.txt=renamed.txt`
- **THEN** it maps the source named `--name.txt`
