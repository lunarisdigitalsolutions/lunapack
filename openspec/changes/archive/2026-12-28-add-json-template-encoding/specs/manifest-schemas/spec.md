# Manifest schema changes

## ADDED Requirements

### Requirement: Validate the managed-file template format opt-in

Pack manifest validation and the published `pack.yml` schema SHALL allow a
managed-file selector to declare `templateFormat: json` only when `template`
is `true`. A pack with such a selector SHALL NOT declare a parameter named
`json`. Omitting the format SHALL preserve the existing defaults.

#### Scenario: Accept a JSON template selector

- **WHEN** a managed-file selector sets `template: true` and
  `templateFormat: json`
- **THEN** the CLI and schema accept the format opt-in

#### Scenario: Reject invalid format options

- **WHEN** a managed-file selector names an unsupported format or declares a
  format without enabling template rendering
- **THEN** the CLI and schema reject the manifest

#### Scenario: Reserve the JSON namespace only in opted-in packs

- **WHEN** a pack declares a managed JSON template and a parameter named `json`
- **THEN** the CLI and schema reject the conflicting declaration
