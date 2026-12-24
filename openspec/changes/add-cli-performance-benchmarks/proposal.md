# Proposal

## Why

Issue #142 turned ordinary installs from external Git sources into timeouts:
Luna fetched one blob per file. Functional tests passed, and the sanity timing
budgets from ADR-0114 only measure one small pack over the network. Nothing
measures how the CLI scales with the number of targets, and nothing counts the
Git processes or registry requests a command causes.

## What Changes

- Add `scripts/Measure-CliPerformance.ps1`. It generates deterministic local,
  composite, Git and OCI fixtures and measures the published native CLI for
  startup, discovery, install, dry-run and audit.
- Record wall time, peak memory, Git process counts and OCI requests, with cold
  and warm samples kept apart, in a versioned JSON result.
- Add `projects/cli/benchmarks/compare-results.mjs`. It reports operations
  that newly fail, counter scaling across fixture tiers, counters against a
  committed baseline, and timings against the latest result from `main`.
- Run both after the sanity check in CLI verification, on `linux-x64` for pull
  requests and on every runtime identifier for pushes to `main`. Publish the
  JSON as an artifact and a table in the job summary.
- Keep every result report-only. Document when a metric may become a gate.

The CLI itself does not change. Metrics that need instrumentation inside the
CLI belong to issue #183.

## Capabilities

### New Capabilities

- `cli-performance-benchmarks`: Repeatable CLI measurements, their result
  format, and report-only comparisons in CI.

### Modified Capabilities

None. `provider-isolated-cli-sanity` keeps its commands, budgets and gates.

## Impact

Affected documentation is internal: a new ADR, the performance benchmark guide
under `docs/internal/development`, and a pointer from the testing strategy.
No product or developer documentation changes, because CLI behavior, schemas
and published packages stay the same. Verification of `linux-x64` takes longer
by the duration of one benchmark run; the other runtime identifiers only pay
that on `main`.
