---
status: accepted
date: 2026-12-24
decision-makers: LunaPack maintainers
---

# ADR-0122: Report CLI Benchmarks Before Gating Them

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

The external Git sources are reached through `ssh://` URLs and a stand-in for
the SSH client that runs `git upload-pack` on the fixture repository. Luna lets
Git fetch missing objects on its own only over HTTPS or SSH, and the regression
in #142 consisted of exactly such fetches. Over the `file` transport Luna 1.11.0
fails instead of fetching per file, so only a fixture reached this way can
reproduce it.

Counters need one sample and timings several. The harness takes the cold sample
of every operation before any warm sample, so a time budget costs warm samples
instead of counters. Every command is bounded by a command timeout and by the
remaining budget, and the result file is rewritten during the run. A command
that fails keeps its counters in the result, and a command that the budget
stops is noted with the time it had been running.

`projects/cli/benchmarks/compare-results.mjs` reports four things:

1. Operations that fail or time out and are not listed in
   `projects/cli/benchmarks/expected-failures.json`, with the counters of the
   failed command. Per-target work that makes a command fail is named here
   instead of disappearing as a missing row.
2. Counters that change between fixture tiers, including those of failed
   commands. This is the detector for per-target work and uses no timing.
3. Counters that differ from `projects/cli/benchmarks/baseline-counters.json`.
4. Median timings and memory that moved against the latest `main` result for
   the same runtime identifier by more than three median absolute deviations
   and ten percent.

A report is only called free of findings for what was checked. A result
without a cold sample, a comparison without a compared counter, and baseline
operations missing from a run that covers them are findings of their own.

Command output is not trusted. The summary escapes it, and the step log gets
one line per failure that cannot be read as a workflow command.

CLI verification runs the harness after the sanity check, on `linux-x64` for
pull requests and on every built runtime identifier for pushes to `main`. The
step uses `continue-on-error`, a time budget of 480 seconds, a command timeout
of 120 seconds and a step timeout of 12 minutes. It uploads the JSON result and
comparison and appends a summary to the job summary. The latest `main` result
per runtime identifier is kept in the Actions cache as the timing baseline.

`continue-on-error` does not protect a job from its own timeout, and a
cancelled build job blocks the preview release. The job timeout therefore rises
from 45 to 60 minutes, which leaves build and sanity the 45 minutes they had,
and the harness ends at its time budget four minutes before the step timeout.

**Everything is report-only.** No measured value, comparison finding or harness
failure changes a job result.

### Sanity gates that stay in force

This decision supersedes [ADR-0114](0114-gate-cli-sanity-operation-timings.md).
It replaces only that ADR's rejection of a separate benchmark with statistical
baselines. The sanity gates continue unchanged and are restated here, because a
superseded ADR is no longer the place to look them up:

- `scripts/Test-CliSanity.ps1` runs two isolated providers: a Git workspace
  with only its Git source, and an OCI workspace with only an OCI source on an
  ephemeral HTTPS registry from the pinned Zot binary.
- Each provider runs `discover`, `search`, `validate`, `inspect`, `install`,
  `audit`, `outdated`, `update`, `uninstall` and a final `audit`, and times
  every command. `luna --version` stays untimed.
- Each command is checked against one of four budgets. The defaults are 15
  seconds for a Git cache hit, 90 seconds for a Git miss or network operation,
  30 seconds for an OCI cache hit and 120 seconds for an OCI miss or network
  operation. The sanity action exposes them as
  `git-cached-operation-budget-seconds`,
  `git-network-operation-budget-seconds`,
  `oci-cached-operation-budget-seconds` and
  `oci-network-operation-budget-seconds`; the legacy common overrides remain,
  and `0` disables one gate.
- A command over its budget fails the sanity step, after the complete report
  has been written. A failed sanity step fails the build job and blocks the
  release.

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
- Bad, because verification gets longer. On pull requests the `linux-x64` job
  grows by an estimated two minutes; a full run took 80 seconds in a local Linux
  container and has not been measured on a hosted runner. On pushes to `main` every build job grows by up
  to its time budget of 8 minutes plus about a minute around it, and by 12
  minutes in the worst case. The preview release waits for the slowest job.
- Bad, because a runner too slow for the time budget reports few or no warm
  samples for the largest tier. Its counters are complete; its timings are
  shown but not judged.
- Bad, because the benchmark step downloads the pinned Zot binary a second
  time. The sanity check removes its copy when it ends.
- Bad, because counters depend on the pinned Zot version and, for Git child
  processes, on the Git version of the runner.
- Bad, because the harness cannot see inside the CLI. Phase timings need the
  diagnostics from issue #183.

### Confirmation

`projects/cli/distribution/tests/cli-benchmarks.test.mjs` runs in the plan job.
It covers the statistics, the trace2 and registry log parsers against recorded
samples, the result schema, fixture determinism against the committed digests,
the scaling detector with constant and growing counters under misleading
timings and with counters of failed commands, the separation of new failures,
expected failures and operations cut short by the time budget, the baseline and
timing comparisons, reports without samples or compared counters, baseline
operations missing from a result, rejected expected failures, escaping of
result text, a log free of workflow commands, a hung command that is stopped
while a result is still written, a command the time budget stopped, result
writes that fail, and the workflow wiring: the runtime
identifier condition, `continue-on-error`, the margins between time budget,
step timeout and job timeout, and that the comparison exits with zero for a
regression.

Measurements from 2026-12-24 support the choice of counters over timings. What
was shown with released binaries and what with constructed data:

- **Released binaries, through the harness.** Against the local
  `git-external` fixtures on Linux, Luna 1.11.0 ran 11, 101 and 1,001 Git
  fetches for 10, 100 and 1,000 files; Luna 1.12.0 ran 2 for 10 and for 100
  files. The 1,000-file run of 1.11.0 failed, and its 1,001 fetches come from
  the counters of the failed command. The comparison named the growth under
  its findings and in the scaling table. On Windows, 1.11.0 reported the same
  11 and 101 fetches.
- **Released binaries, by hand.** Before the fixtures could reproduce the
  regression, the same difference was measured against the public repository
  over HTTPS outside the harness: 15 and 35 fetches for 13 and 33 files with
  1.11.0, and 3 for both with the fix.
- **Constructed results, in tests.** That the scaling report ignores wall
  times, that a failed tier contributes its counters, and that new failures
  stay apart from expected ones and from operations a time budget cut short.
- **Current build, through the harness.** A Windows run with the CI settings
  and a Linux run reported the same baseline counters and fixture digests. In
  480 seconds the Windows run took the cold sample of all 47 operations and 3
  to 4 of 5 warm samples.
- **Earlier harness version.** Two full Windows runs against one binary
  reported identical counters in all 88 sample groups, while 23 of 88 warm
  medians differed by more than three median absolute deviations and ten
  percent.

The [benchmark guide](../../development/performance-benchmarks.md#evidence) has
the tables.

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
