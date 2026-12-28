# Export Local Pack Edits

## Why

Consumers need an applyable record of local edits to share with a pack's
author, including enough information to identify the installed baseline.

## What Changes

- Add `luna export-patch [<pack-id>]` for locally modified pack-owned text.
- Reconstruct the verified baseline from the exact locked release.
- Report ineligible files on standard error and leave workspace state intact.

## Capabilities

### New Capabilities

- `pack-patch-export`: export local edits to pack-local verbatim copies.

### Modified Capabilities

None.

## Impact

- Adds a CLI command and a patch output contract.
- Updates the CLI changelog, command reference, and guide for sharing edits.
- Records the baseline and read-only design in an architecture decision.
- No manifest or lock schema changes.
