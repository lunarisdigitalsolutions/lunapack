---
status: superseded by ADR-0122
date: 2026-12-03
decision-makers:
  - Lunaris Engineering
---

# ADR-0114: Gate CLI Sanity Operation Timings

## Context and Problem Statement

`luna discover` took about 100 seconds against two GitHub sources before the
batched manifest reads landed. Nothing in CI noticed the slowdown. The CLI
sanity action from [ADR-0107](0107-run-cli-sanity-checks-across-native-matrices.md)
already runs the full catalog and lifecycle flow on every native matrix entry.
It can also measure how long each command takes.

Catalog commands such as `search`, `validate`, `inspect`, and `outdated` also
read every pack manifest again when the resolved source commit had not changed,
even though the project Git cache already held that commit's catalog.

## Decision Drivers

- Catch large performance regressions before merge without a separate benchmark
  job.
- Separate Git cache-hit, Git network, OCI cache-hit, and OCI network timings so
  each regression remains attributable.
- Start with conservative provider-specific targets based on native-runner
  evidence rather than one developer machine, while keeping hosted-runner noise
  from causing false failures.
- Keep the Git and OCI security/freshness probes that run on every online source
  call.

## Considered Options

- Add a separate benchmark workflow with statistical baselines.
- Time each step of the existing sanity script and fail the step when a command
  exceeds its budget.
- Report timings only.

## Decision Outcome

Chosen option: "Time each step of the existing sanity script and fail the step
when a command exceeds its budget," because it adds no extra jobs and every
native RID gets checked.

`scripts/Test-CliSanity.ps1` runs two isolated providers. The Git workspace has
only its Git source. A second workspace has only an OCI source and uses one
ephemeral OCI Distribution-compatible HTTPS registry, implemented by a pinned
Zot binary, for publication and catalog operations. The fixture uses a generated localhost certificate and grants
that CA to the Luna process only; it does not disable TLS verification. Luna
publishes the sanity pack and verifies the expected repository, tag, and digest,
without relying on Docker or another OCI client. Teardown removes its process,
certificate, and data on success, failure, and cancellation.

Each provider runs `discover`, `search`, `validate`, `inspect`, `install`, `audit`,
`outdated`, `update`, `uninstall`, and the final `audit`. Records identify the
provider, command, phase/tier, cache state, raw elapsed seconds, applicable
budget, and outcome. Initial catalog population and lifecycle materialization
use network/miss budgets; subsequent local catalog and immutable-content reuse
use hit budgets. `luna --version` remains untimed and absorbs first-launch costs
such as antivirus scans.

The sanity action exposes `git-cached-operation-budget-seconds`,
`git-network-operation-budget-seconds`, `oci-cached-operation-budget-seconds`,
and `oci-network-operation-budget-seconds`; their conservative defaults are 15,
90, 30, and 120 seconds. Legacy common cached/network overrides remain supported.
A budget of `0` disables only that gate. Native runners use PowerShell 7 to
download the matching Zot `v2.1.23` binary and verify its SHA-256 digest before
execution. Go, Docker, and host trust-store changes are not required. The action
writes separate Git and OCI tables and totals to the job
summary. The script collects failures and emits the complete report before
asserting them, with each failure naming provider, command, cache state,
observed time, and budget.

Git and OCI resolution remain online before cache lookup. Git catalog browsing
reuses a persisted catalog only when source identity, resolved commit, and default
branch match; ref resolution still detects branch movement. OCI cache lookup is
similarly reachable only after current manifest resolution and digest checks.

### Consequences

- Good, because regressions on the order of the old 100-second `discover` now
  fail the PR.
- Good, because Git and OCI regressions are distinguishable and cache-hit/miss
  expectations are explicit.
- Good, because verified immutable content can make repeated `install`, `update`,
and `uninstall` operations local after the required online resolution.
- Bad, because the budgets are still broad native-runner gates rather than a
  statistical benchmark; smaller regressions may remain within noise.
- Bad, because running a registry and both provider lifecycles increases sanity
  duration, although the isolated phases keep one warm-up and one fixture.
- Bad, because conservative defaults need periodic calibration from native RID
  evidence; a local timing run alone is not sufficient to lower them.

### Confirmation

The sanity action fails after writing the complete per-provider report when a
timed operation exceeds its enabled budget. Unit tests cover unchanged-commit
Git catalog reuse and immutable content hits. The local registry integration
check covers HTTPS startup, readiness, Luna-only publication and digest
verification, and teardown; every native CLI matrix executes the same fixture.

## More Information

The persistent Git/OCI cache uses provider-separated, credential-free immutable
identities and never replaces online ref/tag resolution or provider trust and
credential policy. Cache content is generated, verified, restored in isolated
workspaces, and safe to rebuild after corruption.
