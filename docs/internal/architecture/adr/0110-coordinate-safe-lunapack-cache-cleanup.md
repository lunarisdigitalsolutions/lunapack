---
status: superseded by ADR-0111
date: 2026-11-30
decision-makers:
  - Lunaris Engineering
---

# ADR-0110: Coordinate Safe LunaPack Cache Cleanup

## Context and Problem Statement

LunaPack stores reconstructible Git metadata, link content, and operation
workspaces in several platform, project, and temporary locations. Each producer
already removes normal temporary workspaces, but process termination and cleanup
failures can leave stale content. A maintenance command needs a trustworthy
ownership and liveness boundary so it can inspect and remove that content
without deleting active work or crossing into unrelated paths.

## Decision Drivers

- Delete only entries from one documented LunaPack cache-location catalog.
- Never remove active cache access or a temporary workspace used by a live
  LunaPack operation.
- Recover ownership after an abrupt process exit without trusting stale PID or
  marker-file state.
- Keep coordination metadata bounded when temporary operation identifiers
  churn.
- Preserve existing cache formats and make deleted data reconstructible.

## Considered Options

- Delete known cache roots recursively.
- Mark active work with PID-bearing files.
- Coordinate producers and cleanup with bounded cross-process file leases.

## Decision Outcome

Chosen option: "Coordinate producers and cleanup with bounded cross-process
file leases," because exclusive operating-system file ownership is released
when a process exits while retaining a narrow per-entry cleanup boundary.

Every cache producer and cache inventory uses one location catalog. Persistent
project metadata, persistent Git link content, and LunaPack's Git discovery,
operation, link, and OCI temporary roots each contribute only documented entry
shapes. A cleanup path cannot equal the location root and must pass root
membership and alias validation before recursive inspection or deletion.

Each recognized entry maps by a canonical relative-path hash to one of 4,096
lease buckets. Bucket files live under a sibling `.lunapack-leases` directory
partitioned by cache kind and canonical root identity; they are not cache
entries and cleanup never removes them. A producer holds its bucket with
exclusive share semantics from the first cache access or workspace creation
through final cleanup. Inventory probes existing buckets without creating
them. Destructive cleanup acquires the bucket again immediately before final
path validation and deletion.

The lease integration and any command that deletes cache content ship in the
same Luna CLI version. Existing generated entries remain compatible because
they need no persisted lease field or format migration.

### Consequences

- Good, because the operating system releases a held lease after process
  termination, crash, or normal disposal.
- Good, because cleanup skips a live producer and retries stale generated
  entries without consulting untrusted marker contents.
- Good, because only a bounded number of zero-content lease buckets can
  accumulate for each catalogued root.
- Good, because persistent cache and temporary-workspace ownership use one
  protocol and one path catalog.
- Bad, because hash collisions can serialize unrelated entries until the
  earlier operation releases its bucket.
- Bad, because a small coordination directory remains after the corresponding
  cache root is empty; it contains no user or source content.
- Bad, because the protocol coordinates cooperating LunaPack processes, not a
  hostile same-principal process that races filesystem paths outside the lease
  boundary.

### Confirmation

Unit tests exercise stable bucket selection, exclusive active state, disposal,
and reuse after release. Cache producer tests verify that temporary workspaces
remain leased until cleanup completes. Path-security tests verify root
membership and reject link, junction, reparse-point, and traversal candidates.
CLI tests verify active skips, confirmation, continued cleanup after one
failure, and non-zero aggregate failure status.

## Pros and Cons of the Options

### Delete known cache roots recursively

- Good, because implementation and user explanation are simple.
- Bad, because deleting a root cannot preserve active entries or unknown future
  content.
- Bad, because unrelated files below a broadly selected root could be removed.

### Mark active work with PID-bearing files

- Good, because a marker can be inspected without file sharing.
- Bad, because PID reuse, permission differences, and stale files make liveness
  ambiguous.
- Bad, because a process can terminate between marker checks and deletion.

### Coordinate with bounded cross-process file leases

- Good, because the operating system is authoritative for live file ownership.
- Good, because a process crash releases the lease automatically.
- Good, because fixed hash buckets bound coordination-file growth.
- Bad, because cleanup and producers must use the same protocol before deletion
  becomes available.

## More Information

This decision implements the cache safety boundary requested by
[issue #87](https://github.com/lunarisdigitalsolutions/lunapack/issues/87).
The planned behavior and acceptance scenarios are in the
`add-safe-cache-management-commands` OpenSpec change.
