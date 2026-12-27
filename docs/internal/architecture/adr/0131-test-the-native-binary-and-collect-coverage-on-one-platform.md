---
status: accepted
date: 2026-12-27
decision-makers: LunaPack maintainers
---

# Test the native binary and collect coverage on one platform

## Context and Problem Statement

[ADR-0061](0061-separate-release-builds-from-instrumented-tests.md) runs every
test in an instrumented Debug build. The process tests therefore always ran the
managed CLI, although consumers get the Native AOT binary. Trimming removed
members that pack templates read by reflection. No test failed, and every
release since 1.0.0 rendered `{{ date.now.year }}` as empty text.

Instrumentation also adds more than half to the time of the process tests. All
five platforms collected coverage, but each report only appears in the summary of
its job.

## Considered Options

- Keep coverage on every platform and add a second, native run.
- Collect coverage on Linux x64 only and test the native binary elsewhere.
- Stop collecting coverage in CI.

## Decision Outcome

Chosen option: "Collect coverage on Linux x64 only and test the native binary
elsewhere", because each platform then tests what consumers run on it, and one
report is enough to review uncovered code.

Linux x64 keeps the Debug build, coverage, and the managed CLI. It then runs the
tests of the category `NativeBuild` against its published binary. The other
platforms run the Release test build without coverage, and all their process
tests start the published binary. The build job publishes that binary before the
tests anyway.

### Consequences

- Good, because a difference between the managed and the native build can fail a
  test: every process test runs the binary on four platforms, and the
  `NativeBuild` tests run it on Linux x64.
- Good, because four platforms no longer build a second time or run
  instrumented code.
- Bad, because the reports no longer show code that runs only on Windows or
  macOS as covered.
- Bad, because the test runs of the platforms are no longer identical.

### Confirmation

The log of each integration test run states which CLI it started. The workflow
contract tests check which platform collects coverage.

## More Information

- This decision changes the platforms of ADR-0061. Its separation of Release and
  Debug builds still applies where coverage is collected.
- [Testing strategy](../../development/testing-strategy.md)
