# Spec Delta

## ADDED Requirements

### Requirement: Generate deterministic benchmark fixtures

The benchmark harness SHALL generate its fixtures at run time from fixed rules,
without random input and without committing them as packs. The result SHALL
record a digest for each fixture component and the commit id of each generated
Git repository.

#### Scenario: Repeat fixture generation

- **WHEN** fixtures are generated twice with the same tiers and tag count
- **THEN** both runs report the same component digests and Git commit ids

#### Scenario: Compare fixtures across platforms

- **WHEN** fixtures are generated on another supported operating system
- **THEN** their component digests match the committed baseline

### Requirement: Cover tiers, composites and OCI tags

The fixtures SHALL contain a local catalog, a Git catalog and an external Git
source for each requested tier, with 10, 100 and 1,000 targets by default. They
SHALL contain a composite pack whose children repeat shared dependencies, and
one OCI pack published under the requested number of tags, 25 by default.

#### Scenario: Let Git fetch missing objects from an external source

- **WHEN** a command makes Git fetch a missing object from an external Git
  source fixture on its own
- **THEN** the fetch succeeds over a local stand-in for the SSH transport and
  is counted, without a server, a network or a change to the CLI

#### Scenario: Generate the default fixtures

- **WHEN** the harness runs without tier or tag options
- **THEN** it measures packs with 10, 100 and 1,000 targets, the composite, and
  an OCI pack with 25 tags

### Requirement: Measure each command in isolated state

The harness SHALL measure the published native executable for startup,
discovery, search, install, install dry-run and audit. Each measured operation
SHALL use its own profile, home, cache, temporary directory and workspace. Cold
samples SHALL be the first run of the command in that state, and warm samples
SHALL repeat it there. Cold and warm samples SHALL be recorded separately.

#### Scenario: Record a cold and a warm install

- **WHEN** the harness measures `install` for a tier
- **THEN** the result holds one group of cold samples and one group of warm
  samples, each with its own sample count

#### Scenario: Continue after a failed command

- **WHEN** a measured command exits with a non-zero code
- **THEN** the harness records the failure with the exit code, the output and
  the counters of the failed command, measures the remaining operations, and
  does not change its own exit code

### Requirement: Take the samples that counters need first

The harness SHALL take the cold sample of every operation before any warm
sample, and SHALL then take warm samples one per operation in turn. It SHALL
bound every command by a command timeout and by the remaining time budget, and
SHALL rewrite the result file while it runs.

#### Scenario: Stop a command that hangs

- **WHEN** a command runs longer than the command timeout
- **THEN** the harness stops it and its child processes, records the operation
  as timed out with the counters collected so far, and measures the remaining
  operations

#### Scenario: Keep the counters when the time budget ends

- **WHEN** a time budget is set and ends during the warm samples
- **THEN** every operation has its cold sample and counters, the operations
  with fewer warm samples than requested are recorded as partial, and no
  failure is recorded for the command the budget stopped

#### Scenario: Note the command that the time budget stopped

- **WHEN** the time budget ends while a command is running
- **THEN** the operation records which command was stopped and after how many
  seconds, and the summary lists the operation as stopped by the time budget

#### Scenario: Skip operations after the time budget

- **WHEN** a time budget ends before an operation has a cold sample
- **THEN** the operation is recorded as skipped, apart from failed ones, and
  the result is still written

#### Scenario: Leave a result when the harness is stopped

- **WHEN** the harness is stopped from outside while it measures
- **THEN** the result file holds the measurements taken so far and is marked
  as not finished

### Requirement: Record timings and memory with their variance

For every sample group the harness SHALL record wall time and peak memory with
sample count, minimum, median, maximum, mean, median absolute deviation and
coefficient of variation, and the raw values. The result SHALL state the scope
of the peak memory value.

#### Scenario: Publish variance with a timing

- **WHEN** an operation is measured with five warm samples
- **THEN** its warm group reports five values, their median, their median
  absolute deviation and their coefficient of variation

### Requirement: Count subprocesses and provider requests from outside the CLI

The harness SHALL count Git processes by command and by whether Luna or Git
started them, and OCI registry requests by method, route and status. It SHALL
obtain every metric only by observing the CLI from outside. A metric that
cannot be obtained that way SHALL be marked unavailable with a reason.

#### Scenario: Count Git fetches of an install

- **WHEN** an install from an external Git source is measured
- **THEN** the result lists how many Git processes ran, how many of them Luna
  started, and how many were fetches

#### Scenario: Report an unavailable metric

- **WHEN** peak memory cannot be measured on the host
- **THEN** the result marks the metric unavailable with the reason and still
  contains the other metrics

#### Scenario: Flag counters that differ between samples

- **WHEN** two samples of the same group report different values for a counter
- **THEN** the group is marked unstable and lists every sampled value

### Requirement: Write a versioned machine-readable result

The harness SHALL write one JSON document with `schemaVersion` 1 that follows
`projects/cli/benchmarks/results.schema.json`. The document SHALL record the
Luna, Git, Zot and PowerShell versions, the runtime identifier, operating
system, processor count, commit, and the runner image when one is known,
together with the tiers, sample counts and scenarios that were run.

#### Scenario: Validate a result

- **WHEN** a result file is passed to the comparison
- **THEN** a file that does not match the schema is rejected with the violated
  rules

### Requirement: Detect per-target work from counters

The comparison SHALL compare each counter of the same operation across the
measured tiers and SHALL report every counter that changes with the tier,
together with its values and its growth per added target. This report SHALL NOT
use any timing.

#### Scenario: Detect one fetch per file

- **WHEN** the number of Git fetches of an install grows from tier 10 to tier
  100 and tier 1,000
- **THEN** the comparison reports the counter as growing, whatever the measured
  wall times are

#### Scenario: Detect per-target work in commands that fail

- **WHEN** an install fails or times out at a larger tier after starting more
  Git fetches than at a smaller tier
- **THEN** the comparison reports the counter as growing and marks the tiers
  whose command failed

#### Scenario: Accept constant counters

- **WHEN** every counter of an operation is equal at all tiers
- **THEN** the comparison reports no scaling finding for that operation

### Requirement: Name operations that newly fail

The comparison SHALL report every failed or timed out operation that is not in
the committed list of expected failures as a finding of its own, apart from
operations that were skipped or sampled less because the time budget ended. For
such an operation it SHALL show the line of output that names the error and the
counters of the failed command that exceed the baseline.

#### Scenario: Report a baseline operation that fails

- **WHEN** an operation with baseline counters exits with an error
- **THEN** the summary lists it under new failures with its error and with the
  counters of the failed command that are above the baseline

### Requirement: Keep known defects apart

The comparison SHALL list each expected failure with its recorded reason. An
entry SHALL cover only a failure whose output contains the text the entry
names and that did not time out. The comparison SHALL reject a list with an
entry that names no operation, reason or text to match. An expected failure
that passes SHALL be reported so that its entry gets removed.

#### Scenario: Keep a known defect apart

- **WHEN** an operation listed as an expected failure fails with the named
  error
- **THEN** the summary lists it under expected failures with the recorded
  reason and does not count it as a new failure

#### Scenario: Notice a different failure of the same operation

- **WHEN** an operation listed as an expected failure times out or fails with
  another error
- **THEN** the summary lists it under new failures

#### Scenario: Reject an entry that would cover every failure

- **WHEN** an entry of the expected failures has no text to match
- **THEN** the comparison rejects the list instead of treating every failure
  of that operation as expected

### Requirement: Do not call a report without data clean

The comparison SHALL state that there are no findings only for what it
checked, and SHALL name how many operations were measured and compared. It
SHALL report as findings of their own that no operation has a cold sample,
that no counter was compared with the committed baseline, and that baseline
operations are missing from a result whose tiers and scenarios cover them.

#### Scenario: Report a run that measured nothing

- **WHEN** every operation of a result is skipped
- **THEN** the summary names that as a finding and does not state that
  nothing differs from the baseline

#### Scenario: Report operations the harness no longer runs

- **WHEN** the committed baseline holds operations of a scenario and tier that
  the run covers, and the result does not contain them
- **THEN** the summary names the missing operations as a finding

#### Scenario: Accept a reduced run

- **WHEN** a run is limited to some tiers or scenarios
- **THEN** baseline operations outside that selection are counted as not part
  of the run and are not a finding

### Requirement: Treat result content as untrusted text

The comparison SHALL escape Markdown and HTML in every string it copies from a
result file into the summary, and SHALL remove control characters, because
command output and an earlier result restored from a cache are not trusted.

#### Scenario: Render command output that contains markup

- **WHEN** a failure message contains HTML, Markdown or terminal escape
  sequences
- **THEN** the summary shows them as text

### Requirement: Keep command output out of the step log

The harness and the comparison SHALL log text they did not write, such as
command output or an error that quotes a result file, as single lines that
cannot start with `::` and do not contain `##[`, because a runner reads both
as workflow commands. The result file SHALL keep the output unchanged.

#### Scenario: Log a failed command that prints workflow commands

- **WHEN** a command fails after printing lines that start with `::` or
  contain `##[`
- **THEN** the log names the failure in one line without either marker, and
  the result file holds the output as it was printed

### Requirement: Compare results with baselines

The comparison SHALL compare the counters that Luna determines, and the number
of Git fetches, exactly with the committed counter baseline. It SHALL compare
median wall time and peak memory with an earlier result for the same runtime
identifier when one is available, and SHALL state that there is no baseline
otherwise. A timing or memory change SHALL be named only when it exceeds three
median absolute deviations and ten percent, and only for groups with at least
three samples.

#### Scenario: Report a counter regression

- **WHEN** an operation causes more Git fetches than the committed baseline
- **THEN** the comparison lists the operation, counter, baseline value and
  current value

#### Scenario: Run without an earlier result

- **WHEN** no earlier result can be obtained
- **THEN** the summary says that there is no timing baseline and still reports
  the current values and counter comparisons

### Requirement: Publish benchmarks in CI without gating

CLI verification SHALL run the benchmarks after the sanity check for
`linux-x64` on pull requests and for every built runtime identifier on pushes
to `main`. It SHALL upload the result and the comparison as an artifact and
append a summary table with sample counts and variance to the job summary.
Neither a measured value, a comparison finding, nor a failure of the benchmark
tooling SHALL fail the job.

#### Scenario: Benchmark a pull request

- **WHEN** a pull request builds `linux-x64` and `win-x64`
- **THEN** only the `linux-x64` job runs the benchmarks

#### Scenario: Keep the job green after a regression

- **WHEN** the comparison reports a growing counter or a slower median
- **THEN** the finding appears in the job summary and artifact, and the job
  result is unchanged

### Requirement: Keep the benchmark step clear of timeouts

The harness SHALL stop itself at least three minutes before the timeout of its
step. The job timeout SHALL leave the build and sanity steps the time they had
without the benchmark step, because `continue-on-error` does not protect a job
from its own timeout.

#### Scenario: Finish on a slow runner

- **WHEN** a runner is too slow to take every sample within the time budget
- **THEN** the harness ends at the budget, the summary and artifact are
  published with the samples taken, and the job continues
