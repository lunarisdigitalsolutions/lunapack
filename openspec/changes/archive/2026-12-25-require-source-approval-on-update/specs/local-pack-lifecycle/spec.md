# Spec Delta

## ADDED Requirements

### Requirement: Require source approval for updates

`luna update` SHALL require approval for every external source that the updated
graph needs and the workspace does not configure, under the same rules as
`luna install`. LunaPack SHALL NOT fetch the content of such a source before it is
approved. An approved source SHALL be added to the workspace configuration even
when the selected files are the same as before.

#### Scenario: Update to a version that adds a source without approval

- **WHEN** a pack or one of its dependencies requires a source that is not
  configured, interaction is unavailable, and the user runs `luna update` without
  `--accept-sources`
- **THEN** LunaPack returns a non-success result without fetching the source
  content or changing project files or state

#### Scenario: Update a pack whose version is unchanged

- **WHEN** an installed version now requires another source and the user runs
  `luna update` for that pack or for all packs
- **THEN** LunaPack requires approval before it fetches the source content

#### Scenario: Update again with an approved source

- **WHEN** a later version requires a source that an earlier install or update added
  to the workspace
- **THEN** LunaPack updates the pack without requesting approval

#### Scenario: Update to a version that changes a source

- **WHEN** a later version requires another repository, ref, or base path
- **THEN** LunaPack requires approval for the changed source

### Requirement: Report required source approval without requesting it

`luna update --dry-run` and `luna outdated` SHALL report a source that needs
approval and SHALL NOT request or record approval. `luna outdated` SHALL NOT fetch
the content of that source.

#### Scenario: Preview an update that adds a source

- **WHEN** a user runs `luna update --dry-run` for a version that adds a source
- **THEN** LunaPack reports the source as requiring approval, as an install preview
  does, and a later update still requires approval

#### Scenario: Report an installed version that needs a new source

- **WHEN** an installed version requires a source that is not configured and the
  user runs `luna outdated`
- **THEN** LunaPack reports the pack with the reason
  `external source approval required`
