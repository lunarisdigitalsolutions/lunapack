## Why

Update confirmation can throw an unhandled exception when standard input is
redirected, and can silently succeed if no updates are available.

## What Changes

- Reject update confirmation without an interactive terminal before source and
  availability checks, including during text dry runs.
- Preserve option validation and interactive confirmation behavior.

## Capabilities

### Modified Capabilities

- `local-pack-lifecycle`: Require an interactive terminal for update confirmation.

## Impact

The CLI returns exit code 1 and a diagnostic rather than prompting or continuing.
