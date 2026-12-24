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
- **THEN** the harness records the failure in the result, measures the remaining
  operations, and does not change its own exit code

#### Scenario: Stop starting operations after the time budget

- **WHEN** a time budget is set and used up
- **THEN** the remaining operations are recorded as skipped and the result is
  still written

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

#### Scenario: Accept constant counters

- **WHEN** every counter of an operation is equal at all tiers
- **THEN** the comparison reports no scaling finding for that operation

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
