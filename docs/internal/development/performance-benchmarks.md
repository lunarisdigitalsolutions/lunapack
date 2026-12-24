# CLI performance benchmarks

Use this guide to run the Luna CLI benchmarks, read their report, and decide
whether a change made a command do more work. The benchmarks are report-only:
they never fail a build. [ADR-0121](../architecture/adr/0121-report-cli-benchmarks-before-gating-them.md)
records why, and when a metric may become a gate.

The benchmarks complement the [CLI sanity check](release-cli.md). Sanity proves
that one real pack works end to end against GitHub and gates four broad timing
budgets. The benchmarks measure how commands scale with the number of targets
and count the Git processes and registry requests behind each command.

## What is measured

`scripts/Measure-CliPerformance.ps1` generates every fixture when it starts.
Nothing is downloaded except the pinned Zot registry binary, and no fixture is
committed.

| Scenario        | Fixture                                                             | Operations                                                                                             |
| --------------- | ------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------ |
| `startup`       | None                                                                | `--version`                                                                                            |
| `local-catalog` | One local pack per tier with 10, 100 or 1,000 template targets      | `discover`, `search`, `install --dry-run`, `install`, `audit --strict`, `update --dry-run`             |
| `composite`     | A root with 8 children that all reach the same 2 groups and 4 packs | `discover`, `install --dry-run`, `install`, `audit --strict`                                           |
| `git-catalog`   | The tier packs in a local Git repository used as a Git source       | `discover`, `search`, and per tier `install --dry-run`, `install`                                      |
| `git-external`  | One pack per tier whose files come from an external Git source      | Per tier `install --dry-run`, `install`, `audit --strict`                                              |
| `oci-tags`      | One pack published under 25 tags to a local Zot registry            | `discover`, `search`, `install --dry-run`, `install`, `audit --strict`, `outdated`, `update --dry-run` |

Every operation gets a new Luna profile, home, cache, temporary directory and
workspace. A **cold** sample is the first run of the command in that state,
after untimed setup such as `luna init` and `luna sources add`. For `audit`,
`outdated` and `update --dry-run` the setup includes the install they need.
**Warm** samples repeat the command in the same profile. `install` gets an
emptied workspace before each warm sample, so only the caches are warm.

## Run the benchmarks

Build the native CLI first, then measure the published executable:

```powershell
./build.ps1
./scripts/Measure-CliPerformance.ps1 `
  -LunaPath ./publish/luna.exe `
  -ResultPath ./artifacts/cli-benchmark.json
node projects/cli/benchmarks/compare-results.mjs `
  --results ./artifacts/cli-benchmark.json `
  --baseline-counters projects/cli/benchmarks/baseline-counters.json
```

The harness needs PowerShell 7.4 or later and Git. The comparison needs Node.js.
A full run took between 9 and 18 minutes on a 16-core Windows workstation and
about one minute in a Linux container on the same machine. Most of the
difference is the cost of starting Git processes on Windows.

| Parameter            | Default          | Purpose                                                    |
| -------------------- | ---------------- | ---------------------------------------------------------- |
| `-Tiers`             | `10, 100, 1000`  | Numbers of targets to generate fixtures for                |
| `-Samples`           | `5`              | Warm samples per operation                                 |
| `-ColdSamples`       | `1`              | Cold samples per operation; each one starts from new state |
| `-OciTags`           | `25`             | Tags published for the OCI pack                            |
| `-Scenarios`         | All six          | Scenarios to run                                           |
| `-TimeBudgetSeconds` | `0` (no limit)   | Operations not started by then are recorded as `skipped`   |
| `-Workspace`         | A temporary path | Working directory; it is kept when you name one            |

For a quick look at one area, narrow the run:

```powershell
./scripts/Measure-CliPerformance.ps1 -LunaPath ./publish/luna.exe `
  -Scenarios git-external -Tiers 10, 100 -Samples 3 -ResultPath ./artifacts/external.json
```

Run the script from a PowerShell session as shown. `pwsh -File` passes
`10,100` as one value instead of a list.

`-SelfTest` checks the statistics and both parsers without a Luna executable.
`-FixtureOnly` generates the fixtures and prints their digests.
`-ParseTrace2Directory` and `-ParseRegistryLog` print the counters for a trace
directory or a Zot log you recorded yourself.

## Read the result

The harness writes one JSON document that follows
`projects/cli/benchmarks/results.schema.json` (`schemaVersion` 1):

- `environment`: Luna, Git, Zot and PowerShell versions, runtime identifier,
  operating system, processor count, commit, and the runner image in CI.
- `configuration`: tiers, sample counts, tag count, scenarios and time budget.
- `fixtures`: one digest per fixture component and the commit id of each
  generated repository.
- `metrics`: for each metric whether it is available, how it was measured, and
  for peak memory its scope.
- `measurements`: one entry per operation with a `cold` and a `warm` group.
  Each group holds `wallSeconds` and `peakMemoryBytes` with `n`, `min`,
  `median`, `max`, `mean`, `mad`, `cv` and the raw `values`, plus `counters`.
- `failures`: measured commands that exited with an error.

A failed or skipped operation is recorded with its status and does not change
the exit code. The harness only exits with an error when it cannot do its own
work, for example when a fixture cannot be created.

### Metrics and their scope

| Metric        | Source                                                                     | Scope and limits                                                                                             |
| ------------- | -------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------ |
| Wall time     | Stopwatch around the process                                               | Includes process start. On Linux and macOS the process starts through `/usr/bin/time`.                       |
| Peak memory   | Windows: `GetProcessMemoryInfo`. Linux and macOS: `/usr/bin/time`          | Windows: the `luna` process only. Linux and macOS: the largest single process among `luna` and its children. |
| Git processes | `GIT_TRACE2_EVENT` pointed at a directory; Git writes one file per process | Every Git process, split into those Luna started and those Git started, by command.                          |
| OCI requests  | Access log of the local Zot registry                                       | Every HTTP request, by method, route and status.                                                             |

Peak memory values from different operating systems are not comparable. When
`/usr/bin/time` is missing, the result marks peak memory as unavailable and
carries on.

Counter names are stable:

- `git.processes.direct` and `git.direct.<command>`: Git processes that Luna
  started.
- `git.processes.total` and `git.command.<command>`: all Git processes,
  including those started by Git, such as `upload-pack` or a lazy `fetch`.
- `git.provider.requests`: `clone`, `fetch`, `ls-remote` and `push` processes.
- `oci.requests.total`, `oci.<METHOD>.<route>` and `oci.status.<code>`. Routes
  are `base`, `catalog`, `tags`, `manifests`, `blobs`, `uploads`, `referrers`
  and `other`.

All samples of a group should report the same counters. When they do not, the
group has `stable: false` and lists every sampled value under `unstable`.

## Read the comparison

`compare-results.mjs` prints Markdown, or appends it to the file named by
`--summary`, and writes its findings as JSON with `--report`. It exits with an
error only for a result file it cannot read or that does not match the schema.

**Counter scaling across tiers.** For each operation the comparison lines up
every counter across the measured tiers. A counter that grows with the number
of targets means the command does work per target. This is how the regression
in [issue #142](https://github.com/lunarisdigitalsolutions/lunapack/issues/142)
shows up, and it reads no clock, so a slow or noisy runner cannot hide it.
The section [Evidence](#evidence) shows the released 1.11.0 against 1.12.0.

**Counters against the committed baseline.**
`projects/cli/benchmarks/baseline-counters.json` holds the expected counters
that Luna determines itself (`git.direct.*`, `git.processes.direct`, `oci.*`),
plus `git.command.fetch` and `git.provider.requests`. They are compared exactly.
Other Git child processes are left out because their number belongs to Git,
not to Luna; the scaling report still covers them.

**Timings and memory against an earlier run.** Pass an earlier result with
`--previous`. Medians are compared only for the same runtime identifier and
only for groups with at least three samples. A change is named when it exceeds
both three median absolute deviations and ten percent. With one cold sample per
operation, cold timings are shown but never judged.

## Variance and sample counts

Every table row states its sample counts as `cold + warm`, the warm median
absolute deviation and the warm coefficient of variation. The deviation within
one run understates the difference between runs: in the measurements under
[Evidence](#evidence), two runs of the same binary disagreed on a quarter of
the warm medians. Treat a timing from a single run as an indication. Repeat
the run or use more samples (`-Samples 15`) before drawing a conclusion, and
prefer the counters whenever they answer the question.

## In CI

The `Run CLI benchmarks` step of `.github/workflows/cli-verify.yml` runs after
the sanity check:

- on pull requests for `linux-x64` only;
- on pushes to `main` for every built runtime identifier.

It uses the default tiers and sample counts with a time budget of 480 seconds
and a step timeout of 15 minutes. The step has `continue-on-error`, so a slow,
failed or cancelled benchmark leaves the job result alone.

Operations run from the smallest tier to the largest. When the budget is used
up, the remaining ones are recorded as `skipped`. Expect that on Windows
runners, where a full run did not fit into 480 seconds locally; the 1,000
tier is then partly missing from that result.

Each run uploads `cli-benchmark-<rid>` with the result and the comparison, and
appends the table to the job summary. A complete run on `main` is also stored in
the Actions cache under `cli-benchmark-<rid>-`. Later runs restore the newest
entry as their timing baseline; pull requests can read it because caches of the
default branch are visible to them. Without an entry the summary says that there
is no baseline.

## Refresh the counter baseline

Refresh the baseline in the same pull request that intentionally changes how
many Git processes or registry requests a command needs, or after a Zot or Git
update changes them:

```powershell
node projects/cli/benchmarks/compare-results.mjs `
  --results ./artifacts/cli-benchmark.json `
  --write-baseline projects/cli/benchmarks/baseline-counters.json
```

Use a full run with the default tiers and tag count, and explain the new numbers
in the pull request. The fixture digests in the baseline are checked by
`projects/cli/distribution/tests/cli-benchmarks.test.mjs`.

## Limits

- Git fixtures are local repositories reached over the `file` transport. Counts
  match what Luna would do against a remote; times do not include a network.
- `--version` cannot be measured truly cold, because the operating system has
  the executable cached after the first start. The first sample is taken in a
  new profile and is close to the warm samples.
- The `git-external` tier with 1,000 files fails on the current CLI with
  `External source snapshot enumeration exceeds its 67108864 byte limit`. The
  tree listing of that many files is longer than 65,536 characters, where the
  Git runner stops reading. The result records the failure and the baseline has
  no entry for that tier. This is a CLI defect, not a benchmark setting.
- `discover --versions` accepts at most 10, so discovery lists 10 of the 25 OCI
  tags. The registry still serves all 25.
- macOS support follows the `/usr/bin/time -l` output format and was not run
  locally. Windows and Linux were.
- Metrics that need instrumentation inside the CLI, such as time per phase, are
  out of reach for this harness. Issue #183 tracks them.

## Compatibility

Nothing changes for CLI users. The CLI, its schemas and its packages are the
same. The result format is internal: it is versioned so that CI can compare
runs, not published as a LunaPack contract.

## Evidence

The numbers below were measured on 2026-12-24 and are kept as the basis for
the report-only decision.

### Per-file fetches in Luna 1.11.0

A pack with an external Git source was planned with `luna install --dry-run`
against two paths of the public LunaPack repository over HTTPS, once with the
released Luna 1.11.0 and once with a build of commit `37d7271`, which contains
the fix for #142. Git processes were counted with `GIT_TRACE2_EVENT` and the
harness parser (`-ParseTrace2Directory`). Each cell is a single run on Windows
x64 with Git 2.56.1.

| Luna    | Files | Git fetches | Git processes | Started by Luna | Seconds |
| ------- | ----: | ----------: | ------------: | --------------: | ------: |
| 1.11.0  |    13 |          15 |            88 |              25 |    18.8 |
| 1.11.0  |    33 |          35 |           168 |              25 |    32.6 |
| 37d7271 |    13 |           3 |            44 |              30 |     7.5 |
| 37d7271 |    33 |           3 |            44 |              30 |     6.8 |

Luna 1.11.0 needs one fetch per file plus two; the fixed build needs three
whatever the number of files. The count of processes Luna starts itself is
constant in both versions, because the extra fetches are started by
`git ls-tree`. That is why the scaling report and the baseline include
`git.command.fetch` at any depth.

This comparison needed a remote. Luna 1.11.0 rejects the lazy fetch over the
`file` transport, so it fails on the local `git-external` fixture instead of
fetching per file. The scaling detector itself is covered by tests with
synthetic results in which the fetch count grows and the wall times do not.

### Counters and timings across repeated runs

The full default configuration was run twice on Windows x64 against the same
build, and once in an Ubuntu 24.04 container with Git 2.43.0 against the
released Luna 1.12.0 for `linux-x64`.

| Comparison                          | Counters                                  | Timings                                                       |
| ----------------------------------- | ----------------------------------------- | ------------------------------------------------------------- |
| Windows run 1 against Windows run 2 | Identical in all 88 groups; none unstable | 23 of 88 warm medians moved by more than 3 MAD and 10 percent |
| Windows against Linux               | All 44 baseline counter sets identical    | Not comparable                                                |
| Fixtures, Windows against Linux     | Same digests and Git commit ids           | Not applicable                                                |

The two Windows runs took 1,053 and 687 seconds; an earlier run on the same
machine took 518 seconds. The Linux run took 56 seconds. The median warm
coefficient of variation was 8.0 and 5.4 percent in the Windows runs, with
single operations at 84 and 60 percent. Two runs of one binary therefore
disagree on a quarter of the timings while agreeing on every counter.
