# Design

## Context

See `proposal.md` for motivation and
`docs/internal/architecture/adr/0121-report-cli-benchmarks-before-gating-them.md`
for the decision and its relation to ADR-0114.

## Goals / Non-Goals

**Goals:**

- Detect per-target work, such as one Git fetch per file, without relying on a
  clock.
- Publish timings with their sample count and variance, so that a later gate
  can be justified from data.
- Run on all five native runtime identifiers with the tools the sanity check
  already uses.

**Non-Goals:**

- Change the CLI, add timing diagnostics to it, or add a .NET benchmark
  project.
- Fail a job because of a measured value.
- Replace the sanity budgets from ADR-0114.

## Decisions

### Observe the CLI from outside

The harness starts the published executable as a user would. It counts Git
processes by pointing `GIT_TRACE2_EVENT` at a directory, where Git writes one
event file per process, and counts registry requests from the access log of the
local Zot fixture. A metric that cannot be captured this way is marked
unavailable in the result instead of adding a hook to the CLI.

### Generate fixtures at run time

Fixture content is derived from indices. Git commits use a fixed author,
committer and date, and line endings are never converted. The result records a
digest per fixture component and the commit ids, and a test compares them with
the committed baseline, so a fixture that differs between platforms is visible.

### Give every measured command its own state

Each operation gets a new profile, home, cache, temporary directory and
workspace. A cold sample is the first run of the command there, after untimed
setup only. Warm samples repeat the command in the same profile; `install`
gets a fresh workspace each time so that only the caches are warm.

### Compare counters exactly and timings loosely

Counters are integers that do not depend on the runner. They are compared
exactly with a committed baseline and across tiers. Timings and memory are
compared with the latest `main` result for the same runtime identifier and are
only called changed beyond three median absolute deviations and ten percent.

### Report only

The benchmark step uses `continue-on-error`, and the comparison exits with zero
for every finding. Promotion to a gate needs a new decision once the criteria in
the ADR are met.

## Risks / Trade-offs

- A Git or Zot update can change counters; the baseline then needs a refresh.
- The harness and the Zot marker request add a little time around each command,
  not to the measured interval.
- Peak memory has a different scope on Windows than on Linux and macOS. The
  result names the scope, and values are only compared within one platform.
