---
status: accepted
date: 2026-12-28
decision-makers:
  - Lunaris Engineering
---

# ADR-0137: Keep Packs Directly Installable by Default

## Context and Problem Statement

[ADR-0089](0089-separate-direct-pack-roots-from-dependency-resolution.md) added
`directInstallable: false` for packs that only other packs use. The maintained
catalog then hid most single lint-staged task packs. Some of them were only
available through composites that install 10 to 21 other packs. When does a
maintained pack get the flag?

## Decision Drivers

- A user can install one capability without unrelated ones.
- Discovery does not list packs that do nothing on their own.
- A project that installed a pack keeps getting its updates.

## Considered Options

- Hide a pack only when it has no use of its own.
- Hide every pack that a composite includes.
- Hide no pack.

## Decision Outcome

Chosen option: "Hide a pack only when it has no use of its own", because it
keeps discovery short without forcing unrelated packs on a user.

The [criteria](../../../developer/packs/reference/manifest.md#decide-whether-a-pack-is-directly-installable)
are part of the pack author documentation. Being part of a composite is no
reason to hide a pack. When in doubt, a pack stays installable.

`lint-staged-csharp`, `lint-staged-cspell`, `lint-staged-javascript`,
`lint-staged-markdown`, `lint-staged-stylelint`, and `lint-staged-typescript`
become directly installable again. The flag changes in place on their released
versions, because a new version would conflict with the composites that pin the
released one.

### Consequences

- Good, because each check for staged files can be added alone.
- Bad, because discovery lists more packs.
- Bad, because the criteria need judgment in a review.

### Confirmation

`CATALOG.md` shows the flag of each pack. The composite fixture tests install
every directly installable composite on its own, and fail when a hidden pack
cannot be reached.

## Pros and Cons of the Options

### Hide every pack that a composite includes

- Good, because discovery is shortest.
- Bad, because a single capability needs a whole composite.

### Hide no pack

- Good, because there is nothing to decide.
- Bad, because discovery lists helpers that do nothing alone.
