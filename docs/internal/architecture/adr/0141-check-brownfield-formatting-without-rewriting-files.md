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
- Section merging appends new markers; it only replaces a section in place
  when its markers already exist. The pack cannot safely insert shell code
  into an arbitrary existing hook or change its Git configuration. Users
  may move the marked section ahead of early exits or connect the check to
  their dispatcher. An explicit probe drives the active pre-commit hook and
  rejects activation verification if a deliberate checker failure does not
  reach Git. Moving the section changes the whole-file hash in the lock, so
  uninstall requires undoing the move first.
- The index supplies checked contents in hooks and CI. Enforcing modes
  reject working-tree differences in discovered formatter rule files and
  root ignore files, including untracked rules. Installed tooling and
  anything loaded by executable config or plugins remain trusted inputs.
- Prettier resolves from an explicit root installation, independently of
  application package manifests lower in the tree.
- The no-regression policy compares findings by path under the current
  configuration. It does not run formatter configurations from Git history.

### Confirmation

The adoption pack tests exercise installation in empty and populated
repositories, compatibility with existing packs, removal, and actual Git
commits through Husky, including an existing terminal exit and the
repository starter dispatcher. They cover a formatter ignore bypass,
partially staged nested rules, and a nested-only manifest.

Related rules: SAF-02 (repository-owned command line formatting), SAF-06
(checks on staged files), SAF-07 (restore-time hook setup), SAF-08 (read-only
pipeline formatting checks), RPS-10 (blame exclusions for mechanical changes),
AGD-01 (concise shared agent guidance), AGD-03 (agent safeguards for project
checks), and AGD-13 (shared instructions across tools).
