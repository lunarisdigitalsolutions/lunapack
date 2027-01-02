---
status: accepted
date: 2027-01-02
---

# Check brownfield formatting without rewriting files

## Context and Problem Statement

Existing repositories may already have a hook manager, a formatter
configuration, and automation that depends on both. A pack that overwrites
those settings or formats every file on installation makes an incremental
rollout difficult to review and undo.

## Considered Options

- Install the existing repository foundation and enforce its default checks.
- Add a read-only check, merge marked sections, and reuse existing tools.

## Decision Outcome

Choose the read-only check. Put the rollout mode on `adopt-hygiene`, share the
same check between the Husky hook and lint task, and keep tool provisioning
and Git configuration with the consumer. Reuse the matching versions of the
agent instructions and blame-ignore packs without binding their parameters.

### Consequences

- Existing settings and hooks retain their ownership. The pack's Git
  attributes are scoped to the new check scripts.
- The index is the input in hooks and CI. The checker reads the working
  tree only for Prettier settings and ignore rules.
- The no-regression policy compares findings by path under the current
  configuration. It does not run formatter configurations from Git history.

### Confirmation

The adoption pack tests exercise installation in empty and populated
repositories, compatibility with existing packs, removal, and actual Git
commits through Husky.
