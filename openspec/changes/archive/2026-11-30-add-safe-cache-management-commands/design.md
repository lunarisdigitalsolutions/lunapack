# Design

## Context

Luna currently has three cache lifetimes:

- Project Git catalog metadata is written below the canonical user profile's
  `.lunapack/cache/git-sources` hierarchy, with a hash namespace for each
  project.
- Git link content is stored under the platform-specific
  `LinkSourceCacheRoot`.
- Git discovery, pack/external-source operations, link snapshots, and OCI
  retrieval create per-invocation directories below `lunapack` under the
  system temporary path.

Those paths are assembled in several producers. Temporary cleanup is
best-effort and several producers silently tolerate a failed recursive delete,
which can leave generated workspaces. Persistent caches and temporary roots
have no shared active-operation signal. `CliApplication` also resolves normal
preferences before most commands, so cache maintenance must be registered with
the same exception used for state-independent commands.

The proposed observable behavior is defined in
`specs/cli-cache-management/spec.md`; this document defines the shared safety
and integration boundary needed to implement it.

## Goals / Non-Goals

**Goals:**

- Give inventory, selection, confirmation, and cleanup one shared model.
- Make current cache and temporary-workspace producers participate in the
  same cross-process active-entry protocol.
- Restrict every filesystem traversal and deletion to one central catalog of
  Luna-owned roots and known entry shapes.
- Preserve usable diagnostics when one location or entry fails.
- Keep all cache management offline and independent of configuration parsing.

**Non-Goals:**

- Evict generic package-manager, Git, NuGet, operating-system, or browser
  caches.
- Add cache configuration, custom roots, plugins, or arbitrary path input.
- Rewrite source identity, lock, manifest, or credential formats.
- Add a remote cache service or synchronize inventory between machines.
- Guarantee safety from a separate process that already holds the same user
  account and deliberately races filesystem names outside the cooperative Luna
  lease protocol.

## Decisions

### Centralize the managed location catalog

Add a `CacheLocationCatalog` that produces descriptors for these locations:

| ID                           | Root                                                   | Recognized entry                                                     |
| ---------------------------- | ------------------------------------------------------ | -------------------------------------------------------------------- |
| Git link content             | `LinkSourceCacheRoot.Resolve(...)`                     | A source fingerprint directory followed by a Git object-ID directory |
| Project Git metadata         | `<profile>/.lunapack/cache/git-sources/<project-hash>` | A lowercase SHA-256-named `.json` file or Luna temporary JSON write  |
| Legacy project Git metadata  | `<workspace>/.lunapack/git-sources`                    | A recognized legacy entry eligible for migration or cleanup          |
| Git discovery                | `<temp>/lunapack/git-sources/temporary`                | A 32-digit Luna operation GUID directory                             |
| Pack and external operations | `<temp>/lunapack/operations`                           | A 32-digit Luna operation GUID directory                             |
| Link operations              | `<temp>/lunapack/links`                                | A 32-digit Luna operation GUID directory                             |
| OCI operations               | `<temp>/lunapack/oci`                                  | A 32-digit Luna operation GUID directory                             |

Each descriptor owns its root, recognized child shapes, entry kind, and path
classification. `LinkSourceCacheRoot` remains authoritative for the
platform-specific user cache. `GitSourceCache` exposes its project cache
directory rule, and temporary path creation moves behind one shared
`LunapackTemporaryPaths` helper. The cache command must not reconstruct these
paths independently.

The catalog accepts the effective workspace from
`WorkspaceDirectoryResolver` but does not load `lunapack.yml`, lock state,
preferences, or credentials. Missing roots remain descriptors with empty
inventory.

An alternative was to scan the entire `lunapack` cache or temporary hierarchy.
That would couple cleanup to unknown future children and could delete unrelated
files. An allow-list of documented descriptors and entry shapes is deliberately
narrower and makes the ownership boundary reviewable.

### Represent inventory and cleanup as value results

Add immutable application-layer records for a cache location, cache entry,
inventory result, cleanup selection, and aggregated outcome. Each location
inventory carries:

- resolved display path;
- recognized entry count and combined size;
- per-entry path, kind, byte count, newest owned UTC timestamp, calculated age,
  and active/eligible status;
- unmanaged-child count;
- independent location or entry diagnostics.

Inventory streams immediate children and recursively measures only a recognized
entry. It sums regular-file lengths and the newest regular-file/directory
last-write timestamp. It never reads file content, follows a link, or updates
access times. A future timestamp is clamped to the invocation time through
age calculation.

Enumeration uses compiled finite file and entry ceilings shared from the CLI's
bounded-input policy. Reaching a ceiling is an inspection failure for that
entry or location, not permission to delete an unmeasured tree. Aggregate
results retain later locations even after one failure.

`TimeProvider` supplies one UTC timestamp for the complete command invocation,
so age boundaries are deterministic in tests and do not drift while inventory
runs. A user-scoped project cache file and a multi-file commit directory use the
same age rule despite their different storage shapes.

Using directory creation time was rejected because it does not represent later
content and is reset by moves. Tracking a separate last-access database was
rejected because it would introduce authoritative cleanup state and could
itself become stale.

### Coordinate active entries with stable cross-process lease buckets

Introduce a `CacheEntryLease` abstraction. Each cache location lazily owns a
hidden coordination directory outside recognized entries. A candidate's
canonical relative path is hashed and mapped to one of 4,096 stable lease
buckets. Producers and cleanup open the same zero-byte bucket file with
exclusive share semantics and hold it for the lease duration:

- A project Git metadata or Git link operation holds its entry bucket from the
  first cache access through the final related read or write.
- Every temporary-workspace producer holds its workspace bucket from creation
  until the workspace's cleanup/disposal path.
- `luna cache info` probes an existing bucket without creating the bucket or
  waiting; a held bucket marks the entry active.
- Destructive cleanup reacquires the entry bucket immediately before its final
  path validation and recursive deletion. If the bucket is held, the entry is
  active and is skipped. If it was reacquired, no cooperating Luna producer
  can use that entry until deletion completes.

The operating system releases file sharing on process exit, so a terminated
producer leaves no live lease even when its workspace or coordination file
remains. An existing coordination directory contains at most 4,096 tiny files;
inventory excludes and cleanup never removes it. Never unlinking live lease
files avoids the classic delete-then-recreate race where two processes hold
different inodes for the same logical entry.

A PID marker was rejected because PID reuse and abrupt termination make liveness
ambiguous. One lock for an entire cache root was rejected because a long
operation would unnecessarily block unrelated cache entries. One file per
entry was rejected because GUID-based temporary entries would create
unbounded coordination-file residue. Hash buckets bound that residue at the
cost of occasional serialization of unrelated entries, which remains safe.

### Reuse leases across every producer

Wire lease participation through the existing cache and workspace owners
instead of duplicating lock code in command handlers:

- `GitSourceCache` consumers acquire the project metadata entry lease for the
  complete discovery operation, not only the file read or atomic write.
- `GitLinkSourceProvider` acquires the source-identity/commit lease before
  loading metadata and holds it while cached bytes are read or new metadata
  and blobs are persisted.
- Git discovery, Git pack materialization, external-source materialization,
  Git link repositories, link snapshots, and OCI operations create their
  temporary directory through a shared temporary-workspace owner. That owner
  acquires the lease after safe creation and returns it with the workspace.
- Disposal releases the lease only after the producer's existing cleanup
  attempt. Handled cleanup failures remain observable to the cache command as
  stale entries on a later invocation.

The materialization boundary remains responsible for operation-content
security. The lease abstraction only coordinates exclusion and does not parse
repository, cache, or manifest content.

### Validate containment before reading or deleting

Add a `CachePathGuard` used by both inventory and cleanup. Every operation:

1. Requires an absolute documented root.
2. Canonically resolves the candidate with the filesystem abstraction.
3. Proves that the candidate is below, but not equal to, its root.
4. Walks existing segments from the root and rejects any reparse point,
   symbolic link, junction, or ambiguous path.
5. Matches the exact entry shape provided by the location descriptor.
6. Repeats the validation after acquiring the entry lease and before recursive
   access.

Unknown immediate children are never classified as cache entries. Known-shape
aliases and traversal attempts are failed diagnostics, not cleanup targets.
The command has no option for a root or path, and it never deletes a location
root.

For temporary content, deletion reuses
`OperationSnapshotSecurity.PrepareForDelete` where Unix read-only trees are
possible and normalizes Windows file attributes before recursive deletion.
Deletion never follows links. A validation, access, or removal exception is
captured as a typed entry failure; cleanup continues with independent entries.

Deleting the entire user cache root or every child was rejected because it
would remove unrelated or future-version content and cannot preserve active
entries. Relying only on `FullPath` containment was rejected because a
junction or symlink can resolve outside a lexical prefix.

### Keep command handling read-only until confirmation

Register a `cache` command container with `info`, `clean`, and `prune`
subcommands. `prune` uses a required, non-negative `--days` integer; both
destructive subcommands support `--yes`.

The handler resolves roots, inventories once with a single invocation
timestamp, and computes selections before any mutation. It renders a
per-location preview with the selected paths, totals, active skips, and
unmanaged children. For interactive use, `CliConsole` asks a default-No
confirmation only when at least one entry is selected. For non-interactive use,
the handler returns the standard failure code unless `--yes` was supplied.
Declining the prompt or having no candidates returns success without deletion.

Cleanup runs sequentially for deterministic diagnostics. For each candidate it
acquires the lease, revalidates, and deletes. It records successful removals,
active races, and errors separately. Any inspection or deletion error makes
the command exit non-zero after all independent work finishes.

`cache` bypasses `ApplyPreferencesAsync` alongside `config` and `doctor`.
The handler never constructs project-state, preference, credential, Git, OCI,
or network services. All path diagnostics pass through `CliConsole` so
untrusted terminal control characters follow existing escaping rules.

JSON output and cache retention policies are not added. `info` is the
read-only preview and the selected entry behavior is intentionally simple
enough to review in text.

### Record accepted safety policy in maintainers' documentation

ADR-0110 records the lease and catalog policy. ADR-0111 supersedes its storage
location portion and records the user-profile migration policy:

- Luna only manages catalogued cache entries;
- producer/cleanup exclusion uses bounded cross-process leases;
- deletion never follows aliases or removes roots;
- partial cleanup failures are visible and non-zero;
- all generated cache remains reconstructible.

Developer command and environment pages will document command syntax, resolved
platform locations, age semantics, confirmation, `--yes`, active skips, and
partial failures. Internal runtime guidance will describe the lease and
ownership boundary without publishing it as a public API.

An implementation-only helper comment was considered, but this is a durable
destructive trust boundary and therefore requires an ADR under the repository
convention.

## Risks / Trade-offs

- **A fixed lease bucket can serialize unrelated entries.** 4,096 buckets make
  collisions uncommon; serialization is safe and bounded, and cleanup skips a
  busy bucket without blocking.
- **A same-user adversary can race filesystem aliases outside the cooperative
  protocol.** Final path validation, lease exclusion, and alias rejection
  contain accidental and normal concurrent mutation; Luna cannot safely manage
  paths controlled by a hostile same-principal actor without a platform
  sandbox.
- **Large or hostile cache entries can slow inventory.** Inventory is
  streaming, never reads payload bytes, and applies compiled finite entry/file
  ceilings before recursive cleanup is permitted.
- **Persistent or temporary content may be partially deleted after an I/O
  failure.** Every failure is reported and returns non-zero; cache and
  temporary entries are generated, so later operations can rebuild valid
  content or a subsequent cleanup can retry.
- **Temporary workspaces can remain while a producer is active.** They are
  intentionally reported as active and skipped; availability takes precedence
  over reclaiming potentially live work.
- **Coordination files remain after the cache entry is gone.** Their count is
  bounded by 4,096 per managed location, they contain no user content, and
  retaining stable files prevents lock-identity races.
- **Deleting reconstructible entries can increase the next operation's network
  or compute cost.** The command requires deliberate confirmation or `--yes`
  and never deletes cache automatically.

## Migration Plan

No persisted schema or package migration is required. Deploy the lease
integration and cache command in the same CLI version so every newly active
producer participates before users can invoke cleanup. Pre-existing persistent
cache entries and abandoned temporary directories remain valid inventory
targets and are recognized by the same shape rules.

Rollback removes the command wiring and producer lease integration. Existing
coordination directories are inert generated metadata and can remain ignored;
authoritative project/user state is unchanged. The new ADR and user
documentation remain accepted only while the CLI behavior is shipped.
