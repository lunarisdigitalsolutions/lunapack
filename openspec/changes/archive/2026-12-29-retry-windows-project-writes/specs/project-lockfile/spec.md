# Project Lockfile

## MODIFIED Requirements

### Requirement: Update resolved link state atomically

LunaPack SHALL update or remove link lock records in the same transaction as
corresponding project configuration and managed-file changes. A failure to write
schema-valid link state SHALL trigger restoration of prior link-owned files,
`lunapack.yml`, and `lunapack-lock.yml`. If the project-state write fails during
persistence, LunaPack SHALL attempt to restore both state files independently
and report any failed state restore alongside the original write error.

#### Scenario: Roll back an invalid link lock update

- **WHEN** an install, update, uninstall, or forced definition removal cannot persist valid resolved link state and rollback succeeds
- **THEN** LunaPack restores prior managed files, configuration, and lock state

### Requirement: Update resolved state atomically

LunaPack SHALL update the lock file whenever it adds or removes pack state. On
Windows, LunaPack SHALL retry transient failures when moving staged
`lunapack.yml`, `lunapack-lock.yml`, or managed files into place, with a bounded
wait. When a project-state write fails during persistence, LunaPack SHALL
attempt to restore both state files independently. If rollback succeeds,
`lunapack.yml`, `lunapack-lock.yml`, and managed project files SHALL be unchanged
from before the operation.

#### Scenario: Refuse an invalid lock update

- **WHEN** a lifecycle operation cannot write schema-valid lock state
- **THEN** LunaPack reports a non-success result and preserves the previous configuration, lock file, and managed project files

#### Scenario: Retry a temporary Windows file access failure

- **WHEN** Windows temporarily prevents moving a staged project-state or managed file into place and access returns within the retry window
- **THEN** LunaPack finishes the move using the already staged contents

#### Scenario: Report a failed state restore

- **WHEN** a lifecycle operation fails while persisting project state and one of the state files cannot be restored
- **THEN** LunaPack still attempts to restore the other state file and reports the original write error and the name of each state file it could not restore
