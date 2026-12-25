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

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `local-pack-lifecycle`: state the approval rules for updates explicitly.

## Impact

- Update planning in the CLI, and its unit and integration tests.
- Noninteractive updates that need a new source fail without `--accept-sources`.
- Developer documentation and the CLI changelog.
- No manifest, configuration, lock-file, or dependency change.
