# Proposal

## Why

Unknown options after lifecycle remap options can be mistaken for mappings and
allow an installation or update to change the workspace.

## What Changes

- Reject dash-prefixed install and update remap values before processing.
- Retain dash-prefixed source paths through the `./` path prefix.

## Capabilities

### Modified Capabilities

- `local-pack-lifecycle`: Reject option-like remap values before changes.

## Impact

Install and update command parsing, documentation, and regression tests.
