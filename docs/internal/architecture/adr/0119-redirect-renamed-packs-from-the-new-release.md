---
status: accepted
date: 2026-12-24
decision-makers:
  - Lunaris Engineering
---

# ADR-0119: Redirect Renamed Packs from the New Release

## Context and Problem Statement

Project configuration, locks, composite references, remaps, and trust all use
exact pack IDs. Renaming a pack therefore breaks its consumers unless the
earlier folder stays in the catalog forever. OCI adds a constraint: each pack ID
has its own repository, and
[published releases are immutable](0084-use-oci-distribution-artifacts-for-pack-releases.md).

How can a pack change its ID while consumers move to the new ID automatically?

## Decision Drivers

- Authors can delete the earlier folder.
- Consumers keep file ownership, version pins, remaps, and trust.
- A redirect cannot take over a pack from another source or repository.
- Existing OCI digests and lock files stay valid.

## Considered Options

- Declare earlier IDs in the new release.
- Keep a redirect file at the source root.
- Keep a tombstone folder in the catalog.
- Overwrite the earlier OCI release.

## Decision Outcome

Chosen option: "Declare earlier IDs in the new release," because the rename then
travels with the pack through local, Git, and OCI sources.

### Rename rules

`replaces: [old]` in `new@V` redirects only `old@V`, within one source identity.
Later versions do not repeat it. An unversioned request for `old` follows the
rename only if the highest known version of `old` is redirected. Chains are
limited to 16 steps. Cycles and several packs claiming one release are errors.
Draft releases do not redirect consumers.

An update keeps each root on its locked source while that source offers the
request, so an unrelated pack with the new ID cannot take over. If the latest
version of an installed ID is renamed but the installed version is not, the update
fails. A lock that already records a rename stays usable after the renamed version
leaves the catalog. `luna audit` stays offline and does not look for renames.

Project policy is checked before sources are searched for renames. A directly
requested pack cannot move to a release with `directInstallable: false`, but a
dependency can. A prompted update that applies nothing also migrates nothing. Any
applied update migrates every rename it finds, because the graph must be resolved
again and earlier releases may be gone.

Commands that save project state also save the renames they find, in the existing
project transaction. The renamed pack counts as the same pack: a rename at the
same version runs no hooks, and a later version runs only update hooks. User
trust gains the new ID after the project transaction succeeds. The earlier ID
stays trusted because other projects may still use it.

### OCI redirects

Publishing `new:V` adds a separate artifact to the repository of `old`:

- **Tag:** `lunapack-redirect-<version tag>`. It is not a semantic version, so
  earlier CLIs ignore it.
- **Artifact type:** `application/vnd.lunapack.redirect.v1`.
- **Config:** media type `application/vnd.lunapack.redirect.config.v1+json` with
  `formatVersion`, `id`, `replacedBy`, and `version`.
- **Layer:** the empty OCI descriptor. It contains no pack files.

Luna follows a redirect only when `new:V` also lists `old` in `replaces`. The
target is a pack ID in the same configured source, never a URL. Only a missing
tag means that there is no redirect. Any other error stops resolution instead of
selecting the earlier release.

Publication checks every replaced release and write access first, then publishes `new:V`, then the
redirects. A repeated run accepts an existing `new:V` only if its pack content
digest and metadata match, and adds the missing redirects.

The OCI protocol cannot create a tag only if it is absent. Luna checks again
directly before it adds a redirect, but only registry-enforced immutable tags
exclude concurrent publishers.

Before a renamed OCI pack is updated, Luna compares the locked `old:V` with the
registry. A changed release is an integrity violation. A deleted one is accepted,
because the redirect replaces it.

### Consequences

- Good, because consumers migrate without manual edits.
- Good, because earlier OCI releases and their digests do not change.
- Bad, because a rename cannot be combined with a version bump.
- Bad, because OCI authors need push access to both repositories.
- Bad, because earlier CLIs ignore `replaces` and cannot find an ID whose folder
  was deleted from a local or Git catalog.

### Confirmation

Unit tests cover resolution, state migration, trust, rollback, OCI publication,
and malformed redirects. Process tests rename a pack in a real Git source after
deleting its earlier folder.

## Pros and Cons of the Options

### Declare earlier IDs in the new release

- Good, because the declaration is versioned and published with the pack.
- Bad, because OCI needs an additional artifact in the earlier repository.

### Keep a redirect file at the source root

- Good, because local and Git lookups are simple.
- Bad, because the file is not published to OCI and is missed when a source
  points to a subfolder.

### Keep a tombstone folder in the catalog

- Good, because the earlier ID stays discoverable.
- Bad, because authors must keep the folders this decision aims to remove.

### Overwrite the earlier OCI release

- Good, because no additional tag is needed.
- Bad, because it breaks digest-locked consumers.
