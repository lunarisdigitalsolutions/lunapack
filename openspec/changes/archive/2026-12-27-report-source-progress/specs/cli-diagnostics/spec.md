# Spec Delta

## ADDED Requirements

### Requirement: Report slow source operations interactively

Luna SHALL report progress for Git and OCI catalog discovery and pack
materialization, external Git sources, Git links and OCI publishing.
Updates SHALL go to standard error in interactive text invocations at info
verbosity or higher. Each update SHALL include a safe configured source
alias or a fixed fallback, an allowlisted phase and elapsed time. Luna SHALL
show completed and total counts when known.

#### Scenario: An interactive source operation takes at least two seconds

- **WHEN** a source operation is still active after two seconds in an eligible invocation
- **THEN** Luna reports its current phase and elapsed time and refreshes no more than once per second across active operations
- **AND** Luna does not report estimated percentages or update while a prompt is active

#### Scenario: Periodic updates are suppressed

- **WHEN** the operation completes within two seconds, streams are redirected, the invocation is noninteractive, JSON is selected, or info logging is disabled
- **THEN** Luna writes no periodic source progress updates

### Requirement: Give safe source failure guidance

At info verbosity or higher, a failed, cancelled or timed-out source operation
SHALL add its last phase and phase-specific next step to standard error.
Source progress and guidance SHALL omit credentials, raw URLs, query strings,
paths and subprocess messages. These diagnostics SHALL preserve the provider
outcome, command exit behavior and JSON result.

#### Scenario: A provider fails while processing a source

- **WHEN** a provider fails, times out or is cancelled
- **THEN** Luna stops updating that operation and reports safe guidance for its last phase
- **AND** the additional guidance does not appear on JSON standard output
