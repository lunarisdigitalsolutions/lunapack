# CLI Cache Management Specification

## Purpose

Let users inspect and reclaim Luna-owned generated cache data without deleting
active work, authoritative state, or files outside documented Luna locations.

## Requirements

### Requirement: Inventory documented Luna cache locations without mutation

`luna cache info` SHALL inspect the user Git link cache, the selected
project's user-profile Git metadata cache, any recognized legacy project
metadata cache, and Luna-owned Git discovery, operation, link, and OCI temporary
roots. It SHALL report each location even when it is absent and SHALL NOT
create, update, or delete filesystem content.

#### Scenario: Report every known location

- **WHEN** a user runs `luna cache info`
- **THEN** Luna reports the resolved path and inventory for every documented
  persistent and temporary cache location

#### Scenario: Report an absent location

- **WHEN** a documented cache location does not exist
- **THEN** Luna reports it as empty or absent without creating it

#### Scenario: Leave state unchanged during inspection

- **WHEN** a user runs `luna cache info` for a workspace containing cache data
- **THEN** project configuration, lock state, credentials, user settings, and
  cache files remain unchanged

### Requirement: Report entry state, size, and age

Each recognized inventory entry SHALL report its kind, path, byte size, age,
and active or eligible state. Size SHALL be the sum of regular-file lengths in
the entry, and age SHALL be measured from the newest owned filesystem
last-write timestamp to the inventory time; a future timestamp SHALL produce an
age of zero.

#### Scenario: Account for nested cache content

- **WHEN** a cache entry contains nested regular files
- **THEN** Luna reports their combined byte size and the age derived from the
  newest owned timestamp

#### Scenario: Bound age when local time moves backward

- **WHEN** every timestamp for an entry is later than the inventory time
- **THEN** Luna reports an age of zero and does not select the entry as old

### Requirement: Select cleanup entries by command

`luna cache clean` SHALL select every inactive recognized entry. `luna cache
prune --days N` SHALL require a non-negative integer and SHALL select only
inactive recognized entries whose age is at least `N` days. A value of zero
SHALL select every inactive recognized entry.

#### Scenario: Clean every inactive entry

- **WHEN** a user runs `luna cache clean`
- **THEN** Luna selects all inactive recognized persistent-cache and temporary
  entries

#### Scenario: Prune at the age boundary

- **WHEN** a recognized entry is exactly `N` days old and the user runs `luna
cache prune --days N`
- **THEN** Luna selects that entry for cleanup

#### Scenario: Reject a negative age

- **WHEN** a user runs `luna cache prune --days -1`
- **THEN** Luna rejects the command before inspecting or deleting cache entries

### Requirement: Require explicit confirmation for destructive cleanup

Cleanup commands SHALL preview the selected locations and entries before
deleting them. Interactive use SHALL default to No, and `--yes` SHALL
explicitly bypass the prompt. Non-interactive use without `--yes` SHALL delete
nothing and return non-zero.

#### Scenario: Decline an interactive cleanup

- **WHEN** a user runs a cleanup command at an interactive terminal and accepts
  the default response
- **THEN** Luna deletes nothing and returns success

#### Scenario: Confirm a non-interactive cleanup

- **WHEN** a user runs a cleanup command in a non-interactive environment with
  `--yes`
- **THEN** Luna proceeds with the selected inactive entries

#### Scenario: Refuse an unconfirmed non-interactive cleanup

- **WHEN** a user runs a cleanup command in a non-interactive environment
  without `--yes`
- **THEN** Luna reports that confirmation is required, deletes nothing, and
  returns non-zero

### Requirement: Preserve active cache entries

Luna SHALL coordinate cache and temporary-workspace producers with an operation
lease held from creation or first access through the producer's last read or
write. Cleanup SHALL acquire that lease before deletion and SHALL skip and
report an entry owned by another active operation.

#### Scenario: Skip a concurrent temporary operation

- **WHEN** a Luna operation holds the lease for a temporary workspace while
  another process runs cache cleanup
- **THEN** cleanup reports the workspace as active, leaves all of its content
  unchanged, and continues with other entries

#### Scenario: Reclaim a workspace from a terminated process

- **WHEN** a process terminated and left a Luna temporary workspace with no live
  operation holding its lease
- **THEN** cleanup treats the recognized workspace as eligible, subject to the
  selected command's age rule

#### Scenario: Recheck before deletion

- **WHEN** an inactive entry becomes leased after cleanup preview but before its
  deletion
- **THEN** cleanup skips that entry instead of deleting active producer content

### Requirement: Confine cleanup to owned cache roots and entry shapes

Luna SHALL derive cleanup roots only from the platform/user cache path,
selected-workspace project cache path, and system temporary path. It SHALL
delete only recognized Luna entry names below those roots and SHALL never delete
the roots, project files, user settings, credentials, lock state, or arbitrary
caller-supplied paths.

#### Scenario: Ignore an unrelated child

- **WHEN** a documented cache root contains a child whose name and shape are
  not recognized as Luna-owned cache content
- **THEN** Luna reports it as unmanaged or omits it from cleanup and never
  deletes it

#### Scenario: Preserve the root directory

- **WHEN** cleanup removes every eligible entry below a documented root
- **THEN** Luna removes the recognized entry content and leaves the root
  location and unrelated siblings intact

### Requirement: Refuse filesystem alias and root escapes

Luna SHALL validate root membership and reject symbolic-link, junction,
reparse-point, or traversal paths that could resolve outside a documented
cleanup root. A candidate that cannot be proven safe SHALL NOT be opened
recursively or deleted.

#### Scenario: Reject an escaping link

- **WHEN** a recognized cache-entry name is a link or reparse point that targets
  content outside its documented root
- **THEN** Luna reports the unsafe entry, does not follow or delete the target,
  and continues inspecting other entries

#### Scenario: Reject a traversal before deletion

- **WHEN** normalized candidate resolution would escape its documented root
- **THEN** Luna fails that candidate without deleting any path

### Requirement: Continue cleanup after independent failures

Inventory and cleanup SHALL continue after an individual entry inspection or
removal failure. Luna SHALL report every failure, remove all independently
eligible safe entries, and return non-zero if any required inspection or
removal fails. Active skips, an empty selection, or a declined prompt SHALL NOT
alone cause failure.

#### Scenario: Remove later entries after a failure

- **WHEN** one eligible entry cannot be removed and a later eligible entry can
  be removed
- **THEN** Luna reports the first failure, removes the later entry, and returns
  non-zero

#### Scenario: Continue after one unreadable location

- **WHEN** one documented location cannot be inspected but another can
- **THEN** `luna cache info` reports the available inventory and the location
  failure, continues, and returns non-zero

### Requirement: Keep cache maintenance independent of project state and network

Cache commands SHALL use only resolved filesystem locations and SHALL NOT
require valid `lunapack.yml`, lock state, user preferences, credentials, or
remote connectivity. They SHALL NOT create missing project state or contact a
configured source.

#### Scenario: Inspect with unreadable project state

- **WHEN** selected-workspace project configuration or user preferences are
  unreadable
- **THEN** `luna cache info` still reports the selected project's derived user-profile
  cache location, legacy project location, and global and temporary locations

#### Scenario: Clean without network access

- **WHEN** a cleanup command runs with configured remote sources unavailable
- **THEN** Luna completes local inventory and eligible cleanup without making
  network or credential-store requests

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
