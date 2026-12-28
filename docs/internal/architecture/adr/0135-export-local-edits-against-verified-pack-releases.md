---
status: accepted
date: 2026-12-28
---

# ADR-0135: Export Local Edits Against Verified Pack Releases

## Context and Problem Statement

Consumers need to share changes to pack-managed text files with the authors.
Project target paths may differ from the pack's file paths, and even a release
with the same version can change in a mutable local source.

## Decision Drivers

- Make a patch applicable to the source file the pack author maintains.
- Prove that the baseline matches the installed bytes.
- Keep export outside lifecycle mutation, template rendering, and hook
  execution.

## Considered Options

- Diff project targets against the latest available pack version.
- Store complete baseline copies in project state at install time.
- Reconstruct the baseline from the exact locked release and verify its
  digest before diffing.

## Decision Outcome

Use the exact locked release and the managed-file selector to identify the
pack-relative source file. Read the effective locked target for the local
side. Verify the source bytes against the locked file digest before emitting
an applyable unified diff. Export only singly owned, pack-local verbatim
UTF-8 files. Keep source locations, parameters, and configuration out of the
patch metadata.

### Consequences

- Consumers can submit a patch against the original release without including
  a whole baseline copy in project state.
- If the locked source cannot reproduce the baseline, the command reports a
  skip. It does not choose a different release.
- Diff hunks can contain private text. Consumers must review patches before
  sharing them.

### Confirmation

Process tests apply the patch to the baseline and compare exact bytes with the
workspace edit. They also verify that a changed mutable baseline is rejected
and that export preserves project state.
