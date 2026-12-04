---
status: accepted
date: 2026-12-03
decision-makers:
  - Lunaris Engineering
---

# ADR-0114: Gate CLI Sanity Operation Timings

## Context and Problem Statement

`luna discover` took about 100 seconds against two GitHub sources before the
batched manifest reads landed. Nothing in CI noticed the slowdown. The CLI
sanity action from [ADR-0107](0107-run-cli-sanity-checks-across-native-matrices.md)
already runs the full catalog and lifecycle flow on every native matrix entry.
It can also measure how long each command takes.

Catalog commands such as `search`, `validate`, `inspect`, and `outdated` also
read every pack manifest again when the resolved source commit had not changed,
even though the project Git cache already held that commit's catalog.

## Decision Drivers

- Catch large performance regressions before merge without a separate benchmark
  job.
- Give cached operations a 1.5-second target and network-bound operations a
  5-second target, while keeping hosted-runner noise from causing false failures.
- Keep the Git security probes that run on every network Git call.

## Considered Options

- Add a separate benchmark workflow with statistical baselines.
- Time each step of the existing sanity script and fail the step when a command
  exceeds its budget.
- Report timings only.

## Decision Outcome

Chosen option: "Time each step of the existing sanity script and fail the step
when a command exceeds its budget," because it adds no extra jobs and every
native RID gets checked.

`scripts/Test-CliSanity.ps1` sorts commands into tiers:

- `Cached` covers commands that should only need a ref check and local state.
  The budget is 1.5 seconds.
- `Network` covers the first catalog read and pack materialization (`discover`,
  `install`, `update`, `uninstall`). The budget is 5 seconds.
- `Untimed` covers the `luna --version` warm-up. It absorbs first-launch costs
  such as antivirus scans of a freshly published executable.

The sanity action passes both budgets through
`cached-operation-budget-seconds` and `network-operation-budget-seconds`. It
also writes a timing table to the job summary. A budget of `0` turns its gate
off.

Git catalog browsing reuses the persisted catalog when the cache entry matches
the source identity, the resolved commit, and the default branch. Ref resolution
still runs, so new commits on branch refs are picked up.

### Consequences

- Good, because regressions on the order of the old 100-second `discover` now
  fail the PR.
- Good, because cached catalog commands drop from about 3.3 seconds to about
  1 second.
- Bad, because the budgets are coarse: regressions smaller than a few seconds
  are not caught.
- Bad, because `install`, `update`, and `uninstall` still materialize packs in
  a fresh sparse Git workspace. Sparse-checkout avoids a separate initialization
  process, but the remaining Git setup, object reads, and security probes mean
  these commands still get the looser network budget for now.

### Confirmation

The sanity action fails when any timed command exceeds its tier budget, and it
writes per-command timings to the GitHub step summary. Unit tests check that a
second browse of an unchanged commit skips the manifest listing, fetch, and
batch reads.

## More Information

A persistent per-commit pack content cache would let `install` and `update`
skip Git materialization and reach the cached budget. That is a separate
decision.
