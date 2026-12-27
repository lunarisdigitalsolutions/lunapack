## ADDED Requirements

### Requirement: Update confirmation requires interactive input

For `luna update --prompt`, including text dry runs, LunaPack SHALL reject a
non-interactive terminal or redirected standard input with exit code 1 and a
clear diagnostic after option validation and before checking sources or update
availability, even when no updates are available. It SHALL not modify project
files or state.

#### Scenario: Prompt requested with redirected input

- **WHEN** a user runs `luna update --prompt` with redirected standard input
- **THEN** LunaPack reports that `--prompt` requires an interactive terminal,
  exits with code 1, and does not check for updates or change project state
