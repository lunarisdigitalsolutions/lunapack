---
status: superseded
date: 2026-12-01
decision-makers:
  - Lunaris Engineering
---

# ADR-0112: Isolate CLI Pull Request Label Reruns

CLI pull requests now run the complete release matrix through
`.github/workflows/cli-verify.yml`. Platform labels no longer select or rerun
jobs. The rationale below records the previous policy.

## Context and Problem Statement

The CLI pull request workflow listened to every `labeled` and `unlabeled`
event. Linux always ran, and macOS or Windows also ran whenever their opt-in
label remained present. Adding an unrelated label such as `ready-to-merge`
therefore replaced the latest normal CLI check runs, even though that label is
reserved for the external check gate.

## Decision Drivers

- Keep `ready-to-merge` exclusive to the external check gate.
- Re-run only the native matrix explicitly requested by a label event.
- Preserve native matrix coverage when code changes after a CI label is
  already present.
- Avoid extra Windows and macOS compute for unrelated pull request labels.

## Considered Options

- Remove all pull request label triggers from CLI workflows.
- Keep broad label triggers and rely on job conditions for optional matrices.
- Make label-triggered jobs event-aware while normal code events retain current
  label-based selection.

## Decision Outcome

Chosen option: "Make label-triggered jobs event-aware while normal code events
retain label-based selection."

On `opened`, `reopened`, `ready_for_review`, and `synchronize`, Linux runs. macOS
and Windows also run only when their existing `ci-macos` or `ci-windows` label is
present. On a `labeled` event, Linux does not run; macOS runs only when the
newly added label is exactly `ci-macos`, and Windows runs only when the newly
added label is exactly `ci-windows`. The workflow does not trigger for
`unlabeled`. Consequently, adding `ready-to-merge` produces no CLI matrix job.

### Consequences

- Good, because unrelated labels cannot reset Linux, macOS, or Windows checks.
- Good, because the external gate remains the only workflow job initiated by
  `ready-to-merge`.
- Good, because native jobs remain opt-in on code events without losing
  previously selected coverage.
- Bad, because adding `ci-macos` and `ci-windows` still creates separate
  workflow runs.

### Confirmation

The CLI workflow condition covers all three event modes: normal code events,
matching native-label events, and unrelated label events. A pull request checks
the `ready-to-merge` label path by observing no CLI matrix job while the
external gate runs.

## Pros and Cons of the Options

### Remove all label triggers

- Good, because ordinary labels can never start CLI jobs.
- Bad, because the opt-in macOS and Windows matrices no longer rerun without a
  code push.

### Keep broad label triggers

- Good, because no event-specific condition is needed.
- Bad, because any label event resets unrelated required checks.

### Filter label jobs by the added label

- Good, because the trigger remains available for explicit native reruns.
- Good, because unrelated and `ready-to-merge` labels create no CLI job.
- Bad, because two native labels start two workflow runs.

## More Information

This decision preserves the native matrix policy in
[ADR-0107](0107-run-cli-sanity-checks-across-native-matrices.md) while
isolating its rerun mechanism from
[the external pull request check gate](../../../developer/github-actions/pull-request-check-gate.md).
