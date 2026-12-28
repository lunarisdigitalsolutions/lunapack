---
status: accepted
date: 2026-12-28
decision-makers:
  - Lunaris Engineering
---

# ADR-0133: Let the Web Foundation Choose a Language

## Context and Problem Statement

[ADR-0125](0125-give-foundation-composites-one-tier-parameter.md) allows a
`foundation-` composite exactly one parameter, `tier`. The foundation for web
quality serves projects in TypeScript and projects in JavaScript only. A
JavaScript project must not get a compiler, a `tsconfig.json`, or lint rules
that need types. That choice does not depend on maturity, so no tier value can
express it.

The same foundation needs configuration for ESLint, TypeScript, Stylelint, and
html-validate, and none of these tools is a family of the pack ID schema.

## Decision Drivers

- Install no TypeScript part in a JavaScript project.
- Keep one command for each foundation.
- Keep `tier` the only choice about how much is installed.
- Do not add a family for each tool.

## Considered Options

- A second parameter, `language`, in the foundation.
- Two foundations, one for each language.
- A foundation without the language parts, which a consumer installs next to it.

## Decision Outcome

Chosen option: "A second parameter, `language`, in the foundation", because the
two variants share every other part, and the default command stays short.

- `foundation-web-quality` declares `tier` and `language`. `language` is an
  optional `enum` with the default `typescript` and the values `typescript` and
  `javascript`.
- This is an exception to the rule of one parameter in ADR-0125. A foundation
  may declare a second parameter only when some of its parts apply to one
  technology only, when the default gives a complete install, and when an ADR
  records it. How much is installed stays the subject of `tier`.
- `web-eslint-config` declares the same parameter with the same values. Luna
  has one value for a parameter name in a graph, so the foundation does not
  bind it.
- Configuration for a web tool belongs to the `web` family, and the tool is
  the capability: `web-eslint-config`, `web-stylelint-config`. The project owns
  the file that the tool reads, and the pack owns a base file next to it where
  the tool can extend one.

### Consequences

- Good, because a JavaScript project gets no TypeScript package.
- Good, because a later version can change the base files without touching the
  file of the project.
- Bad, because a consumer has to learn a second parameter for this foundation.
- Bad, because the language of an installed foundation cannot be changed in
  place.

### Confirmation

`scripts/packs/tests/foundation-web-quality.test.mjs` installs both values and
checks that the JavaScript install has no `typescript` package and no
`tsconfig` file. The composite fixture tests install each tier and both values.

## Pros and Cons of the Options

### A second parameter, `language`, in the foundation

- Good, because one pack ID and one page serve both cases.
- Bad, because it breaks the rule of one parameter.

### Two foundations, one for each language

- Good, because each keeps `tier` as its only parameter.
- Bad, because two composites repeat the same list of parts and must change
  together.

### A foundation without the language parts

- Good, because the foundation keeps one parameter.
- Bad, because the default install would not lint the code of the project.

## More Information

The [page of `foundation-web-quality`](../../../developer/packs/reference/packs/foundation-web-quality.md)
lists the parts for each value.
