# Report source progress

## Why

An interactive command can appear stuck while Git waits for a remote or an
OCI registry serves or accepts pack content. Users need to know which
configured source and step they are waiting on.

## What Changes

- Report slow source work on standard error in interactive text invocations.
- Name the last phase and a safe next step when a source operation fails.
- Preserve command results, JSON fields and source-processing order.

## Capabilities

### Modified Capabilities

- `cli-diagnostics`: define progress timing, eligible source operations,
  failure guidance and the human-readable output boundary.

## Impact

- Git and OCI catalog and pack operations, external Git sources, Git links,
  and OCI publishing use source progress diagnostics.
- Developer guidance lives in `docs/developer/troubleshooting.md`; the CLI
  changelog records the visible change.
- No new options, file formats, network requests or migration.
