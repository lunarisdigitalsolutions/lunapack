# Spec Delta

## MODIFIED Requirements

### Requirement: Query current state without a persistent OCI cache

LunaPack SHALL continue to resolve OCI tags and query current registry state for
online commands. Downloaded blobs, manifests, and extracted directories MAY be
represented in the user-global immutable pack-content cache only after their
descriptor identities and sizes have been verified and the extracted pack has
passed existing validation. Temporary publish and retrieval workspaces SHALL be
cleaned on success, failure, and cancellation. A cache hit SHALL be selected only
after online resolution to an exact manifest digest and SHALL NOT prevent a
newly published or moved tag from being observed.

#### Scenario: Observe a newly published version

- **WHEN** a release is published between two online discovery or update checks
- **THEN** the second check queries current registry state and resolves current
  descriptors rather than reusing stale catalog or tag metadata

#### Scenario: Reuse an immutable OCI digest

- **WHEN** a tag resolves to the same manifest digest whose verified content is
  present in the pack-content cache
- **THEN** Luna may restore the selected pack from that digest entry without
  downloading the content layer again

#### Scenario: Clean up cancelled retrieval

- **WHEN** a pull is cancelled during download, validation, extraction, or cache
  publication
- **THEN** Luna cleans temporary resources, leaves no partial cache hit, and
  preserves project state

### Requirement: Verify content before trusting extraction

Luna SHALL validate OCI descriptor sizes and digests for metadata and ZIP
content before trusting them. Missing content, corrupt ZIPs, invalid manifests,
and digest mismatches SHALL produce actionable source-specific failures and
SHALL NOT mutate managed files, configuration, lock state, or persistent cache
state. A persistent cache hit SHALL additionally verify the recorded manifest,
layer descriptor, file inventory, and immutable digest identity before content
is restored through isolated staging.

#### Scenario: Reject a substituted blob

- **WHEN** the registry returns ZIP bytes whose digest differs from the
  descriptor
- **THEN** Luna rejects the blob before extraction and does not publish a cache
  entry

#### Scenario: Reject a substituted cached entry

- **WHEN** material under an OCI digest cache entry no longer matches its
  integrity manifest
- **THEN** Luna rejects that entry and does not restore or apply the altered
  content

## ADDED Requirements

### Requirement: Keep OCI cache identity digest-addressed

OCI pack-content cache identity SHALL use normalized registry/repository
identity, resolved manifest digest, selected pack root, and cache format
version. A repository tag MAY select the initial digest but SHALL NOT be a
substitute for that digest in a reusable entry. Credentials and configured
source aliases SHALL NOT appear in persisted cache identity or diagnostics.

#### Scenario: Share digest content across aliases

- **WHEN** two OCI source aliases resolve to the same normalized repository and
  manifest digest and request the same pack root
- **THEN** Luna may restore one verified cache entry without persisting either
  alias or registry credentials in its identity
