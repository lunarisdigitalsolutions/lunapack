# Proposal

## Why

Automation cannot read what a lifecycle command would do (issue #149).
`luna install --dry-run` and `luna update --dry-run` print a plan as text only,
and `luna uninstall` has no preview at all. A script must parse text that is
written for people, and it learns about a rejected plan only from an error
sentence.

## What Changes

- Add `--dry-run` (`-D`) to `luna uninstall` for packs, in text and JSON.
- Accept `--format text|json` on `luna install`, `luna update`, and
  `luna uninstall`. JSON requires `--dry-run`.
- Emit one version-1 envelope that describes pack changes, managed-file actions,
  owners, local modifications, remappings, source changes, policy decisions, and
  proposed hook handling.
- Distinguish a planned, a partial, and a rejected outcome, and classify the
  common rejections with stable `plan.*` finding codes.
- Never prompt in JSON mode, and limit one JSON plan to one operation.
- Keep source locations, local paths, hook commands, parameter values, and file
  contents out of standard output.
- Keep all existing text output and exit codes.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `cli-diagnostics`: add lifecycle plans to the commands with JSON output and
  define their result, findings, and outcomes.
- `local-pack-lifecycle`: preview pack removal with the planner that the removal
  uses, and define when a plan can be requested as JSON.
- `luna-links`: reject `--dry-run` when an uninstall names an installed link.

## Impact

- CLI handlers, planners, and services of `install`, `update`, and `uninstall`,
  the JSON output types, and the strict-audit mapper, which shares its policy
  mapping.
- Unit, integration, and process tests with checked-in JSON documents.
- Internal documentation: ADR-0130 and the ADR index.
- Developer documentation: `docs/developer/cli/commands.md`,
  `docs/developer/cli/commands/lifecycle.md`, a corrected sentence in
  `docs/developer/automation.md`, and the CLI changelog.
- No product documentation, manifest schema, lock-file, or dependency change.
