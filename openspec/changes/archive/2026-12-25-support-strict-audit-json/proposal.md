# Proposal

## Why

`luna audit --strict --format json` is rejected as invalid usage. CI must choose
between an exit code that enforces policy and integrity and a machine-readable
list of findings. It needs both from one evaluation.

## What Changes

- Accept `--format json` together with `--strict`, with and without
  `--fail-fast`.
- Emit a strict-only result in the existing version-1 audit envelope. It carries
  the outcome, policy enforcement, every inspected target, and counts.
- Report managed-target drift with new `audit.strict.*` codes and policy findings
  with new `audit.policy.*` codes.
- Mark each strict finding as `blocking`, `report-only`, or `waived`, and expose
  the waiver as fields.
- Say whether `--fail-fast` left recorded targets uninspected.
- Use one evaluation for text and JSON, with the same exit codes `0`, `2`, and
  `1`.
- Keep strict text output and all output of the non-strict audit unchanged.

The former combination returned exit code `1` with `result: null`. Callers that
relied on that rejection now get a real result.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `cli-diagnostics`: define the strict audit result, its finding codes, and its
  finding fields.
- `local-pack-lifecycle`: replace the rejection of strict JSON with the same
  outcomes for both formats.

## Impact

- CLI audit handler, managed-target scan result, and JSON output types.
- Unit, integration, and security tests for strict audit.
- Internal documentation: ADR-0124 supersedes ADR-0099, and the ADR index.
- Developer documentation: `docs/developer/cli/commands.md`,
  `docs/developer/cli/commands/audit.md`, and
  `docs/developer/advanced/audit-and-recover.md`, plus the CLI changelog.
- No product documentation, manifest schema, lock-file, or dependency change.
