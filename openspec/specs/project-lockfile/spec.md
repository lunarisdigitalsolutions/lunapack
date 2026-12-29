# project-lockfile Specification

## Purpose

Persist the exact resolved pack graph and managed-file ownership separately from portable project configuration so lifecycle operations remain reproducible.

## Requirements

### Requirement: Persist a versioned resolved pack graph

LunaPack SHALL persist resolved installation state in `lunapack-lock.yml`, separate from `lunapack.yml`. The lock file SHALL declare its own schema version and record every resolved root and transitive pack exactly once by ID and exact Semantic Version, each pack's configured pack-source provenance, its composite references, and every managed target path with its installed SHA-256 digest. For a Git-sourced pack, pack-source provenance SHALL include the repository URL, configured ref when present, configured source path when present, and immutable resolved commit SHA used to obtain the pack.

For each used external source, the owning pack record SHALL map its pack-local alias to the authoritative workspace source identifier and record the normalized fingerprint, canonical requested ref, and resolved commit. For every externally sourced managed file, the lock SHALL record the owning pack and version, pack-local alias, authoritative workspace source identifier, source fingerprint, source-relative path, manifest-declared target, effective project-relative target, strategy data, and installed content hash. Consumer relationships SHALL exist only in `lunapack-lock.yml`; `lunapack.yml` SHALL not contain pack or link consumer metadata. The lock file SHALL not add source configuration to pack manifests beyond their declarative pack-local requirements.

#### Scenario: Lock a composite installation

- **WHEN** LunaPack installs a requested composite pack with transitive references
- **THEN** `lunapack-lock.yml` records the complete resolved graph, pack and external-source provenance, and managed-file digests for all resolved packs

#### Scenario: Lock a contentless composite pack

- **WHEN** LunaPack installs a composite pack that declares references but no managed files
- **THEN** the lock file records the composite pack and its resolved references without managed-file entries for that pack

#### Scenario: Lock a Git-sourced pack

- **WHEN** LunaPack installs a pack resolved from a Git source
- **THEN** `lunapack-lock.yml` records the pack source repository URL, configured ref and path when present, and resolved commit SHA for that pack

#### Scenario: Lock an externally sourced file

- **WHEN** a pack installs a file selected through pack alias `upstream` and mapped to workspace source `awesome-copilot`
- **THEN** the lock records both identifiers, the normalized fingerprint, canonical ref, resolved commit, source path, declared and effective targets, owner, version, and installed hash

### Requirement: Persist declared and effective managed-file identities

The versioned `lunapack-lock.yml` schema SHALL record each managed file's manifest-declared target identity, effective project-relative target, installed SHA-256 digest, and existing strategy data. An externally sourced file SHALL additionally retain its source-relative path and pack-to-workspace source mapping. Lifecycle operations SHALL use the declared identity and source mapping to correlate files across release and external-ref changes and the effective target to locate files in the project. The lock schema SHALL evolve compatibly: LunaPack SHALL accept existing lock files, derive declared targets from their recorded destination behavior when possible, and write the current schema on the next successful lifecycle mutation. Existing records without external-source fields SHALL remain valid for files sourced from their owning pack. If a declared target or required external provenance cannot be derived safely, LunaPack SHALL fail without changing project files or state.

#### Scenario: Lock a remapped managed file

- **WHEN** installation remaps `docs/adr/template.md` to `docs/architecture/adr/_template.md`
- **THEN** the lock file records the declared target, effective target, and installed digest for that managed file

#### Scenario: Upgrade existing destination lock state

- **WHEN** an existing lock file records a directly requested pack destination and a lifecycle command successfully mutates its state
- **THEN** the resulting lock file uses the current schema and preserves the derived declared and effective targets

#### Scenario: Preserve a legacy pack-owned file record

- **WHEN** an existing lock record has no external-source fields because its content came from the owning pack
- **THEN** LunaPack continues to read it as pack-sourced content

#### Scenario: Reject an unresolvable legacy lock record

- **WHEN** LunaPack cannot safely derive a declared target for a legacy managed file record
- **THEN** it returns a non-success result without changing project files, configuration, or lock state

### Requirement: Persist resolved Luna Link provenance and ownership

LunaPack SHALL persist every installed link exactly once in `lunapack-lock.yml`,
separate from portable definitions in `lunapack.yml`. Each record SHALL contain
the link name, immutable configured-source identity, canonical
installed-definition digest, and every selected file's normalized source path,
declared target identity, effective target, and installed SHA-256 digest.
Git-backed links SHALL also record the effective ref and resolved commit. Local
links SHALL use selected paths and content digests as authoritative resolution
evidence.

#### Scenario: Lock a Git-backed link

- **WHEN** LunaPack installs a link from a Git source
- **THEN** the lock file records its source identity, effective ref, resolved commit, definition digest, and complete per-file provenance and ownership

#### Scenario: Lock a local link

- **WHEN** LunaPack installs a link from a local source
- **THEN** the lock file records its source identity, definition digest, and each selected source path, target identity, effective target, and content digest

#### Scenario: Detect a changed definition

- **WHEN** a configured link's canonical definition digest differs from its installed lock record
- **THEN** LunaPack treats the installed link definition as changed without relying on file timestamps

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

### Requirement: Enforce unique managed-file ownership across roots

A project-relative target SHALL be owned by at most one resolved root, whether
that root is a pack or a link. LunaPack SHALL reject a lifecycle plan that
assigns one effective target to multiple roots unless an existing explicit
adoption rule permits the proposed ownership transition.

#### Scenario: Reject a link target owned by a pack

- **WHEN** a selected link file maps to a target already owned by an installed pack
- **THEN** LunaPack returns a non-success result without changing project files or state

#### Scenario: Reject duplicate link ownership

- **WHEN** two installed or proposed links map selected files to the same effective target
- **THEN** LunaPack returns a non-success result without changing project files or state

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

### Requirement: Preserve only reachable transitive packs

LunaPack SHALL retain a transitive pack in `lunapack-lock.yml` while it remains reachable from at least one requested root pack in `lunapack.yml`. LunaPack SHALL remove a transitive pack's lock record and unchanged managed files only after it is no longer reachable from any requested root.

#### Scenario: Remove an unshared composite dependency

- **WHEN** a requested composite pack is removed and one of its dependencies is not reachable from another requested root
- **THEN** LunaPack removes that dependency's lock record and unchanged managed files with the composite pack

#### Scenario: Retain a shared composite dependency

- **WHEN** a requested composite pack is removed and one of its dependencies remains reachable from another requested root
- **THEN** LunaPack retains that dependency's lock record and managed-file ownership

### Requirement: Record exact OCI release provenance

Each resolved OCI pack SHALL record configured source name/type, normalized
registry URL/path, exact repository, manifest-derived version, resolved OCI
manifest digest, and content digest in normal lock state. Root and
transitive packs SHALL retain existing graph and ownership evidence.
Credentials and local ignore preferences SHALL never enter the lock file.

#### Scenario: Lock a private OCI release

- **WHEN** `dotnet-project` version `1.4.0` is installed from source `company`
- **THEN** its lock record contains source identity, repository, version, and
  verified manifest/content digests without authentication data

### Requirement: Materialize locked OCI content by digest

When an operation needs a previously locked release, Luna SHALL retrieve that
manifest by its recorded digest, validate content digests and pack identity,
and retain the locked source. A missing or altered locked artifact SHALL fail
clearly rather than silently following a moved tag or another source.

#### Scenario: Retrieve a release after its tag moves

- **WHEN** a version tag changed but its recorded manifest digest remains available
- **THEN** retrieval of the locked release uses the recorded digest, while online
  checks separately report the tag's immutability violation

#### Scenario: Reject missing locked content

- **WHEN** a registry no longer serves the required locked digest
- **THEN** Luna reports unavailable locked content without switching sources or
  changing installed state

### Requirement: Evolve lock state additively and atomically

Existing local/Git locks SHALL remain readable. OCI fields SHALL be required
only for OCI records and written through existing atomic lifecycle transactions.
Failed retrieval or state persistence SHALL preserve previous lock records and
managed-file ownership. No OCI cache SHALL be introduced through lock data.

#### Scenario: Add OCI to a mixed-source project

- **WHEN** an existing project installs its first OCI pack
- **THEN** its local/Git provenance is preserved and the new OCI record is
  persisted with all corresponding file ownership in one transaction
