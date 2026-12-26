# Proposal

## Why

The specification requires approval for a missing external source before an
install or an update changes the project. `luna update` did not enforce this,
while its dry run asked for approval that it should only report.

## What Changes

- Require approval in `luna update` under the same rules as `luna install`.
- Report required approval in `luna update --dry-run` without asking, as
  `luna install --dry-run` does.
- Report required approval in `luna outdated` without asking and without fetching
  the source content.
- Add an approved source to the workspace even when the selected files stay the
  same, so that the next update does not ask again.
- Default to no when LunaPack asks to add external sources, as specified, and also
  when it asks to grant script trust, reset script denial, or switch a source.
- State what LunaPack contacts and fetches before approval.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `local-pack-lifecycle`: state the approval rules for updates and the default of the
  source confirmations explicitly.
- `cli-project-configuration`: state the default of the trust confirmations.

## Impact

- Update planning in the CLI, and its unit and integration tests.
- Noninteractive updates that need a new source fail without `--accept-sources`.
- Pressing Enter declines these confirmations instead of accepting them.
- Developer documentation and the CLI changelog.
- No manifest, configuration, lock-file, or dependency change.
