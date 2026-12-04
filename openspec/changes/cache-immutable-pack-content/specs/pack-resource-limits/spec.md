# Spec Delta

## ADDED Requirements

### Requirement: Bound immutable content-cache processing

LunaPack SHALL apply configured finite limits to cache entry metadata, file
inventory, per-file verification, restoration bytes, and materialized content.
Existing provider resource limits SHALL continue to apply before an entry is
published. Cached bytes SHALL count toward lifecycle materialization limits and
SHALL NOT permit larger content merely because no network transfer occurs.

#### Scenario: Reject excessive cached restoration

- **WHEN** a cache entry's inventory or total restored bytes exceeds the
  effective resource limit
- **THEN** Luna rejects the cache hit without applying pack content and does
  not let the cache state bypass the limit

#### Scenario: Bound corrupt metadata parsing

- **WHEN** cache metadata or its file inventory exceeds the configured metadata
  limit
- **THEN** Luna stops processing with a resource-limit failure before allocating
  unbounded memory or traversing unbounded entries
