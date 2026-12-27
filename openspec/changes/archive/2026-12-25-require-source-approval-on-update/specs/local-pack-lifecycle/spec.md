# Spec Delta

## ADDED Requirements

### Requirement: Require source approval for updates

`luna update` SHALL require approval for every external source that the updated
graph needs and the workspace does not configure, under the same rules as
`luna install`. Without approval, the update SHALL change nothing. Results of packs
and links that the same command processed before it SHALL remain. An approved source
SHALL be added to the workspace configuration even when the selected files are the
same as before.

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

#### Scenario: Update to a replacement that adds a source

- **WHEN** a pack that replaces an installed pack requires a source that is not
  configured and the user updates by the earlier ID, by the new ID, or all packs
- **THEN** LunaPack requires approval and leaves the installed pack unchanged without it

#### Scenario: Update several packs when a later one needs approval

- **WHEN** a user names several packs and the update of a pack with a pinned version
  needs approval that is not given
- **THEN** LunaPack returns a non-success result, leaves that pack and the packs after
  it unchanged, and keeps the updates of the packs before it

### Requirement: Report required source approval without requesting it

`luna update --dry-run` and `luna outdated` SHALL report a source that needs
approval and SHALL NOT request or record approval. `luna outdated` SHALL resolve
only the ref of that source and SHALL NOT fetch its content.

#### Scenario: Preview an update that adds a source

- **WHEN** a user runs `luna update --dry-run` for a version that adds a source
- **THEN** LunaPack reports the source as requiring approval, as an install preview
  does, and a later update still requires approval

#### Scenario: Report an installed version that needs a new source

- **WHEN** an installed version requires a source that is not configured and the
  user runs `luna outdated`
- **THEN** LunaPack reports the pack with the reason
  `external source approval required`

### Requirement: Limit access to a source before approval

Before approval, an install or update that is not a dry run SHALL resolve only the
declared ref of an external source and SHALL NOT fetch its content. A dry run MAY
fetch the content to plan the file changes. It SHALL store that content only in a
temporary folder and SHALL remove the folder before the command ends. When blocking
project policy denies the source, LunaPack SHALL NOT contact it, also in a dry run.

#### Scenario: Decline a source in an update

- **WHEN** an update needs a new source and approval is not given
- **THEN** LunaPack has resolved the declared ref of the source and has not fetched
  its content

#### Scenario: Preview content of a source that is not approved

- **WHEN** a dry run of an install or update needs a new source
- **THEN** LunaPack fetches the content into a temporary folder, reports the planned
  file changes, and removes the folder

#### Scenario: Preview an update with a denied source

- **WHEN** blocking project policy denies the new source and the user runs
  `luna update --dry-run`
- **THEN** LunaPack reports the policy finding without contacting the source

### Requirement: Decline source confirmations by default

The confirmations for adding external sources and for switching a pack to another
configured source SHALL default to no. LunaPack SHALL show the default in the prompt
and SHALL decline when the user presses Enter or when the answer cannot be read.

#### Scenario: Press Enter at a source confirmation

- **WHEN** LunaPack asks to add external sources or to switch the source of a pack and
  the user presses Enter
- **THEN** LunaPack declines the request and changes neither configuration, managed
  files, nor lock state

#### Scenario: Read no answer at a source confirmation

- **WHEN** LunaPack asks for one of these confirmations and cannot read an answer
- **THEN** LunaPack declines the request
