---
status: accepted
date: 2026-12-05
decision-makers:
  - Lunaris Engineering
---

# ADR-0118: Avoid Waiting for Generated Cache Leases

## Context and Problem Statement

[ADR-0110](0110-coordinate-safe-lunapack-cache-cleanup.md) maps cache paths to
a bounded set of exclusive file leases. A pack-content replacement can hold
its entry and stage leases while selecting a quarantine path. An operation
can also allocate a second temporary workspace while the first is still in
use. A generated path can map to a bucket already held by the operation or
another producer waiting for one of its leases.

## Decision Drivers

- Keep generated paths and active cleanup protection compatible.
- Avoid waiting while acquiring a lease for a path whose name is flexible.
- Keep the number of coordination files bounded.

## Considered Options

- Use one exclusive lease per generated path.
- Keep the bucket protocol and choose a different generated path when busy.

## Decision Outcome

Chosen option: "Keep the bucket protocol and choose a different generated path
when busy," because generated names are interchangeable before creation.

For temporary workspaces, stages, and quarantine entries, try to acquire the
candidate's bucket once. Choose another name if the bucket is held or the path
already exists. After a bounded number of attempts, report an allocation error.
Only create or move content after acquiring the lease, and hold it through the
required cleanup. Fixed cache identities still wait on their bucket. Cache
formats, bucket mapping, and inventory and cleanup rules stay the same.

### Consequences

- Good, because a generated entry cannot wait on a bucket the operation already
  holds.
- Good, because cache cleanup recognizes the same entries and leases.
- Bad, because sustained contention can make a new allocation fail.

### Confirmation

Pack-content replacement tests force contention in the stage and quarantine
allocations and verify that the replacement can still be restored.

## Pros and Cons of the Options

### Use one exclusive lease per generated path

- Good, because unrelated paths never contend for the same lease.
- Bad, because per-path coordination files need their own safe cleanup protocol.

### Keep the bucket protocol and choose a different generated path when busy

- Good, because producer and cleanup coordination stays compatible.
- Bad, because selecting an available bucket can take more than one attempt.
