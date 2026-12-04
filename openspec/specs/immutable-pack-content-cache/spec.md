# immutable-pack-content-cache Specification

## Purpose

Define the security, freshness, identity, verification, and cleanup contract for
reusing immutable Git and OCI pack content across LunaPack operations.

## Requirements

### Requirement: Cache materialized pack content at immutable identity

LunaPack SHALL persist complete validated pack material in a user-global cache.
A reusable cache entry SHALL identify the provider, normalized source, selected
pack root, immutable revision, and cache format.

#### Scenario: Share matching immutable content

- **WHEN** two aliases identify the same normalized source and immutable release
  and request the same pack root
- **THEN** Luna may restore one shared content cache entry

### Requirement: Keep reusable cache identity credential-free

Credentials, mutable Git refs, OCI tags, and user aliases SHALL NOT be part of
reusable cache identity. Git identity SHALL contain the full resolved commit and
normalized repository-relative source path. OCI identity SHALL contain the
resolved manifest digest and normalized registry repository.

#### Scenario: Share a Git commit across equivalent transports

- **WHEN** two configured aliases resolve the same normalized Git source and
  full commit and request the same pack root
- **THEN** Luna may share the entry without storing URL credentials or transport
  aliases in cache identity

#### Scenario: Isolate OCI digests

- **WHEN** one OCI tag moves from digest A to digest B
- **THEN** Luna treats A and B as distinct cache entries and cannot restore A for
  the tag after B resolves

### Requirement: Resolve mutable sources before cache lookup

For a branch, tag, or other mutable source selector, LunaPack SHALL complete
successful remote resolution before using cached materialized content. A
resolution, authentication, permission, timeout, or network failure SHALL NOT
automatically use content from an older resolution. The cache SHALL NOT weaken
the provider's current freshness behavior.

#### Scenario: Preserve an online branch check

- **WHEN** a Git source ref points to a branch and a matching commit entry exists
- **THEN** Luna resolves the branch remotely and only uses that entry when the
  resolved commit still matches

#### Scenario: Fail rather than restore stale OCI content

- **WHEN** an OCI tag cannot be resolved because the registry is unavailable
  and older digest content exists in cache
- **THEN** Luna returns the existing availability failure instead of silently
  restoring the older digest

### Requirement: Verify complete entries before restoration

Every published cache entry SHALL contain versioned metadata and a manifest of
relative file paths, byte sizes, and cryptographic hashes. A reader SHALL reject
unsupported versions, identity mismatch, missing or extra owned files, hash or
size mismatch, unsafe paths, links, reparse points, escaping targets, and
malformed metadata. No partial entry SHALL become available as a hit.

#### Scenario: Reject a modified cached file

- **WHEN** a regular file in a completed entry no longer has its recorded hash
- **THEN** Luna treats the entry as invalid and does not apply that content to
  the project

#### Scenario: Reject a cache link

- **WHEN** a cache entry contains a symbolic link or reparse point
- **THEN** Luna refuses the entry before following it or restoring its target

### Requirement: Publish cache entries atomically

A cache miss SHALL download or materialize content into a private temporary
workspace, complete provider and lifecycle validation, and atomically promote
the complete entry. Cancellation, failure, or process termination SHALL leave
only recognizable temporary work or an older valid immutable entry. Cache
writers SHALL coordinate with operation leases and SHALL NOT overwrite or
partially expose an active reader.

#### Scenario: Cancel a cache miss

- **WHEN** materialization is cancelled before promotion completes
- **THEN** no partial content becomes a cache hit and project state remains
  unchanged

#### Scenario: Rebuild a corrupt entry

- **WHEN** an exact cache entry fails verification during an operation
- **THEN** Luna may rebuild it through the normal miss path without treating the
  corrupt bytes as authoritative

### Requirement: Restore cache through isolated staging

LunaPack SHALL copy or reconstruct a verified cache entry into a private
operation workspace before lifecycle code consumes it. Existing manifest,
dependency, resource-limit, content-screening, parameter, policy, script, and
provenance checks SHALL continue to run. Cached content SHALL NOT bypass source
or lifecycle validation and SHALL NOT be writable through a reference to the
persistent cache directory.

#### Scenario: Protect the cache from lifecycle mutation

- **WHEN** lifecycle preparation changes a materialized temporary file
- **THEN** the persistent cache entry remains unchanged for later operations

#### Scenario: Reapply normal pack validation

- **WHEN** a cache hit restores a pack
- **THEN** Luna validates the pack and its operation context before mutating
  managed project files
