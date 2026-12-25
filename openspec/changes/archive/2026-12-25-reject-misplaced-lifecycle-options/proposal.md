# Proposal

## Why

Invocations that look like a preview or contain a typing mistake changed the
workspace (issue #211). `luna uninstall <pack> --dry-run` removed the pack and
then failed, `luna install <link> -D` installed the link, and
`luna install <pack> --destination --dry-run` installed into a directory named
`--dry-run`. The specification also says that every install and update accepts
`--dry-run`, although links reject it.

## What Changes

- Reject unknown options of `install`, `update`, and `uninstall` before any
  reference is processed.
- Reject an option of the command in place of a missing option value, and any
  destination, parameter, skipped variable, or script mode that starts with a
  dash.
- Check the syntax of every reference before the first one is processed.
- Reject `--dry-run` for installs that name a link, and check pack-only options
  for all references first.
- Reject malformed parameter and variable input for links, and keep ignoring
  well-formed pack input for them.
- Limit the specified `--dry-run` support to commands that name no link. This
  corrects one phrase of "Preview and confirm package changes" directly in the
  `local-pack-lifecycle` specification. A delta would have to repeat the complete
  requirement, which already exceeds the length that strict validation allows.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `local-pack-lifecycle`: validate the command line before processing
  references, and limit dry runs to packs.
- `luna-links`: reject a dry run for link installs, check pack-only options
  before any reference is processed, and ignore well-formed pack input.

## Impact

- CLI argument validation, the install, update, and uninstall handlers, and link
  dispatch. `trust pack` and `trust revoke pack` use the same option checks.
- Unit and integration tests.
- Developer documentation: `docs/developer/cli/commands.md`,
  `docs/developer/cli/commands/lifecycle.md`, and
  `docs/developer/manage-links.md`, plus the CLI changelog.
- No product or internal documentation, manifest schema, lock-file, or dependency
  change.
