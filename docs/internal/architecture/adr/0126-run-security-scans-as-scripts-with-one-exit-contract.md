---
status: accepted
date: 2026-12-25
decision-makers:
  - Lunaris Engineering
---

# ADR-0126: Run Security Scans as Scripts With One Exit Contract

## Context and Problem Statement

The `security` family gets its first packs: a secret scan, a dependency scan,
and a licence check, together with the composite `foundation-security`. Later
packs of the family will add more scans. Each of the first three had to answer
the same questions: where the scan lives in a repository, what its exit code
means, how it gets a tool that no package manager installs, and how it reaches
a pipeline. Without a shared answer, each later pack would answer them again
and differently, and a consumer could not call two scans the same way.

## Decision Drivers

- Let a developer, a Git hook, and a pipeline call every scan the same way.
- Keep a scan that could not run apart from a scan that found something.
- Do not let a published advisory or a registry outage stop unrelated work.
- Do not run a downloaded program that was not checked.
- Keep a foundation free of support for one platform, as
  [ADR-0125](0125-give-foundation-composites-one-tier-parameter.md) asks.

## Considered Options

- Scans as steps of the `lint` task of `repository-tasks`.
- Scans as PowerShell scripts under `eng/security/` with one exit contract.
- Scans only as pipeline jobs of each platform.

## Decision Outcome

Chosen option: "Scans as PowerShell scripts under `eng/security/` with one
exit contract", because one script then serves the developer, the hook, and
every pipeline, and the caller can tell a finding from a failure.

- **Place.** A security scan that needs the network is a PowerShell 7 script
  at `eng/security/<name>.ps1`. It is not a step of a task in `eng/tasks/`,
  and its pack does not depend on `repository-tasks`. A scan that needs the
  network gives another result when an advisory is published or a registry
  does not answer, without a change to the files of the repository.
- **Exit contract.** `0` means that the scan ran and found nothing that
  blocks. `1` means a finding. `2` means that the scan could not run, for
  example because a registry did not answer, a configuration could not be
  read, or an input that the scan needs is missing. A script never reports
  `0` for something that it could not check. When a tool uses one exit code
  for findings and for its own errors, the script makes the tool use
  different codes or reads its output.
- **Tools.** A tool that is neither an npm nor a NuGet package is downloaded
  by the script at a version that the script pins. The script compares the
  SHA-256 checksum of the download with a value in the script and keeps the
  program in `.tools/`, which the pack adds to `.gitignore`. A new tool
  version is a new pack version.
- **Platform jobs.** The job that runs a scan on one platform is a separate
  pack of that platform's family, such as `github-gitleaks-workflow`. It
  depends on the scan pack and only calls the script. A consumer installs it
  next to a foundation. It is not a reference of the foundation.
- **Parameters of referenced packs.** A foundation keeps `tier` as its only
  parameter, also when a referenced pack needs a value at a higher tier only.
  The consumer passes such a parameter with `-p` in the same install command,
  as `securityContact` of `security-disclosure` shows for the `core` tier.

### Consequences

- Good, because a hook and every pipeline call the script that a developer
  runs, and get the same result.
- Good, because a pipeline can treat exit code `2` as a failure of the scan
  and not as a finding.
- Good, because a foundation installs the same files for every platform.
- Bad, because every scan needs PowerShell 7 on the computer that runs it.
- Bad, because the first run of a script that downloads a tool needs the
  network, and a new tool version needs a new pack version with new
  checksums.
- Bad, because the scans are not part of `lint`, so a consumer who runs only
  the tasks does not run them.
- Bad, because a consumer needs a second install command for the jobs of a
  platform.

### Confirmation

`scripts/packs/tests/foundation-security.test.mjs` runs each script and checks
all three exit codes, among them a registry that does not answer, a
configuration that the tool cannot read, a download whose checksum differs,
and a program file that cannot be started. Review confirms that a new scan
pack follows the four rules above, and that its page lists the exit codes.

## Pros and Cons of the Options

### Scans as steps of the `lint` task of `repository-tasks`

- Good, because one command runs every check of a repository.
- Bad, because `lint` then fails for a new advisory or a registry outage, and
  stops work that did not change a dependency.
- Bad, because a task step has one failure result, so a finding and a scan
  that could not run look the same.
- Bad, because the security packs would depend on `repository-tasks`.

### Scans as PowerShell scripts under `eng/security/` with one exit contract

- Good, because the same script runs on Windows, macOS, Linux, and in a
  pipeline.
- Good, because the caller decides when a scan runs.
- Bad, because the scans are separate commands.

### Scans only as pipeline jobs of each platform

- Good, because a developer computer needs no tool.
- Bad, because a secret is found only after it was pushed.
- Bad, because each platform needs its own implementation of every scan.

## More Information

The first uses are the scripts of
`projects/packs/security-secret-scanning-gitleaks/2.0.0`,
`projects/packs/security-dependency-scan/1.0.0`, and
`projects/packs/security-license-check/1.0.0`. The
[page of `foundation-security`](../../../developer/packs/reference/packs/foundation-security.md)
names the workflow packs and the parameters of the referenced packs. The
security foundation test is described in
[Maintained pack checks](../../development/pack-checks.md#security-foundation-test).
