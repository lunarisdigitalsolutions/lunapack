---
status: superseded by ADR-0117
date: 2026-12-05
decision-makers: LunaPack maintainers
---

# Run CLI test projects concurrently

## Context and Problem Statement

The Unit, Integration, and Security test projects run in separate processes.
Running them one after another adds the full time of each project to every CI
target. The projects need independently attributable reports and diagnostics,
including when one fails or its host exits before producing a report.

## Considered Options

- Keep running one project at a time.
- Start separate `dotnet test` commands concurrently from the shell.
- Use Microsoft.Testing.Platform to schedule test projects in a solution run.

## Decision Outcome

Run the full solution with `--max-parallel-test-modules 3` in CI and the local
test scripts. The .NET SDK builds the solution once before it starts the test
applications. CI uses the per-module results layout and disables report merging
so that individual results are available even if a different host fails. Each
host keeps its own timeout and minimum test count.

TUnit's constraints still apply inside each project. Tests that need to run
alone within their project still share the machine with the other projects.
Explicitly selecting projects in the local scripts keeps their requested order.

### Consequences

- Full runs overlap the shorter projects with Integration, without launching
  concurrent builds of their shared CLI dependency.
- Concurrency uses more resources at once. In the local comparison using
  instrumented binaries, full run time fell from 210 to 127 seconds on
  Windows, and from 98 to 85 seconds on Linux with four logical CPUs. These
  were single completed comparisons; hosted runner timings may vary.

### Confirmation

Verify the full test step launches all three projects, produces separate TRX
and nonempty Cobertura reports, and surfaces failed or missing reports in the
job summary. The [testing strategy](../../development/testing-strategy.md)
describes the local and CI entry points.
