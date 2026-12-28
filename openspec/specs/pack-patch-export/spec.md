# Pack Patch Export

## Purpose

Let consumers share local edits with the owner of the installed pack release.

## Requirements

### Requirement: Export local edits without modifying the workspace

`luna export-patch [<pack-id>]` SHALL write deterministic unified patches to
standard output. It SHALL select installed packs by ID or inspect all
installed packs if no ID is supplied. Export SHALL make no project changes
and SHALL NOT evaluate templates or execute lifecycle or Git hooks.

#### Scenario: Export a moved or remapped target

- **WHEN** a singly owned, pack-local verbatim UTF-8 copy is modified
- **THEN** the command reads the effective target recorded in the lock
- **AND** the patch applies at the original pack-relative source path
- **AND** the patch identifies its owning pack, locked version, file digest,
  and Git commit or OCI manifest digest when available

#### Scenario: Export repeatably

- **WHEN** export runs twice with the same locked release and local edits
- **THEN** the patch bytes are identical, including path escaping and line
  endings

### Requirement: Export against the verified locked baseline

The command SHALL resolve the recorded source, pack path, version, and
immutable pin when applicable. It SHALL verify each candidate baseline
against the locked file digest before emitting a patch. Skips SHALL include
actionable reasons on standard error.

#### Scenario: Detect a changed local baseline

- **WHEN** a source file in a mutable local release differs from the locked
  bytes, even though its pack version is unchanged
- **THEN** the command skips that target and explains how to restore the
  baseline

#### Scenario: Skip unsupported or unsafe files

- **WHEN** a target is missing, binary, oversized, unsafe, merge-managed,
  shared, templated, external, or lacks an unambiguous locked baseline
- **THEN** the command reports the skip without emitting that target's
  content
- **AND** it may still export eligible edits from the same invocation
