# Design

## Context

See `proposal.md` for motivation and
`docs/internal/architecture/adr/0122-report-cli-benchmarks-before-gating-them.md`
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

### Reach external Git sources over a stand-in for SSH

Luna allows Git to fetch missing objects on its own only over HTTPS or SSH. The
per-file fetches of issue #142 were such fetches, so a fixture reached over the
`file` transport cannot reproduce them: Luna 1.11.0 fails there instead. The
external source fixtures therefore use `ssh://` URLs, and the harness sets
`GIT_SSH_COMMAND` to a script that runs `git upload-pack` on the fixture
repository. Luna's own transport rules stay as they are, and no server, key or
network is involved.

### Give every measured command its own state

Each operation gets a new profile, home, cache, temporary directory and
workspace. A cold sample is the first run of the command there, after untimed
setup only. Warm samples repeat the command in the same profile; `install`
gets a fresh workspace each time so that only the caches are warm.

### Take the samples that counters need first

Counters need one sample, timings several. The harness takes the cold sample of
every operation first and then one warm sample per operation in turn. A time
budget that ends early therefore costs warm samples everywhere instead of whole
tiers. Each command is bounded by a command timeout and by the remaining
budget, and the result file is rewritten during the run, so neither a hung
command nor a stopped harness leaves the step without a result.

### Keep the evidence of a failed command

A command that fails still left its trace files and registry log lines. The
harness records its counters, and the comparison includes them in the scaling
report and names every failure that is not in
`projects/cli/benchmarks/expected-failures.json`. Without this, per-target work
that makes a command fail would show up as a missing row.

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
- The stand-in for SSH speaks Git protocol version 0, because Git only asks an
  OpenSSH client to forward the protocol version. Absolute counts can differ
  from a hosted remote; whether a count grows with the tier does not.
- A runner too slow for the time budget yields fewer warm samples, down to
  none. Its timings are then shown but not judged.
- The harness and the Zot marker request add a little time around each command,
  not to the measured interval.
- Peak memory has a different scope on Windows than on Linux and macOS. The
  result names the scope, and values are only compared within one platform.
