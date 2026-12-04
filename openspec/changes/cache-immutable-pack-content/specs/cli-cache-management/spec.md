# Spec Delta

## ADDED Requirements

### Requirement: Inventory immutable pack-content caches

`luna cache info` SHALL inspect the user-global immutable Git and OCI
pack-content roots and report each recognized entry's provider, path, byte size,
age, format version, active state, and immutable source class without exposing
credentials. It SHALL report absent roots without creating them and SHALL NOT
resolve remote sources or require valid project state.

#### Scenario: Report Git and OCI entries separately

- **WHEN** the cache contains both Git commit and OCI digest entries
- **THEN** `luna cache info` distinguishes their provider and immutable identity
  class in its inventory

#### Scenario: Inspect without project configuration

- **WHEN** the selected workspace has no valid `lunapack.yml`
- **THEN** cache inventory still reports global pack-content cache entries using
  local metadata only

### Requirement: Lease and reclaim pack-content cache entries safely

Pack-content cache readers and writers SHALL hold operation leases from first
entry access through the last read, restore, verification, or promotion. Cache
cleanup SHALL skip and report active entries, SHALL recheck leases before
deletion, and SHALL reclaim eligible inactive temporary or completed entries
under the existing clean and prune rules. Unknown child shapes SHALL NOT be
deleted.

#### Scenario: Preserve an active OCI restore

- **WHEN** cleanup runs while another process restores a leased OCI cache entry
- **THEN** cleanup leaves that entry unchanged and continues with other eligible
  entries

#### Scenario: Reclaim an abandoned promotion workspace

- **WHEN** a process terminated after creating a recognized private promotion
  workspace
- **THEN** cleanup may reclaim that inactive workspace under the selected age rule
  without deleting a completed cache entry

### Requirement: Delete corrupt recognized entries without following aliases

Cleanup and on-demand repair SHALL validate cache-entry shape and root
membership before deletion. A recognized corrupt entry SHALL be removable when
its local lease is available, but a symbolic link, junction, reparse point, or
traversal that could escape the owned cache root SHALL be refused and never
followed.

#### Scenario: Remove a corrupt owned entry

- **WHEN** a recognized completed entry has malformed metadata and is inactive
- **THEN** cleanup may remove that owned entry without touching its parent root or
  unrelated siblings

#### Scenario: Refuse an escaping cache child

- **WHEN** a pack-content entry name resolves outside the owned cache root
- **THEN** Luna reports the unsafe path and deletes nothing at that escape target
