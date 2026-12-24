# Design

## Context

See `proposal.md` for motivation and
`docs/internal/architecture/adr/0119-redirect-renamed-packs-from-the-new-release.md`
for the decision and the OCI format.

## Goals / Non-Goals

**Goals:**

- Migrate every redirect a state-changing command encounters.
- Keep file ownership, pins, remaps, trust, and OCI digests.
- Let authors delete the earlier folder.

**Non-Goals:**

- Redirect between sources or registries.
- Split a pack, or combine a rename with a version bump.

## Decisions

### Migrate state before planning

Load project state, apply known redirects in memory, then plan as usual. Existing
planners then see one continuing pack. The state before the migration is kept for
rollback.

### Require agreement for OCI

Follow a redirect only when the artifact names the new pack and the new release
lists the earlier ID. A `replaces` claim alone cannot take over a repository.

### Treat lookup errors as errors

Only a missing redirect tag means that no redirect exists. Local and Git source
failures during migration are warnings because an unavailable source must not
block unrelated operations. `update` and `outdated` require the OCI check.

## Risks / Trade-offs

- Each OCI resolution needs an additional redirect lookup.
- A partial publication leaves the new pack without all redirects. Repeating the
  command completes it.
