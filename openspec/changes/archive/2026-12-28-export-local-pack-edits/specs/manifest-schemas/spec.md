# Manifest Schemas Delta

## ADDED Requirements

### Requirement: Record optional local patch export evidence in the version-1 lock

A resolved local pack MAY record `localManifestSha256` as the digest of the
original `pack.yml` bytes, using 64 hexadecimal characters. A managed file MAY
record `localCopySourcePath` as the pack-relative source selected for a
pack-local verbatim copy. The fields SHALL be optional for lock compatibility.

#### Scenario: Load a lock without local export evidence

- **WHEN** an existing version-1 lock omits these fields
- **THEN** the lock remains valid without backfilling the evidence
