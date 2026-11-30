# Spec Delta

## ADDED Requirements

### Requirement: Report incomplete pack transaction rollback

When `luna install` or `luna update` fails after managed-file mutation begins,
rollback SHALL attempt every tracked restore entry. The command SHALL remain
non-successful, preserve the original operation failure, and report every
restore failure with its project-relative path and reason. If any restore entry
fails, LunaPack SHALL state that the project may be partially changed.

#### Scenario: Continue after a restore entry fails

- **WHEN** an install or update rollback has multiple restore entries and one
  restore entry fails
- **THEN** LunaPack attempts every remaining restore entry and returns a
  non-success result

#### Scenario: Report an incomplete rollback

- **WHEN** two restore entries fail while an install or update is rolling back
- **THEN** LunaPack reports the original operation failure, the project-relative
  path and reason for both restore failures, and a statement that the project
  may be partially changed

#### Scenario: Preserve complete rollback behavior

- **WHEN** an install or update fails and every rollback restore entry succeeds
- **THEN** LunaPack restores the pre-operation managed files, retains the
  original non-success result, and does not report that the project may be
  partially changed

#### Scenario: Report rollback failure after a post-mutation hook failure

- **WHEN** a post-install or post-update hook fails and rollback cannot restore a
  managed target
- **THEN** LunaPack reports the hook failure and the unresolved target path and
  reason, continues remaining restore entries, and states that the project may
  be partially changed
