---
status: accepted
date: 2026-11-30
decision-makers:
  - Lunaris Engineering
---

# ADR-0108: Report Incomplete Pack Rollback

## Context and Problem Statement

Pack install and update transactions record managed-file snapshots and created
files and directories so a failed operation can restore its pre-operation state.
One expected filesystem exception during that restoration currently ends the
rollback loop. Later entries are then skipped, and the original lifecycle error
can be hidden by the restore exception. The caller needs both the most complete
best-effort restoration and an explicit account of anything that could not be
restored.

## Decision Drivers

- Attempt every independent restore entry before reporting the rollback outcome.
- Preserve the primary operation failure that caused rollback.
- Name unresolved project paths and filesystem reasons in actionable output.
- Retain path confinement checks during every rollback mutation.
- Keep the initial scope to pack install and update.
- Avoid introducing persistent recovery-copy retention policy in this change.

## Considered Options

- Stop rollback at the first restore exception.
- Aggregate independent in-memory restore failures after attempting every entry.
- Retry failed entries and persist recovery copies for later manual recovery.

## Decision Outcome

Chosen option: "Aggregate independent in-memory restore failures after attempting
every entry," because it improves failure visibility and maximizes restoration
without changing successful transactions, persisted state, or recovery-copy
policy.

`PackUpdateTransaction` records a project-relative display path with each
filesystem restore entry. Expected I/O and access failures become structured
results rather than escaping the restore loop. After all entries are attempted,
the lifecycle layer preserves the original install or update error, reports every
failed path and reason, and states that the project may be partially changed.
A complete rollback produces the original failure without that warning.

The implemented boundary is pack install and update rollback. Uninstall,
managed-file move, and link rollback paths remain separate decisions. Durable
recovery copies, including their location, retention, and cleanup, are not part
of this decision.

### Consequences

- Good, because one inaccessible target does not prevent independent targets
  from being restored.
- Good, because users can identify unresolved project paths without losing the
  original lifecycle failure.
- Good, because structured rollback outcomes keep filesystem execution separate
  from CLI presentation.
- Bad, because the warning is diagnostic evidence, not a guarantee that the
  filesystem can be restored.
- Bad, because rollback scope remains different across lifecycle commands until
  later decisions cover uninstall, move, and link paths.

### Confirmation

Transaction tests fail multiple restore entries, verify later entries still
complete, and inspect project-relative paths and reasons. Install and update
lifecycle tests assert that the command remains non-zero and that captured CLI
output contains the original state-write or lifecycle failure together with the
incomplete-rollback warning and unresolved path. Complete-rollback regression
tests assert that the warning is absent.

## Pros and Cons of the Options

### Stop at the first restore exception

- Good, because rollback implementation remains simple.
- Bad, because unrelated entries can remain changed unnecessarily.
- Bad, because the restore exception can replace the causal operation error.

### Aggregate in-memory restore failures

- Good, because every independent entry receives one best-effort restore attempt.
- Good, because all expected failure details can accompany the original error.
- Bad, because the process cannot guarantee recovery after a persistent I/O or
  permission failure.

### Retry and persist recovery copies

- Good, because recovery evidence could survive a process or filesystem failure.
- Bad, because copy location, encryption, retention, cleanup, and ownership
  become durable architecture and security commitments.
- Bad, because retries can repeat side effects without establishing that the
  underlying failure is transient.

## More Information

This decision implements the requirement in GitHub issue `#86`. Revisit the
recovery-copy option as a separate architecture decision when lifecycle paths
share an accepted durable recovery model.
