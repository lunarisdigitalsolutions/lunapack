# CLI performance benchmarks

Use this guide to run the Luna CLI benchmarks, read their report, and decide
whether a change made a command do more work. The benchmarks are report-only:
they never fail a build. [ADR-0122](../architecture/adr/0122-report-cli-benchmarks-before-gating-them.md)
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

### How the external Git source is reached

The `git-external` packs name their source as
`ssh://benchmark.invalid/git-external-<tier>`. The harness sets
`GIT_SSH_COMMAND` to a script it writes into the workspace. Instead of opening
a connection, the script runs `git upload-pack` on the matching fixture
repository. No SSH client, key, server or network is involved.

The reason is how the regression in
[issue #142](https://github.com/lunarisdigitalsolutions/lunapack/issues/142)
worked: `git ls-tree` asked Git for one missing object at a time, and Git
fetched each one on its own. Luna allows such a fetch only over HTTPS or SSH.
Over a plain local path Luna 1.11.0 fails with `transport 'file' not allowed`
instead of fetching per file, so a fixture reached that way cannot show the
regression. Over the stand-in it does; see [Evidence](#evidence).

The `git-catalog` scenario still uses a local path, because Luna reads a Git
catalog without such fetches.

### Order of the samples

Counters need one sample. Timings need several. The harness therefore works in
this order:

1. The cold sample of every operation, smallest tier first. Within a tier the
   Git and OCI operations come before the local ones.
2. Warm samples 1 to 3 of every operation below the largest tier, one sample
   per operation in turn.
3. Warm samples 1 to 3 of the largest tier.
4. The remaining warm samples of all operations.

When a time budget ends, the run stops wherever it is in that order. A timing
is judged from three samples on, and the largest tier costs more than all other
operations together, which is why it comes after the smaller tiers.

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
A full run took 80 seconds in a Linux container. On a 16-core Windows
workstation the same run did not fit into 480 seconds; earlier full runs there
took between 9 and 18 minutes. Most of the difference is the cost of starting
Git processes on Windows. Do not run the executable from a network or
bind-mounted file system: the same Linux run took 532 seconds with `luna` on a
Windows bind mount.

| Parameter  | Default         | Purpose                                     |
| ---------- | --------------- | ------------------------------------------- |
| `-Tiers`   | `10, 100, 1000` | Numbers of targets to generate fixtures for |
| `-Samples` | `5`             | Warm samples per operation                  |

| `-OciTags` | `25` | Tags published for the OCI pack |
| `-Scenarios` | All six | Scenarios to run |
| `-TimeBudgetSeconds` | `0` (no limit) | After this time no command starts and a running one is stopped |
| `-CommandTimeoutSeconds` | `600` | A command that runs longer is stopped and recorded as `timed-out` |
| `-Workspace` | A temporary path | Working directory; it is kept when you name one, and must not contain `'` |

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

- `finished`: `false` while the harness runs. The file is rewritten during the
  run, so a harness that is stopped from outside leaves the measurements it
  had, and operations it had not reached read as `skipped`.
- `environment`: Luna, Git, Zot and PowerShell versions, runtime identifier,
  operating system, processor count, commit, and the runner image in CI.
- `configuration`: tiers, sample counts, tag count, scenarios, time budget and
  command timeout.
- `fixtures`: one digest per fixture component and tier, and the commit id of
  each generated repository.
- `metrics`: for each metric whether it is available, how it was measured, and
  for peak memory its scope.
- `measurements`: one entry per operation with a `status`, a `budgetStop` note
  that is `null` for all but a command the time budget stopped, a `cold` and a
  `warm` group. Each group holds `wallSeconds` and `peakMemoryBytes` with `n`,
  `min`, `median`, `max`, `mean`, `mad`, `cv` and the raw `values`, plus
  `counters`.
- `failures`: one entry per failed operation with the `state` it failed in
  (`setup`, `cold`, `warm` or `harness`), the exit code, whether the command
  timed out, the end of its output, and the counters of the failed command.

| Status      | Meaning                                                                                   |
| ----------- | ----------------------------------------------------------------------------------------- |
| `completed` | Every requested sample was taken.                                                         |
| `partial`   | The cold sample was taken; the time budget ended before all warm samples were.            |
| `failed`    | A setup or measured command exited with an error. Samples taken before that are kept.     |
| `timed-out` | A command ran into the command timeout and was stopped together with its child processes. |
| `skipped`   | The time budget ended before the cold sample.                                             |

A command that the time budget stops is not a failure: its sample is dropped
and the operation stays `partial` or `skipped`. Only the command timeout makes
an operation `timed-out`, so keep it well below the time budget. A command that
hangs when less than the command timeout is left of the budget therefore ends
by the budget. To keep that visible, the operation records in `budgetStop`
which command the budget stopped (`setup`, `cold` or `warm`) and after how
many seconds, and the summary lists it as stopped by the time budget while
running. At most one operation of a run has this note.

For a failed operation the log gets one line: what happened and the line of
output that names the error. The output itself is only in the result file. It
is not trusted: a GitHub runner acts on `::name::` at the start of a log line
and on `##[name]` anywhere in one, so the harness and the comparison take line
breaks and both markers out of everything they log that they did not write.

No status changes the exit code. The harness only exits with an error when it
cannot do its own work, for example when a fixture cannot be created, and it
still writes the result first. A write of the result that fails during the
run, for example because a scanner holds the file, is skipped with a warning
and made up for by the next one. Only the last write is retried and, when it
still fails, ends the harness with an error.

### Metrics and their scope

| Metric        | Source                                                                     | Scope and limits                                                                                             |
| ------------- | -------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------ |
| Wall time     | Stopwatch around the process                                               | Includes process start. On Linux and macOS the process starts through `/usr/bin/time`.                       |
| Peak memory   | Windows: `GetProcessMemoryInfo`. Linux and macOS: `/usr/bin/time`          | Windows: the `luna` process only. Linux and macOS: the largest single process among `luna` and its children. |
| Git processes | `GIT_TRACE2_EVENT` pointed at a directory; Git writes one file per process | Every Git process, split into those Luna started and those Git started, by command.                          |
| OCI requests  | Access log of the local Zot registry, for the `oci-tags` operations        | Every HTTP request, by method, route and status.                                                             |

Peak memory values from different operating systems are not comparable. When
`/usr/bin/time` is missing, the result marks peak memory as unavailable and
carries on.

Counter names are stable:

- `git.processes.direct` and `git.direct.<command>`: Git processes that Luna
  started.
- `git.processes.total` and `git.command.<command>`: all Git processes,
  including those started by Git, such as `upload-pack` or a lazy `fetch`.
- `git.provider.requests`: `fetch` and `ls-remote` processes, the two Git
  commands with which Luna reaches a provider.
- `oci.requests.total`, `oci.<METHOD>.<route>` and `oci.status.<code>`. Routes
  are `base`, `catalog`, `tags`, `manifests`, `blobs`, `uploads`, `referrers`
  and `other`.

All samples of a group should report the same counters. When they do not, the
group has `stable: false` and lists every sampled value under `unstable`.

Zot writes a request to its log after answering it. The harness sends two
marker requests before and two after each OCI command and waits until the
second of each pair appears in the log, so that the lines in between belong to
that command. The first marker of a pair only buys time: a line that Zot was
still writing when it answered has one more request to land. Like the CLI,
the marker client accepts only a certificate that chains to the root generated
for this registry.

## Read the comparison

`compare-results.mjs` prints Markdown, or appends it to the file named by
`--summary`, and writes its findings as JSON with `--report`. It exits with an
error only for a result file it cannot read or that does not match the schema.
Text from the result file, such as command output or the versions of an
earlier run, is escaped before it goes into the summary.

The summary starts with **Findings**: a short list of what needs a reader, or
the statement that there is nothing, which names how many operations were
measured and compared. A report is never called clean for lack of data: when
no operation has a cold sample, when no counter was compared with the
baseline, or when baseline operations are missing from a run whose tiers and
scenarios cover them, that is a finding of its own. The sections behind it are:

**New failures.** Operations that failed or timed out and are not listed in
`projects/cli/benchmarks/expected-failures.json`. Each row shows the outcome,
the line of output that names the error, and the Git and registry counters of
the failed command, with those above the baseline called out. A command that
fails _because_ it does too much work is therefore visible as such: Luna 1.11.0
at a tier it cannot finish shows up here with hundreds of fetches against a
baseline of 2.

**Expected failures.** Operations the list names, with the recorded reason.
An entry whose operation passes is reported so that it gets removed.

**Counter scaling across tiers.** For each operation the comparison lines up
every counter across the measured tiers. A counter that grows with the number
of targets means the command does work per target. This is how the regression
in issue #142 shows up, and it reads no clock, so a slow or noisy runner cannot
hide it. The counters of a failed command are included and its tier is marked
with `*`; they are a lower bound, because the command stopped early.

**Counters against the committed baseline.**
`projects/cli/benchmarks/baseline-counters.json` holds the expected counters
that Luna determines itself (`git.direct.*`, `git.processes.direct`, `oci.*`),
plus `git.command.fetch` and `git.provider.requests`. They are compared exactly.
Other Git child processes are left out because their number belongs to Git,
not to Luna; the scaling report still covers them. The section counts baseline
operations that failed, that the time budget skipped, that are not part of
the run's configuration, and that are missing although the configuration
covers them as four separate numbers. The last group is named operation by
operation: either the harness no longer runs them or the baseline is out of
date. Fixture digests are compared
for the components both sides have, so a run with other tiers does not report a
difference.

**Timings and memory against an earlier run.** Pass an earlier result with
`--previous`. Medians are compared only for the same runtime identifier and
only for groups with at least three samples. A change is named when it exceeds
both three median absolute deviations and ten percent.

Cold timings are shown but never judged, because there is one cold sample per
operation. A second cold sample would need a new profile, new caches and the
whole setup again for every operation, which is most of the cost of a run. The
cold path is covered by its counters instead: they are exact with one sample.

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

It uses the default tiers and sample counts with a time budget of 480 seconds,
a command timeout of 120 seconds and a step timeout of 12 minutes. The step
has `continue-on-error`, so a slow or failed benchmark leaves the job result
alone.

`continue-on-error` does not cover the timeout of the job. The job timeout is
therefore 60 minutes: the 45 minutes that build and sanity had before, plus
the benchmark step. The harness stops itself at the time budget, four minutes
before the step would be cut off, and those four minutes are for the report,
the upload and the cleanup. A test checks both margins. The budget also bounds
the Git commands that build the fixtures and shortens the wait for the registry
to answer. The download of the Zot binary by `Start-LocalOciRegistry.ps1` is
the one part without a bound of its own; a download that stalls ends with the
step timeout. Should the step be cut
off anyway, the report and upload steps inside the action may not run. The
result the harness had written is then lost with the runner, and the job
continues.

### What a run costs

| Run                            | Expected time of the benchmark step                              |
| ------------------------------ | ---------------------------------------------------------------- |
| Pull request, `linux-x64`      | About 2 minutes expected: 80 seconds in a local Linux container  |
| Push to `main`, Linux          | The same                                                         |
| Push to `main`, Windows, macOS | Up to the time budget of 8 minutes plus about a minute around it |
| Any run, worst case            | 12 minutes, the step timeout                                     |

The preview release waits for the slowest build job, so a push to `main` can
publish up to 12 minutes later than it would without benchmarks. The benchmark
step downloads the pinned Zot binary a second time: the sanity check removes
its own copy when it ends, and sharing it would mean changing the sanity
check.

The Linux figure comes from a local container with 16 processors. No run on a
hosted runner has been measured yet; the first runs on `main` will show the
real numbers in their summaries (`… s in total`).

### What a slow runner still measures

A Windows workstation run with the CI settings ended at 480 seconds with:

- the cold sample and all counters of all 47 operations, taken after 289
  seconds, of which 109 went into fixtures, registry start and publishing;
- 4 of 5 warm samples for the 36 operations below the largest tier;
- 3 warm samples for 7 operations of the largest tier and 4 for one;
- no skipped operation, and the three failures of the largest `git-external`
  tier that were expected until
  [issue #203](https://github.com/lunarisdigitalsolutions/lunapack/issues/203)
  was fixed.

An earlier attempt on the same machine needed 354 seconds for the cold samples
alone. A slower runner therefore loses warm samples first, down to none, and
its timings are then shown but not judged. Only when the cold samples do not
fit either are operations skipped, starting with the `local-catalog` operations
of the largest tier, which have no provider counters. The summary states how
many operations were skipped and how many have fewer warm samples, apart from
failures.

### What triggers a run

- A pull request runs the benchmarks when it changes the CLI, the harness, the
  benchmark action or the registry scripts (`.github/workflows/cli-pr.yml`).
- A push to `main` runs them only when it changes `projects/cli/**`
  (`.github/workflows/cli.yml`). A change to
  `scripts/Measure-CliPerformance.ps1` or the action alone does not refresh the
  timing baseline on `main`; the next CLI change does.
- A tag push builds the release without benchmarks.

Each run uploads `cli-benchmark-<rid>` with the result and the comparison, and
appends the summary to the job summary. A run on `main` whose harness exited
without error is also stored in the Actions cache under `cli-benchmark-<rid>-`.
Later runs restore the newest entry as their timing baseline; pull requests can
read it because caches of the default branch are visible to them. Without an
entry the summary says that there is no baseline.

## Refresh the counter baseline

Refresh the baseline in the same pull request that intentionally changes how
many Git processes or registry requests a command needs, or after a Zot or Git
update changes them:

```powershell
./build.ps1
./scripts/Measure-CliPerformance.ps1 `
  -LunaPath ./publish/luna.exe `
  -ResultPath ./artifacts/cli-benchmark.json
node projects/cli/benchmarks/compare-results.mjs `
  --results ./artifacts/cli-benchmark.json `
  --write-baseline projects/cli/benchmarks/baseline-counters.json
```

Use a run with the default tiers and tag count and without a time budget, as
shown, so that every operation has cold and warm counters, and explain the new
numbers in the pull request. Until the pull request for issue #203 a run
without a time budget stopped with `Value was either too large or too small
for an Int32` when it started the registry for `oci-tags`; a run with
`-TimeBudgetSeconds` was not affected. Check before you commit that every
operation has cold and warm counters. The fixture digests in the baseline are
checked by `projects/cli/distribution/tests/cli-benchmarks.test.mjs`.

`source` in the baseline records the run the counters were taken from: the
Luna, Git and Zot versions, the runtime identifier, and a commit.
`--write-baseline` copies it from the result, and nothing compares it.
`commit` is the value of `GITHUB_SHA`, otherwise the `HEAD` of the checkout
that holds the harness script, and `null` when there is neither; the baseline
of the released Luna 1.12.0 had `null`. A baseline refreshed in a pull request
names a commit of that branch, in `commit` and in the build metadata of
`lunaVersion`. After a squash merge that commit is not part of `main`; it
stays reachable through the pull request. Do not edit `source` by hand, for
example to `null` or to a commit on `main`: the counters were not measured
there.

An operation that fails has no baseline entry. When a failure is a known CLI
defect, add it to `projects/cli/benchmarks/expected-failures.json` with the
reason, the tracking issue, and in `match` a piece of the error message. The
entry then covers that error only: the same operation failing with another
message or running into the command timeout is still a new failure. `match`,
`measurement` and `reason` are required: the comparison rejects a file with an
entry that lacks one of them, because an entry without `match` would cover
every failure of its operation. Remove the
entry when the summary reports that the operation passes. The list is empty
at present: its last entries covered the three `git-external` operations of
the 1,000 tier until
[issue #203](https://github.com/lunarisdigitalsolutions/lunapack/issues/203)
was fixed. Anything that fails stays a new failure in every report until it is
fixed.

## Limits

- The Git catalog is a local repository reached over the `file` transport, and
  the external Git sources are reached over the stand-in for SSH described
  above. Times do not include a network. Counts are those of local Git: the
  stand-in speaks Git protocol version 0, because Git asks only an OpenSSH
  client to forward the protocol version, and a hosted remote over HTTPS adds
  helper processes. Absolute counts therefore differ from a real remote. What
  carries over is whether a count grows with the number of files.
- The stand-in works because Luna passes `GIT_SSH_COMMAND` on to Git for the
  commands measured here. `luna doctor` replaces it and removes the Git trace
  variables, so it cannot be measured this way.
- `--version` cannot be measured truly cold, because the operating system has
  the executable cached after the first start. The first sample is taken in a
  new profile and is close to the warm samples.
- `discover --versions` accepts at most 10, so discovery lists 10 of the 25 OCI
  tags. The registry still serves all 25.
- macOS support follows the `/usr/bin/time -l` output format and was not run
  locally. Windows and Linux were.
- A command stopped by a timeout leaves its Git child processes to be stopped
  with it; their trace files can be incomplete, so the counters of a timed-out
  command are a lower bound.
- Metrics that need instrumentation inside the CLI, such as time per phase, are
  out of reach for this harness. Issue #183 tracks them.

## Compatibility

Nothing changes for CLI users. The CLI, its schemas and its packages are the
same. The result format is internal: it is versioned so that CI can compare
runs, not published as a LunaPack contract.

## Evidence

The numbers below were measured on 2026-12-24 and are kept as the basis for
the report-only decision.

### Per-file fetches in Luna 1.11.0 against the local fixtures

The harness ran the `git-external` scenario against the released Luna 1.11.0
and 1.12.0 for `linux-x64` in an Ubuntu 24.04 container with Git 2.43.0. The
rows are the cold sample of `install`; `install --dry-run` reports the same
counters.

| Luna   | Files | Git fetches | Git processes | Started by Luna | Seconds | Outcome               |
| ------ | ----: | ----------: | ------------: | --------------: | ------: | --------------------- |
| 1.11.0 |    10 |          11 |            62 |              17 |    0.28 | Completed             |
| 1.11.0 |   100 |         101 |           422 |              17 |    2.31 | Completed             |
| 1.11.0 | 1,000 |       1,001 |         4,016 |              11 |         | Failed, counters kept |
| 1.12.0 |    10 |           2 |            28 |              20 |    0.14 | Completed             |
| 1.12.0 |   100 |           2 |            28 |              20 |    0.19 | Completed             |
| 1.12.0 | 1,000 |           1 |            16 |              11 |         | Failed, issue #203    |

Luna 1.11.0 needs one fetch per file plus one; 1.12.0 needs two whatever the
number of files. The count of processes Luna starts itself is constant in both
versions, because the extra fetches are started by `git ls-tree`. That is why
the scaling report and the baseline include `git.command.fetch` at any depth.

Luna 1.10.0 to 1.12.0 fail at 1,000 files because of
[issue #203](https://github.com/lunarisdigitalsolutions/lunapack/issues/203):
the file listing of an external source was cut off after 65,536 characters,
for this fixture at about 771 files. A build with the fix, measured the same
way, completes the 1,000 tier with the counters of the smaller tiers: 2
fetches, 28 Git processes, 20 of them started by Luna, and a cold install of
0.53 seconds.

For 1.11.0 the comparison reports, without reading a timing:

- under Findings, that requests or processes grow with the number of targets
  in `git-external/install-dry-run` and `git-external/install`;
- in the scaling table, `git.command.fetch` with the values 11, 101, 1001 for
  the tiers 10, 100, 1000\*, where \* marks the failed tier;
- 48 counters that differ from the baseline, among them `git.command.fetch`
  2 against 11 and 2 against 101;
- under New failures, `git-external/t1000/audit`, whose install ran into the
  command timeout of 120 seconds.

The same binary on Windows x64 with Git 2.56.1 reported the same counters for
the tiers 10 and 100 (11 and 101 fetches, 62 and 422 processes), with cold
installs of 7.8 and 49.5 seconds.

A second run of 1.11.0 with a command timeout of one second shows a regression
that makes a command fail. Both `git-external/t100` installs were stopped and
appear under New failures with 47 and 45 fetches against a baseline of 2.

Before the fixtures used the stand-in for SSH, the same difference had been
measured by hand against two paths of the public LunaPack repository over
HTTPS, outside the harness: 15 and 35 fetches for 13 and 33 files with 1.11.0,
and 3 for both with a build that contains the fix.

### What is covered by constructed data only

The tests in `projects/cli/distribution/tests/cli-benchmarks.test.mjs` use
constructed results for what no released binary shows: a fetch count that
grows while the wall times do not, a failed tier whose counters stop early,
the separation of new, expected and budget-related outcomes, and escaping.

### Counters across platforms and timings across repeated runs

| Comparison                                   | Counters                                  | Timings                                                       |
| -------------------------------------------- | ----------------------------------------- | ------------------------------------------------------------- |
| Windows x64 against the Linux baseline       | All 44 baseline counter sets identical    | Not comparable                                                |
| Fixtures, Windows against Linux              | Same digests and Git commit ids           | Not applicable                                                |
| Windows run 1 against Windows run 2, earlier | Identical in all 88 groups; none unstable | 23 of 88 warm medians moved by more than 3 MAD and 10 percent |

The first two rows are from the current harness and the released Luna 1.12.0:
the Windows run with the CI settings matched the Linux run in every counter.
The committed baseline has since been refreshed from a Linux run, in the same
container, of a build with the fix for issue #203. Its 44 earlier counter sets
did not change, and the three `git-external` operations of the 1,000 tier
were added. A Windows x64 run of the `git-external` scenario with that build
matched all nine of its counter sets. A full Windows x64 run without a time
budget, which the harness can start since the same pull request, completed all
47 operations in 431 seconds and matched the refreshed baseline in all 47
counter sets and 482 counters. The last row was measured with the first
version of the harness, which reached the external sources over the `file`
transport. Those two Windows runs took 1,053 and 687 seconds, and the median
warm coefficient of variation was 8.0 and 5.4 percent, with single operations
at 84 and 60 percent. Two runs of one binary therefore disagreed on a quarter
of the timings while agreeing on every counter.

### Hung commands and a stopped harness

- A stand-in for `luna` that answers `--version` and hangs on every other
  command: with a command timeout of 3 seconds, the harness stopped each
  command, recorded four operations as `timed-out`, wrote a finished result and
  exited with zero after 22 seconds. No child process was left behind.
- The harness process killed from outside after 45 seconds: the result file
  held 14 operations with their cold samples and 9 as `skipped`, with
  `finished: false`, and the comparison reported on it.
- A registry marker request that failed during a Windows run stopped that run
  at 379 seconds. The result was still written, with every cold sample and the
  harness error. The marker now opens a new connection each time and is
  retried, and such an error fails one operation instead of the run.
