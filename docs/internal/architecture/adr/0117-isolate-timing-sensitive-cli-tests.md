---
status: accepted
date: 2026-12-05
decision-makers: LunaPack maintainers
---

# Isolate timing-sensitive CLI tests in CI

## Context and Problem Statement

[ADR-0116](0116-run-cli-test-projects-concurrently.md) made test projects
concurrent. TUnit's `[NotInParallel]` only isolates a test within its project.
Windows cancellation and Intel macOS hook startup missed their existing
deadlines when other projects ran alongside them.

## Considered Options

- Run all test projects sequentially again.
- Run timing-sensitive tests separately after the concurrent batch.

## Decision Outcome

Keep the solution test run at `--max-parallel-test-modules 3`. CI excludes
`IsolatedProcess` tests from that batch, then runs them one project at a time
using the same Debug binaries. Keep TUnit's within-project constraints and the
existing test assertions. Local scripts run the full solution concurrently by
default and run explicitly selected projects in order.

Each CI host keeps its own timeout and minimum test count. Separate TRX and
Cobertura files from both phases contribute to the reports. An earlier failure
does not prevent the remaining hosts from running, and any host failure fails
the job.

### Confirmation

Verify the five native CI targets. Check that the isolated tests run once,
after the concurrent batch, with reports from both phases. See the
[testing strategy](../../development/testing-strategy.md) for entry points and
fixture guidance.
