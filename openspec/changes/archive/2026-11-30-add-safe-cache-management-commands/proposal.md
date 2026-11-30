# Proposal

## Why

Users must currently find and remove stale LunaPack cache entries and abandoned
temporary workspaces manually. Manual cleanup gives them no consistent size or
age view, cannot reliably distinguish active work, and can expose project or
external data if they choose the wrong path.

## What Changes

- Add `luna cache info` to report the documented user, project, and temporary
  cache locations, including entry count, size, age, and active/eligible state.
- Add `luna cache clean` to remove every inactive Luna-owned cache entry after
  an explicit confirmation.
- Add `luna cache prune --days N` to remove only inactive entries at least `N`
  days old after the same explicit confirmation.
- Define an operation-lease boundary for cache and temporary-workspace producers
  so cleanup skips active entries and can safely reclaim work left by terminated
  processes.
- Restrict enumeration and deletion to documented Luna-owned roots and known
  entry shapes. Reject escaping paths, filesystem aliases, and arbitrary
  caller-supplied roots before any deletion.
- Continue after individual inspection or removal failures, report every
  affected entry, and return non-zero when any required work fails.
- Keep cache maintenance available without resolving normal CLI preferences or
  project state, so it remains usable when that state is unreadable.

## Capabilities

### New Capabilities

- `cli-cache-management`: inspect, confirm, and safely remove inactive Luna-owned
  cache entries and abandoned temporary workspaces.

### Modified Capabilities

No existing capability requirements change. Existing Git, OCI, and Luna Link
cache location and reuse contracts remain intact; the new capability adds their
safe maintenance behavior.

## Impact

- CLI command registration, text output, confirmation handling, preference
  bypass, and non-interactive exit behavior.
- A cache-location catalog, bounded inventory model, age calculation, path
  containment checks, operation leases, and per-entry cleanup error
  aggregation in the CLI application layer.
- Lease participation in user-profile and legacy project Git metadata writes
  and reads, Git link cache
  access, and Luna-owned Git, link, operation, and OCI temporary-workspace
  producers.
- Unit and CLI integration tests for platform roots, active-entry protection,
  age boundaries, confirmation, path safety, and partial failures.
- Product intent remains tracked by issue #87 and this change; the
  user-visible behavior is not product documentation until implemented.
- Developer documentation for cache commands, cache and temporary locations,
  command navigation, and non-interactive confirmation.
- Internal runtime documentation plus a new accepted ADR for cache ownership,
  leases, and destructive cleanup policy.
- The Luna CLI `Unreleased` changelog. No persisted schema, dependency, network,
  credential, or external package contract changes.
