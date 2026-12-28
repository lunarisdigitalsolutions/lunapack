# Pack template rendering changes

## ADDED Requirements

### Requirement: Encode strings in opted-in JSON templates

When a selected managed file declares `template: true` and
`templateFormat: json`, LunaPack SHALL expose `json.string` to its Scriban
template. The helper SHALL accept a non-null string and SHALL return one
complete, quoted JSON string value via an AOT-compatible standard JSON
serializer. Missing, null, and non-string inputs SHALL fail rendering.
Template authors MAY write JSON literals directly.

#### Scenario: Preserve the exact string value

- **WHEN** a managed JSON template calls `json.string` with quotes, backslashes,
  controls, multiline Unicode, already escaped text, or an empty string
- **THEN** parsing the generated JSON produces the original string

#### Scenario: Reject an invalid helper argument

- **WHEN** a managed JSON template calls `json.string` with a missing, null, or
  non-string input
- **THEN** rendering fails and reports the template without exposing inputs

### Requirement: Validate opted-in JSON during planning

LunaPack SHALL validate each complete rendered JSON template as one strict
UTF-8 JSON value, within existing resource limits, during install and update
planning, including dry runs. Rendering or validation failure SHALL reject
the affected plan before it mutates project files or state. Diagnostics SHALL
identify the template without including input values or rendered content.

#### Scenario: Reject invalid rendered JSON during planning

- **WHEN** install, update, or a dry run of either renders invalid JSON from
  a selected JSON template
- **THEN** planning fails before project files or state change and reports the
  template and output position without including the rendered content

### Requirement: Preserve ordinary template behavior

Omitting the format SHALL preserve existing copy and raw template behavior.
Instruction templates and lifecycle script arguments SHALL NOT gain the
`json.string` helper.

#### Scenario: Preserve raw rendering without the opt-in

- **WHEN** a managed-file selector has `template: true` and no `templateFormat`
- **THEN** its output bytes follow ordinary Scriban rendering without JSON
  validation or the `json.string` helper
