# Spec Delta

## ADDED Requirements

### Requirement: Define earlier pack IDs

The `pack.yml` schema SHALL allow an optional `replaces` list of up to 16 unique
pack IDs. An entry SHALL NOT equal the pack's own ID. Manifests that omit the
property SHALL remain valid.

#### Scenario: Declare an earlier ID

- **WHEN** a pack manifest lists a valid earlier ID in `replaces`
- **THEN** the manifest is valid

#### Scenario: Reject a self-reference

- **WHEN** a pack manifest lists its own ID in `replaces`
- **THEN** validation fails
