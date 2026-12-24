---
status: accepted
date: 2026-12-24
decision-makers: LunaPack maintainers
---

# ADR-0120: Pin the Exact .NET SDK for Locked Restores

## Context and Problem Statement

The CLI publishes with Native AOT. The .NET SDK adds
`Microsoft.DotNet.ILCompiler`, its `runtime.<rid>` packages, and
`Microsoft.NET.ILLink.Tasks` to the restore graph and takes their version from
its bundled runtime. `packages.lock.json` records those versions, and every
build restores in locked mode
([ADR-0023](0023-validate-cli-locks-before-runtime-builds.md)).

[ADR-0115](0115-target-dotnet-11.md) pinned the SDK feature band:
`global.json` named a minimum SDK and rolled forward with `latestPatch`. With
that policy `actions/setup-dotnet` installs the newest patch of the band, and
a developer machine uses the newest one installed. When SDK `11.0.101`
appeared, it requested ILCompiler `11.0.1` while the lock recorded `11.0.0`.
Locked restore failed with `NU1004` on a pull request that changed neither the
SDK nor a dependency.

## Decision Drivers

- A new SDK release must not fail unrelated changes.
- The SDK, CI provisioning, and the Native AOT lock entries must change in one
  reviewed commit.
- Keep locked restore in every build and verification path.
- A mismatch must tell the contributor what to do.

## Considered Options

- Keep `latestPatch` and refresh the locks after each SDK release.
- Exclude the SDK-implied packages from locked restore.
- Pin the exact SDK in `global.json` and check alignment before restoring.

## Decision Outcome

Chosen option: "Pin the exact SDK in `global.json` and check alignment before
restoring," because it makes the SDK a reviewed input like any other locked
dependency.

`global.json` names one SDK version and sets `rollForward` to `disable`. It is
the only place that selects the SDK: workflows and actions pass it to
`actions/setup-dotnet` through `global-json-file` and set no `dotnet-version`.
The dotnet host refuses every other installed SDK, including newer patches on
a runner image.

`scripts/Test-DotnetSdkAlignment.ps1` reports the pinned SDK, the selected SDK,
the Native AOT package versions that SDK implies, and the versions recorded
for every target in the CLI lock file. It fails with the installation and
refresh steps when they differ. CI actions run it before each locked restore.
`build.ps1` and `test.ps1` always run it; `build.sh` and `test.sh` run it when
PowerShell is installed.

An SDK change updates `global.json` and the lock files together, as described
in [Build and lock files](../../development/build-lock-files.md).

This decision supersedes [ADR-0115](0115-target-dotnet-11.md). Its .NET 11
target for the CLI and its tests and its use of the framework's default stable
C# language version remain in force. Only its feature-band SDK selection is
replaced.

### Consequences

- Good, because a new SDK patch on a runner or workstation no longer changes
  the restore graph.
- Good, because a mismatch reports the versions involved and the recovery
  steps before NuGet reports `NU1004`.
- Bad, because contributors must install the exact pinned SDK patch. A newer
  patch alone is rejected.
- Bad, because SDK servicing and security patches arrive only through a
  deliberate update. Maintainers must watch .NET releases.

### Confirmation

`projects/cli/distribution/tests/dotnet-sdk-alignment.test.mjs` runs the check
against aligned, diverged, and missing SDK inputs. It also asserts that
`global.json` disables roll-forward and that CI actions and local scripts run
the check before a locked restore. Run
`pwsh ./scripts/Test-DotnetSdkAlignment.ps1` and
`dotnet restore projects/cli/src/Lunapack.slnx --locked-mode` to confirm a
working tree.

## Pros and Cons of the Options

### Keep `latestPatch` and refresh the locks after each SDK release

- Good, because builds pick up SDK patches without a repository change.
- Bad, because every open pull request fails from the SDK release until the
  refresh merges.
- Bad, because a workstation with an older patch then fails instead.

### Exclude the SDK-implied packages from locked restore

- Good, because SDK patches no longer conflict with the lock.
- Bad, because NuGet has no per-package exemption, so this means disabling
  locked restore for the CLI project.
- Bad, because the compiler that produces release binaries would be unreviewed.

### Pin the exact SDK in `global.json` and check alignment before restoring

- Good, because one file drives local selection, CI provisioning, and the
  implied package versions.
- Bad, because each SDK patch needs a repository change.
