# Proposal

## Why

Pack installation and update rollback can stop after the first restore
exception. That can skip remaining restore entries, mask the original operation
failure, and leave the user unaware that the project is only partially restored.

## What Changes

- Attempt every restore entry recorded by a failed pack installation or update,
  even when an earlier restore entry fails.
- Preserve the original operation failure while reporting every restore failure
  with its project-relative path and reason.
- State explicitly that the project may be partially changed when rollback is
  incomplete, keep the command non-successful, and preserve successful-rollback
  behavior when every restore entry completes.
- Limit this change to pack installation and update transaction rollback.
  Uninstall, managed-file moves, and link rollback paths remain follow-up work.
- Keep recovery-copy location, retention, and cleanup outside this change.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `local-pack-lifecycle`: define complete rollback-attempt and incomplete-rollback
  reporting requirements for pack installation and update.

## Impact

- **Code:** `PackUpdateTransaction` rollback results and the pack lifecycle
  service's install/update failure propagation; focused transaction and
  lifecycle tests.
- **Product:** no command, manifest, lock-file, or schema shape changes; this
  clarifies failure reporting for the existing transactional lifecycle in issue
  #86.
- **Internal documentation:** document the accepted rollback reporting boundary
  in the architecture runtime guidance and a new ADR.
- **Developer documentation:** document how consumers should interpret an
  incomplete rollback and add an `Unreleased` CLI changelog entry.
- **Dependencies:** no new package or external service dependencies.
