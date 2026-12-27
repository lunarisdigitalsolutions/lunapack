# Design

## One presentation owner per invocation

`CliInvocationStreams` selects whether periodic updates are appropriate.
The invocation owns one reporter, with a single timer for all active
operations. Providers mark phases and reliable work counts, and the reporter
rotates active sources through one plain-text update per second. It pauses
while the console prompts, and the affected commands no longer open their own
Spectre statuses.

## Report only safe data

The reporter accepts a configured alias, a phase enum and numeric counts.
Aliases outside the bounded ASCII allowlist are replaced with a fixed label.
Elapsed time comes from a monotonic clock. The reporter uses fixed guidance
per phase and never renders the provider error, exception text or raw Git
output. Git and OCI keep their existing error classifications, and
cancellation follows the existing provider result or exception path.

## Verification

Use a manual clock with fake Git and OCI providers to exercise the initial
delay, phase transitions, shared throttle, counts, prompt suspension and
cleanup. Verify the output gates and use the existing catalog, lifecycle and
JSON tests to check compatibility.
