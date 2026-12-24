---
status: accepted
date: 2026-12-24
decision-makers: LunaPack maintainers
---

# ADR-0121: Report CLI Benchmarks Before Gating Them

## Context and Problem Statement

[ADR-0114](0114-gate-cli-sanity-operation-timings.md) times each command of the
CLI sanity check and fails the step when a command exceeds a broad budget. It
rejected a separate benchmark with statistical baselines to avoid another job.

[Issue #142](https://github.com/lunarisdigitalsolutions/lunapack/issues/142)
showed what that leaves open. Luna 1.11.0 fetched one blob at a time from an
external Git source, so an install with 184 files ran into the 300-second Git
timeout. The sanity check did not notice, because its pack has a handful of
files and one sample per command. A budget wide enough for a hosted runner
cannot see work that grows with the number of files until the fixture is large,
and a larger fixture against GitHub would make the gate slow and flaky.

The question is how to notice such regressions before release without making
runner noise a reason for failed builds.

## Decision Drivers

- Detect per-target work without depending on a clock.
- Publish timings together with their sample count and variance.
- Do not fail builds on values whose noise on hosted runners is still unknown.
- Leave the CLI unchanged. Instrumentation inside the CLI is tracked separately
  in issue #183.
- Run on all five native runtime identifiers with the tools the sanity check
  already uses.

## Considered Options

- Keep the sanity budgets as the only performance check.
- Enlarge the sanity fixture and tighten its budgets.
- Add an in-process benchmark project.
- Add a report-only harness around the published executable, with counters as
  the primary signal.

## Decision Outcome

Chosen option: "Add a report-only harness around the published executable, with
counters as the primary signal," because counting Git processes and registry
requests detects the class of regression behind #142 exactly, on any runner,
and reporting first yields the data that a later gate needs.

`scripts/Measure-CliPerformance.ps1` generates deterministic fixtures: local
packs and external Git sources with 10, 100 and 1,000 targets, a composite with
repeated shared dependencies, a Git catalog, and one OCI pack under 25 tags in
the local Zot registry. For startup, discovery, install, dry-run and audit it
records wall time and peak memory with sample count, median, median absolute
deviation and coefficient of variation, separately for cold and warm samples.
It counts Git processes through `GIT_TRACE2_EVENT` and registry requests from
the Zot log. Both work without any change to the CLI. A metric that cannot be
captured from outside is marked unavailable in the result.

`projects/cli/benchmarks/compare-results.mjs` reports three things:

1. Counters that change between fixture tiers. This is the detector for
   per-target work and uses no timing.
2. Counters that differ from `projects/cli/benchmarks/baseline-counters.json`.
3. Median timings and memory that moved against the latest `main` result for
   the same runtime identifier by more than three median absolute deviations
   and ten percent.

CLI verification runs the harness after the sanity check, on `linux-x64` for
pull requests and on every built runtime identifier for pushes to `main`. The
step uses `continue-on-error`, a time budget and a step timeout. It uploads the
JSON result and comparison and appends a table to the job summary. The latest
complete `main` result per runtime identifier is kept in the Actions cache as
the timing baseline.

**Everything is report-only.** No measured value, comparison finding or harness
failure changes a job result.

This decision supersedes [ADR-0114](0114-gate-cli-sanity-operation-timings.md).
Its provider-isolated sanity phases, its four timing budgets and their defaults,
and its rule that an overrun fails the sanity step remain in force unchanged.
Only its rejection of a separate benchmark with statistical baselines is
replaced.

### Promoting a metric to a gate

A metric becomes a gate through a new ADR that cites the published results.
The criteria are:

- **Counter scaling.** At least 20 consecutive `main` runs on every runtime
  identifier report every counter as stable between samples and constant across
  tiers. The gate then fails when a baseline counter grows with the tier.
- **Counter baseline.** The scaling criterion holds, the committed baseline has
  matched on all five runtime identifiers for those runs, and it has survived
  at least one Git update of the runner images without a change.
- **Timings.** At least 30 `main` results for the runtime identifier exist, and
  the warm coefficient of variation of the operation stayed at or below 10
  percent in each of them. A gate compares warm medians only, allows at least
  25 percent, and requires the overrun in two consecutive runs. Cold timings
  with a single sample are never gated.
- **Peak memory.** As for timings, with the median absolute deviation at or
  below 5 percent of the median.

### Consequences

- Good, because a per-file fetch shows up as a counter that grows with the
  tier, regardless of how fast or noisy the runner is.
- Good, because timing changes come with the sample count and variance needed
  to judge them.
- Good, because the CLI ships without benchmark hooks.
- Bad, because a reported regression can be ignored until gates exist.
- Bad, because `linux-x64` verification gets longer by about one benchmark run,
  and on `main` every runtime identifier does. The preview release waits for it.
- Bad, because counters depend on the pinned Zot version and, for Git child
  processes, on the Git version of the runner.
- Bad, because the harness cannot see inside the CLI. Phase timings need the
  diagnostics from issue #183.

### Confirmation

`projects/cli/distribution/tests/cli-benchmarks.test.mjs` runs in the plan job.
It covers the statistics, the trace2 and registry log parsers against recorded
samples, the result schema, fixture determinism against the committed digests,
the scaling detector with constant and growing counters under misleading
timings, the baseline and timing comparisons, and the workflow wiring: the
runtime identifier condition, `continue-on-error`, and that the comparison
exits with zero for a regression.

Measurements from 2026-12-24 support the choice of counters over timings.
Planning an install from an external Git source over HTTPS, Luna 1.11.0 ran 15
Git fetches for 13 files and 35 for 33 files; a build with the fix for #142 ran
3 in both cases. Two full runs of the harness against one binary on the same
Windows machine reported identical counters in all 88 sample groups, while 23
of 88 warm medians differed by more than three median absolute deviations and
ten percent. A Linux run reported the same baseline counters and fixture
digests as Windows. The
[benchmark guide](../../development/performance-benchmarks.md#evidence) has the
tables.

## Pros and Cons of the Options

### Keep the sanity budgets as the only performance check

- Good, because nothing is added.
- Bad, because work that grows with the number of targets stays invisible
  until it exceeds a 90-second budget on a small pack.

### Enlarge the sanity fixture and tighten its budgets

- Good, because it reuses the existing gate.
- Bad, because the sanity pack is a real pack fetched from GitHub, so a larger
  fixture adds network time and flakiness to a required check.
- Bad, because one sample cannot tell a regression from a slow runner.

### Add an in-process benchmark project

- Good, because it measures single code paths precisely.
- Bad, because it does not measure the Native AOT executable that users run,
  nor the Git processes and registry requests it causes.
- Bad, because it adds a project to the locked solution.

### Add a report-only harness around the published executable

- Good, because it measures what is shipped, on every runtime identifier.
- Good, because counters give an exact signal that does not need calibration.
- Bad, because it adds a script, a comparison tool and CI time.

## More Information

[CLI performance benchmarks](../../development/performance-benchmarks.md)
describes how to run the harness, the result format, metric scopes and limits.
The OpenSpec change `add-cli-performance-benchmarks` holds the requirements.
