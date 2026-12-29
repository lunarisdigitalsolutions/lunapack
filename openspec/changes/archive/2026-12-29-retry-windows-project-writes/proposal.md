# Retry Windows Project Writes

## Why

An open file handle on Windows can temporarily prevent LunaPack from moving
staged project files into place. If one state file cannot be restored after
a failed write, LunaPack must still attempt to restore the other.

## What Changes

- Retry transient Windows failures when moving staged project files into place.
- Restore both project-state files independently after a failed state write,
  preserving their original bytes wherever restoration succeeds.
- Report the original write error and each state file that could not be restored.

## Impact

- Updates the `project-lockfile` atomic write requirements and CLI changelog.
- No command, settings, or schema changes.
