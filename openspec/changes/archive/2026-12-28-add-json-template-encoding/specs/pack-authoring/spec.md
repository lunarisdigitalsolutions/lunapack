# Pack authoring changes

## ADDED Requirements

### Requirement: Author managed JSON templates from the CLI

Managed-file add commands SHALL accept `--template-format json` with
`--template` and persist both fields on the selector. A missing `--template`
flag or unsupported format SHALL cause validation to fail without rewriting
the manifest.

#### Scenario: Add a JSON template from the CLI

- **WHEN** an author runs `luna pack add file settings.json --template --template-format json`
- **THEN** the selector has `template: true` and `templateFormat: json`
