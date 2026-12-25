# Design

## Context

Strict audit evaluates project policy, scans the locked targets, and prints text
while it does so. ADR-0099 limits it to text output. ADR-0090 defines the
versioned JSON envelope and allows new fields and finding codes within schema
version 1.

## Goals / Non-Goals

**Goals:**

- One evaluation decides the findings and the exit code for both formats.
- A consumer can tell blocking, report-only, and waived findings apart without
  parsing messages.
- A consumer can tell a complete file scan from one that `--fail-fast` cut short.

**Non-Goals:**

- Add source, link, or hidden-Unicode findings of the report-only audit to strict
  output.
- Change exit codes, text output, or the report-only JSON output.
- Publish a JSON Schema file for the envelope.

## Decisions

### Emit a strict-only result

The strict result has `mode: "strict"` and its own fields. It does not repeat the
report-only arrays, because those come from a different inspection that never
affects the strict exit code. Mixing them would show findings that look relevant
to a failed gate but are not.

### Add new finding codes

Existing `audit.link-file.*` codes have severity `warning` and describe a
report-only audit. Strict drift fails the command, so it uses `audit.strict.*`
codes with severity `error`. Policy codes append the published policy rule to
`audit.policy.`, so a finding and the waiver for it name the same rule.

### Separate disposition from severity

ADR-0090 keeps severity separate from exit behavior. `disposition` states whether
a strict finding blocks. Only `blocking` findings lead to exit code `2`. The new
finding fields are omitted when they do not apply, so report-only output does not
change.

### Name the target owner in the subject

A lock file can record the same target for several packs or links. `code` and
`subject` must still identify one finding. A pack-owned target uses kind
`managed-file` with `packId`, and a link-owned target uses kind `link-file` with
the link name as `id`, like the report-only link findings. A lock file holds one
version for each pack ID, so the subject needs no version. `origin` repeats the
owner as text for people.

### Compute scan completeness

The scan returns the number of recorded targets with its results. The scan is
complete when every recorded target was inspected. With `--fail-fast` this is
still true when the only drifted target is the last one.

### Render after the evaluation

Strict audit used to print policy findings before the file scan started. It now
prints them after the scan, because both formats render one finished evaluation.
The printed text and its order do not change. Printing earlier would need a
callback from the evaluation that only text output uses.

### Keep policy findings when the scan fails

An unreadable target is an operation error, so JSON output has `result: null`.
The policy evaluation is finished by then. Both formats print its findings as
diagnostics before the error, as the text format already does.

## Risks / Trade-offs

- **A strict result has other fields than a report-only result:** Consumers
  select strict mode themselves, and `mode` identifies the shape.
- **Callers may rely on the rejection:** It was documented as invalid usage.
  The change is listed in the changelog.
