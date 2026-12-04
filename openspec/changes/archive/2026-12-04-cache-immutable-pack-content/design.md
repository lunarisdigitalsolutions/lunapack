# Design

## Context

Git catalog metadata is already cached by resolved commit, but selected packs
are still materialized in new sparse workspaces. OCI artifacts are currently
verified and extracted into temporary workspaces. The user-global source cache
already provides a precedent for immutable source material, and the cache
command owns cleanup coordination through operation leases.

Current sanity execution uses one Git source and labels commands only by cache
or network tier. It cannot show whether Git or OCI caused a regression. OCI
sources require HTTPS, and CI must therefore host Distribution-compatible
storage behind a locally trusted certificate rather than weakening production
transport policy.

## Goals / Non-Goals

**Goals:**

- Avoid repeated remote Git object and OCI blob transfer for an unchanged,
  immutable release.
- Share safe cache entries across workspaces through the user cache namespace.
- Keep branch/tag freshness by resolving remotely before trusting cached content.
- Preserve current validation, path confinement, script controls, and lock
  provenance.
- Make Git and OCI sanity timings independently attributable and comparable.

**Non-Goals:**

- Serve catalog or pack content without successful source resolution.
- Cache mutable trust decisions, credentials, authentication responses, or
  repository transport verification results.
- Replace signatures or source validation with cache presence.
- Make external registry services or container tools required by normal CLI
  consumers.

## Decisions

### Store generated material below a shared user cache root

Add a pack-content cache below the existing user cache location, separate from
Git catalog metadata and temporary workspaces. A cache entry is an immutable,
content-addressed directory containing materialized pack content plus metadata
and an integrity manifest. Project files and lock state remain authoritative and
are never stored as cache entries.

Git identity includes the normalized repository, canonical source path, selected
pack root, resolved full commit SHA, and cache format version. Equivalent URL
transports SHALL share an entry; credentials SHALL NOT be part of identity. OCI
identity includes the normalized registry/repository, resolved manifest digest,
selected pack root, and cache format version. A tag is used only during
resolution and SHALL NOT identify a cache entry.

This shares entries across source aliases and projects while preserving
provider, commit/digest, and pack-path boundaries.

### Resolve first, cache second

Every online command resolves the configured Git ref or OCI tag before lookup.
An exact immutable result selects a cache entry. A network, authentication,
permission, or resolution failure fails under existing semantics; Luna SHALL NOT
silently use an older cache entry. Explicit offline operation is future work and
requires a separate proposal.

The same source can change branches or tags without reusing stale material. A
source pinned directly to an exact Git commit or OCI digest can avoid mutable
resolution where the existing provider permits it, but still must perform any
required provider availability and trust checks.

### Treat cache entries as generated and untrusted until verified

A complete entry records the provider, identity, immutable source value,
manifest/content descriptors as applicable, relative paths, byte lengths, and
cryptographic hashes. Git entries SHALL also record the resolved commit and
pack-manifest identity. OCI entries SHALL record the manifest, metadata, and
content-layer digests returned by the registry and SHALL verify those against
the complete entry.

Writers build entries in private temporary directories and atomically promote
only completed entries. Readers acquire an operation lease, reject unsafe paths,
links/reparse points, unsupported versions, malformed metadata, and integrity
mismatches, and may discard or rebuild an invalid inactive entry. Verification
or restoration SHALL not permit symlinks, traversal, or resource-limit bypass.

### Restore through staging and run normal policies

A cache hit copies or reconstructs content into a private operation workspace;
it does not expose the cache entry directly to lifecycle code. Existing pack
manifest validation, content screening, dependency resolution, policy checks,
parameter checks, script approval, and provenance recording continue to run.
OCI ZIP confinement and digest checks remain authoritative for cache misses;
the resulting materialized cache entry then receives the common integrity
manifest. A cache hit does not bypass OCI artifact identity requirements.

### Use existing cache cleanup governance

Cache inventory and cleanup discover pack-content entries as owned persistent
state. `cache info`, `cache clean`, and `cache prune` report provider, identity
class, size, age, and active state while omitting credentials. Existing lease
rules protect active readers/writers, and cache cleanup remains independent of
project state and network access.

Size or age eviction policy MAY be added after the initial correctness work; the
first version must at least support explicit clean/prune and safe recovery from
corrupt entries.

### Run Git and OCI as separate sanity provider phases

The sanity script SHALL accept registry connection input from the composite
action and use one registry instance for the OCI phase. Each phase has an
isolated workspace and source list:

1. Warm the native CLI once.
2. **Git phase:** initialize, add only the configured Git sanity source, then
   run discover, search, validate, inspect, install, audit, outdated, update,
   uninstall, and audit. Record timings with provider `Git`.
3. Remove or otherwise prove all Git source configuration is absent and close the
   Git phase workspace.
4. **OCI registry phase:** start an OCI Distribution-compatible registry using a
   generated local certificate. Restrict trust to the test process using an
   OS-appropriate certificate trust configuration; never disable TLS validation.
5. Initialize a separate workspace, add an OCI source, publish the existing
   sanity pack through `luna publish`, verify that the configured repository and
   digest were created, then run discover, search, validate, inspect, install,
   audit, outdated, update, uninstall, and audit. Record timings with provider
   `OCI`.
6. Stop and remove the registry fixture even when a phase fails.

Publishing SHALL be measured separately as an OCI setup/network operation. The
first OCI discover is a cache-miss/network measurement; the second catalog
operation is a catalog-cache-hit measurement. Lifecycle commands SHOULD run once
after population to measure restore from immutable content and once against an
empty cache only where runtime remains acceptable and the report can distinguish
`miss` from `hit`.

### Report and gate by provider

Timing records contain at least provider, command, phase/tier, cache state,
elapsed seconds, budget, and pass/fail marker. Git and OCI totals SHALL be
reported independently, with an overall total only as supplemental output.

Initial provider budgets SHALL preserve the existing broad network budget for
cache misses and use the cached budget for hits, with explicit configuration
inputs for Git cache-hit/network and OCI cache-hit/network operations. The
implementation plan SHALL calibrate final defaults from native runner data and
avoid lowering a budget solely from one developer machine. Budget `0` disables
the corresponding gate.

A failure message SHALL identify the provider, command, cache state, measured
time, and applicable budget so CI immediately distinguishes a Git transport,
OCI registry, cache, or process-start regression.

## Risks / Trade-offs

- Shared cached content can become corrupted or tampered with after creation →
  hash all files on access, reject links, confine restoration, and rerun normal
  validation.
- Cache identity normalization can incorrectly merge distinct sources → use
  existing normalized identities plus immutable revisions and add transport
  equivalence and isolation tests.
- Mandatory online resolution preserves freshness but retains a network floor →
  measure that floor separately and do not report `resolve` as a cache-only hit.
- Cross-platform Docker availability may differ → scope the OCI registry fixture
  to runners with Docker by action contract, or implement a clearly specified
  fallback once runner support is verified.
- The generated TLS trust setup differs by OS → keep trust process-scoped and
  include explicit cleanup/revocation tests.
- Cache entries increase disk usage → integrate with `cache clean`/`prune` before
  enabling persistent writes and document ownership.
- Timing two provider lifecycles increases CI duration → isolate phases, retain
  one warm-up, and measure only commands required for provider attribution.

## Migration Plan

No project configuration or lock migration is required. Existing metadata and
source behavior remain valid. The new cache format begins at version 1 and is
independent of catalog-cache files. Older cache formats or corrupt entries are
ignored and may be rebuilt. Older CLI versions continue to materialize remotely
without reading the new entries. If rollback is needed, users can clean the new
cache namespace and all commands retain miss-path behavior.

## Open Questions

- Exact OS-specific commands for process-scoped trust of a generated localhost
  registry certificate need a runner experiment before implementation.
- Final per-RID timing budgets should be calibrated after the provider-separated
  sanity workflow has run on the native matrix; initial values must not be
  inferred from only local Windows results.
