---
status: accepted
date: 2026-12-28
decision-makers:
  - Lunaris Engineering
---

# ADR-0134: Select Web Tests by File Name and Environment

## Context and Problem Statement

The web testing packs run unit, component, database, live, and end-to-end
tests. A pipeline has to run them at different times, a developer must not
need a database for the default run, and a later workflow pack has to call
them by stable names. The packs also serve TypeScript and JavaScript, for which
[ADR-0133](0133-let-the-web-foundation-choose-a-language.md) allows a second
foundation parameter.

## Decision Drivers

- The default run needs nothing outside of the repository.
- A tier that somebody asks for never passes without running.
- Tests can be next to the code.
- One set of files, unless the languages really need two.

## Considered Options

- Select a tier by file name, and turn on opt-in tiers with an environment
  variable.
- Select a tier by folder.
- Select a tier by tag inside the test.

## Decision Outcome

Chosen option: "Select a tier by file name, and turn on opt-in tiers with an
environment variable", because the name is visible, works in every folder, and
lets each tier have its own Vitest project.

- `*.database.test.*`, `*.live.test.*`, and `*.component.test.*` select a
  tier. Every other `*.test.*` file is a unit test. `.spec` is equal.
- `TEST_DATABASE_URL` turns on the database tier, and `TEST_LIVE=true` the live
  tier. The root `test` task skips a tier without its setting and says so. The
  npm script of the tier fails instead. A tier that is turned on and has no test
  file fails, and the live sample fails without its address. Live tests stop on
  a pull request.
- End-to-end tests are in `tests/e2e/` and have npm scripts. The root `test`
  task does not run them. The tag `@core` marks the set for pull requests, and
  `@smoke` the tests of the built output.
- The names of the files, variables, npm scripts, and tags are a contract with
  workflow packs.
- `foundation-web-testing` has no `language` parameter. Its files are
  JavaScript modules that both languages run, with a declaration file where a
  TypeScript test imports one. The exception in ADR-0133 is not needed.

### Consequences

- Good, because one command works in a fresh clone.
- Good, because a consumer answers no question about the language.
- Bad, because a wrong file name puts a test into the unit tier.
- Bad, because a TypeScript project gets samples in JavaScript.

### Confirmation

`scripts/packs/tests/foundation-web-testing.test.mjs` runs each tier with and
without its setting, and tests in both languages.

## Pros and Cons of the Options

### Select a tier by folder

- Good, because the name of a file stays short.
- Bad, because a test cannot be next to the code that it covers.

### Select a tier by tag inside the test

- Good, because one file can have tests of several tiers.
- Bad, because Vitest has to load every file, and a file can open a connection
  when it loads.

## More Information

The [page of `foundation-web-testing`](../../../developer/packs/reference/packs/foundation-web-testing.md)
lists the commands.
