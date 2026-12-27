# Proposal

## Why

Installing a pack already present as a dependency fails because it is filtered
out of the graph of packs to install (issue #217). Users need to request the
dependency directly so that it can outlive the pack that first installed it.

## What Changes

- Add a compatible installed dependency to the requested roots using its
  locked release and existing ownership.
- Preview promotion without changing the workspace. Reject conflicting
  requests with a reason and a next step.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `local-pack-lifecycle`: support promotion of installed dependencies.

## Impact

- Install and dry-run planning, process tests, developer install guidance and
  command reference, and the CLI changelog.
- No schema changes and no changes to the lock format or requested-root model.
- The main lifecycle specification limits catalog version selection to new
  installs. This qualifier is applied directly to an existing requirement
  that already exceeds the strict validator's length limit.
