---
status: accepted
date: 2026-12-25
decision-makers:
  - Lunaris Engineering
---

# ADR-0125: Give Foundation Composites One Tier Parameter

## Context and Problem Statement

[ADR-0121](0121-flatten-maintained-packs-and-name-them-by-family.md) reserves
the prefix `foundation-` for composites that set up one engineering area
completely. `foundation-repository` is the first of them. A foundation covers
more than a new project needs on its first day, so a consumer must be able to
choose how much of it to install. Without a shared rule, each foundation would
invent its own parameters and its own words for the same choice, and a
consumer who knows one foundation could not predict the next.

## Decision Drivers

- Make every foundation installable with the same single choice.
- Keep the default install small enough for a repository without a feature.
- Let a foundation grow without a new parameter for each added pack.
- Use only what the manifest already supports: an `enum` parameter and
  reference conditions.

## Considered Options

- One Boolean parameter for each optional part.
- One `tier` parameter with three fixed values.
- Separate composites for each size, such as a small and a large foundation.

## Decision Outcome

Chosen option: "One `tier` parameter with three fixed values", because one
ordered choice is the same in every foundation and needs no CLI or schema
change.

Amended by [ADR-0133](0133-let-the-web-foundation-choose-a-language.md): a
foundation may declare a second parameter for a choice of technology, under
the conditions of that record. The web quality foundation has `language`.

A `foundation-` composite declares exactly one parameter, `tier`. It is an
optional `enum` with the default `foundational` and these values, in this
order:

| Value          | Meaning                                                              |
| -------------- | -------------------------------------------------------------------- |
| `foundational` | What the area needs before the first feature is built.               |
| `core`         | What it needs in addition before the first production release.       |
| `advanced`     | What it needs in addition later, when scale or maturity asks for it. |

- Each tier includes the tiers before it. A reference without a condition
  belongs to `foundational`. A reference for `core` has the condition
  `tier == "core" || tier == "advanced"`, and a reference for `advanced` has
  `tier == "advanced"`.
- A foundation keeps all three values even when a tier adds nothing yet, so
  that the same command works for every foundation. Its documentation says
  which tiers add nothing.
- A conditional topic is not a tier value. A part that only some consumers
  need, whatever their maturity, such as support for one platform, is a pack
  that the consumer installs next to the foundation. It does not become a
  fourth value or a second foundation parameter.
- The packs that a foundation references keep their own optional parameters.
  A consumer passes them in the same install command. The foundation does not
  declare them again.

### Consequences

- Good, because a consumer learns one parameter and three words for every
  foundation.
- Good, because adding a pack to a foundation is one reference with one of two
  known conditions.
- Bad, because the tier of an installed foundation cannot be changed in place.
  Luna rejects a second install and reports an update with another value as
  current. A consumer installs the packs of the higher tier directly.
- Bad, because a tier can be empty for some time, as `advanced` is in
  `foundation-repository@1.0.0`.
- Bad, because a part that fits no tier needs a separate install command.

### Confirmation

Review confirms that the manifest of every `foundation-` composite has
`tier` with the three values and the default above, and no other parameter
unless an ADR records the exception, as
[ADR-0133](0133-let-the-web-foundation-choose-a-language.md) does. The
composite fixture tests install each foundation once per tier through
`variants` in `scripts/packs/tests/composites.config.json`, and each variant
names the files that the tier must add or must leave out.

## Pros and Cons of the Options

### One Boolean parameter for each optional part

- Good, because a consumer selects exactly the parts they want.
- Bad, because the number of parameters grows with every pack, and each
  foundation has different ones.
- Bad, because the choice says nothing about when a part becomes necessary.

### One `tier` parameter with three fixed values

- Good, because the choice is ordered, small, and the same everywhere.
- Bad, because a consumer cannot leave out one pack of a tier.

### Separate composites for each size

- Good, because each composite has no parameter at all.
- Bad, because every foundation needs three pack IDs and three sets of
  documentation and tests.
- Bad, because moving to the next size means installing a second root that
  overlaps the first.

## More Information

The first use is
`projects/packs/foundation-repository/1.0.0/pack.yml`, described in the
[pack page](../../../developer/packs/reference/packs/foundation-repository.md).
[Composition and lifecycle](../../../developer/packs/explanation/composition-and-lifecycle.md)
describes reference conditions and graph-wide parameters.
