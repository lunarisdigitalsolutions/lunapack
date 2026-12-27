---
status: accepted
date: 2026-12-27
decision-makers:
  - Lunaris Engineering
---

# ADR-0129: Compose Starters From Released Parts and Select Them by Tier

## Context and Problem Statement

[ADR-0121](0121-flatten-maintained-packs-and-name-them-by-family.md) reserves
the prefix `starter-` for a composite that gives a new project of one kind
everything it needs. `starter-repository` is the first of them. It combines
the three foundations with the packs for GitHub governance, pull request
checks, security workflows, and coding agents. A foundation has rules of its
own in [ADR-0125](0125-give-foundation-composites-one-tier-parameter.md): one
`tier` parameter and no part for one platform. A starter is allowed what a
foundation is not, so it needed rules as well: what it may contain, which
parameters it may declare, how its tiers map to parts, and what happens when
two parts do not work together.

## Decision Drivers

- One command gives a new repository a state in which every installed check
  passes.
- A file has one owner, so that a part behaves the same alone and in a
  starter.
- A plain install asks for as little as possible.
- A consumer who knows the tiers of the foundations can predict the starter.
- A released pack version does not change.

## Considered Options

For the content:

- A starter that adds files of its own where the parts leave a gap.
- A starter that only references released packs.

For the choice of parts:

- One Boolean parameter for each part.
- The `tier` of the foundations, and a parameter only for a real choice.

For a part that fails a check of another part:

- Include it, and let the starter add the entries that accept the findings.
- Leave it out until a new version of the part passes.

## Decision Outcome

Chosen options: "A starter that only references released packs", "The `tier`
of the foundations, and a parameter only for a real choice", and "Leave it
out until a new version of the part passes", because they keep one owner for
every file and one meaning for every tier.

- **Content.** A `starter-` composite has references, parameters, and an
  instruction. It has no managed file. What is missing belongs in a part.
  A foundation may add the files that connect its parts. A starter does not,
  because its parts already install on their own.
- **Platform.** A starter names its scenario and may include packs for one
  platform. `starter-repository` is for GitHub.
- **Tier.** A starter declares `tier` with the values and the default of
  ADR-0125, and every foundation in it gets the same value through the
  shared parameter name. A part outside a foundation belongs to the tier in
  which a repository first needs it. A part that runs a check of a
  foundation in a pipeline has the tier of that check. A part that pays off
  only with several teams, or that needs a value which a first install does
  not have, belongs to a higher tier.
- **Parameters.** A starter declares a parameter in three cases only: the
  value is needed for the installed result to pass its own checks
  (`projectName`), the parts offer alternatives of which one must be chosen
  (`updater`), or the starter changes the default of a part to fit what it
  installs (`ecosystems`). It does not declare a parameter of a part again
  for another reason. A parameter that a part requires at a higher tier
  stays with the part, as
  [ADR-0126](0126-run-security-scans-as-scripts-with-one-exit-contract.md)
  says for the foundations. The part is then the one place that says when
  the value is required, and the same `-p` works in the starter install and
  in a later install of the part.
- **Bindings.** A starter binds a parameter of a part to its own value only
  to connect two parts, as the title of `AGENTS.md` and the README title.
- **Order.** The references are in the order in which the sections of shared
  files must appear: the repository foundation first, then the other
  foundations, then the parts.
- **Alternatives.** Parts of which only one may be installed are references
  with a condition on one `enum` parameter, with a value that installs none.
- **Parts that do not work together.** A starter includes a part only when
  every check that the starter installs passes with it. A part that fails
  one, or that writes a file of another part without a merge, is left out.
  The page of the starter names it and the reason, and a new version of the
  part brings it in with a new version of the starter.
- **Nothing outside the project.** A starter applies nothing. Its
  instruction and its page list the steps that a person runs after the
  first push.

### Consequences

- Good, because a part is tested once and behaves the same in the starter.
- Good, because the default install needs one value.
- Good, because moving up a tier uses the same commands as for a foundation.
- Bad, because `starter-repository@1.0.0` installs no check of pull request
  titles: the workflow of `github-commitlint-workflow@1.0.0` has findings of
  the workflow check that the starter installs.
- Bad, because a starter has many direct references, more than the review
  prompt for broad packs suggests.
- Bad, because a consumer cannot leave out one part of a tier.
- Bad, because the tier cannot be changed in place, as for a foundation.

### Confirmation

Review confirms that the manifest of a `starter-` composite has no
`managedFiles`, declares `tier` as ADR-0125 says, and declares no other
parameter outside the three cases.
`scripts/packs/tests/starter-repository.test.mjs` installs the starter once
into an empty Git repository, for the default and the highest tier, and
fails when a root task, a commit through the hooks, the format check, or the
workflow check does not pass, or when Git ignores an installed file. The
composite fixture tests install it once for each tier and each update tool
through `variants`, and no entry in `knownFailures` is allowed for a starter.
See [Maintained pack checks](../../development/pack-checks.md#repository-starter-test).

## Pros and Cons of the Options

### A starter that adds files of its own

- Good, because a gap between two parts is closed where it shows.
- Bad, because the same gap stays open for everyone who installs the parts
  without the starter.
- Bad, because a file then has two owners over time.

### A starter that only references released packs

- Good, because the starter is small and its behavior is the sum of its
  parts.
- Bad, because a gap delays the starter until a part is released.

### One Boolean parameter for each part

- Good, because a consumer selects exactly the parts they want.
- Bad, because the starter then has more than ten parameters, and a tested
  combination no longer exists.

### The `tier` of the foundations, and a parameter only for a real choice

- Good, because the choice is the same as in every foundation.
- Bad, because a part of a tier cannot be left out.

### Include a failing part with entries that accept its findings

- Good, because the starter is complete earlier.
- Bad, because the starter would write a configuration file that belongs to
  the project, and accept findings for the consumer.

### Leave a failing part out

- Good, because every installed check passes right after the install.
- Bad, because a practice can be missing from the starter for some time.

## More Information

The first use is `projects/packs/starter-repository/1.0.0/pack.yml`,
described in the
[pack page](../../../developer/packs/reference/packs/starter-repository.md).
[ADR-0127](0127-keep-github-settings-in-files-and-apply-them-with-explicit-scripts.md)
describes the findings in workflows that were released earlier.
