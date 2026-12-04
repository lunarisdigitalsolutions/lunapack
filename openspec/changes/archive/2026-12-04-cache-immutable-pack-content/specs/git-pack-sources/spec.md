# Spec Delta

## ADDED Requirements

### Requirement: Cache selected Git pack content by resolved commit

After a configured Git source resolves successfully and selected pack content
passes existing materialization and validation, LunaPack SHALL persist the
materialized pack content under the shared immutable pack-content cache. Reuse
SHALL require an exact normalized source, selected pack root, full commit, and
cache format match. A hit SHALL avoid repository setup and selected blob
transfer for that pack while retaining ref resolution and all normal lifecycle
validation.

#### Scenario: Reuse selected content from an unchanged commit

- **WHEN** a Git source resolves to a commit already present for the selected
  pack root in a verified cache entry
- **THEN** Luna restores that content through isolated staging without creating a
  fresh sparse Git workspace for the selected pack

#### Scenario: Materialize changed commit content

- **WHEN** a source resolves to a commit different from its cached entries
- **THEN** Luna materializes the selected pack from the newly resolved commit and
  stores a distinct immutable entry

#### Scenario: Preserve transport security checks on reuse

- **WHEN** restoring a cached Git pack requires resolving a mutable remote ref
- **THEN** Luna performs the existing transport and URL-security checks for that
  remote resolution and does not reuse cached transport trust

### Requirement: Include Git pack content cache in shared source cache management

Git pack-content entries SHALL use the same user cache ownership, operation
lease, confinement, inventory, clean, and prune rules as other persistent
Git source material. Equivalent immutable content may be shared by multiple
configured aliases only when their normalized Git source identity, pack root,
and resolved commit match.

#### Scenario: Keep credentials out of Git content cache metadata

- **WHEN** a Git pack-content entry is created for a source accessed with Git
  credentials
- **THEN** cache metadata, names, inventory, and diagnostics contain no embedded
  credentials
