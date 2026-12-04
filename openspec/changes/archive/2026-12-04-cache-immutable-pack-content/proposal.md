# Proposal

## Why

Git and OCI pack lifecycle commands still materialize selected pack content from
remote sources even when the selected immutable revision has already been
verified and used. This leaves install, update, and uninstall dependent on
fresh workspaces, repeated object downloads or registry pulls, and provider
setup overhead. Current CLI sanity timings mix provider behavior and do not
exercise OCI publication or OCI lifecycle operations through a local registry.

A persistent cache keyed by immutable content identity can remove that repeated
work. CI must separately measure Git and OCI so a regression in one provider is
visible without being hidden by the other.

## What Changes

- Add a user-global persistent cache for fully materialized, validated Git and
  OCI pack content.
- Key Git entries by normalized source identity, resolved commit, selected pack
  path, and cache format version; retain OCI entries by resolved manifest digest,
  repository identity, selected pack path, and cache format version.
- Require successful online ref/tag resolution before cache lookup so branch
  and tag updates remain observable. Do not automatically fall back to stale
  metadata after resolution failure.
- Verify cache integrity, restore through private staging directories, and
  reapply existing pack validation and security policies before managed files
  change.
- Make Git, OCI, cache inventory, and cache cleanup recognize and safely manage
  the new cache entries. Partial or corrupt entries SHALL be replaced or
  ignored, never trusted.
- Extend CLI sanity into provider-isolated phases. The Git phase adds and tests
  only Git sources, removes them, and records Git timings. The OCI phase starts a
  local OCI Distribution-compatible registry over process-trusted HTTPS,
  publishes the existing sanity pack, adds only the OCI source, and repeats
  catalog and lifecycle checks with OCI-labeled timings.
- Record provider and cache-hit state in the GitHub step summary and apply
  provider-specific performance budgets.

## Capabilities

### New Capabilities

- `immutable-pack-content-cache`: Persist and safely restore validated Git and
  OCI pack content after immutable source resolution.
- `provider-isolated-cli-sanity`: Exercise Git and locally published OCI sources
  independently and enforce per-provider performance budgets.

### Modified Capabilities

- `git-pack-sources`: Reuse cached Git pack content at an immutable commit while
  retaining online ref resolution and source security checks.
- `oci-pack-sources`: Replace the temporary-only OCI storage requirement with a
  verified persistent digest-addressed content cache while preserving fresh
  registry resolution.
- `cli-cache-management`: Inventory, lease, clean, and safely reclaim immutable
  Git and OCI pack-content entries.
- `pack-resource-limits`: Bound cache inventory verification and restoration as
  source material, without allowing cached content to bypass existing limits.

## Impact

The change affects Git and OCI materialization, shared cache layout and cleanup,
source identity normalization, OCI archive publication and retrieval, CLI
sanity infrastructure, workflow setup, timing reports, cache documentation, and
architecture decisions. Public documentation must explain cache ownership,
freshness, offline behavior, and cleanup. Internal documentation must define
cache invariants, integrity checking, CI registry trust, and performance
budgets.
