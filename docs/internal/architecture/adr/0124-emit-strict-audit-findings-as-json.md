---
status: accepted
date: 2026-12-25
decision-makers:
  - Lunaris Engineering
---

# ADR-0124: Emit Strict Audit Findings as JSON

## Context and Problem Statement

[ADR-0099](0099-define-strict-audit-exit-codes.md) defines the exit codes of
`luna audit --strict` and limits it to text output. Combining it with
`--format json` is invalid usage. CI can therefore enforce policy and integrity,
or read findings as data, but not both from one run.

How can strict audit emit machine-readable findings without a second evaluation
and without changing existing output?

## Decision Drivers

- Text and JSON must never disagree about findings or the exit code.
- Existing strict text output and report-only JSON output must not change.
- Consumers must recognize waived and report-only findings and an incomplete file
  scan without parsing messages.
- The versioned envelope and its compatibility rules from
  [ADR-0090](0090-version-cli-json-diagnostics.md) stay in force.

## Considered Options

- Emit a strict-only result in the existing envelope.
- Add strict fields to the report-only audit result.
- Keep strict audit text-only and let CI run two commands.

## Decision Outcome

Chosen option: "Emit a strict-only result in the existing envelope," because the
output then contains exactly what decided the exit code.

`luna audit --strict --format json` writes one version-1 envelope with
`command: "audit"`. One evaluation supplies the text and the JSON output.

- `result.mode` is `strict`. `result.outcome` is `clean` or `violations`.
- `result.integrity.targets` lists every inspected target, also current ones.
  `complete`, `targetsRecorded`, and `targetsInspected` show whether
  `--fail-fast` left targets uninspected. `complete` is computed, so it is `true`
  when the first drifted target is the last recorded one.
- Project policy is always evaluated completely.
- Managed-target drift uses the new codes `audit.strict.target-missing` and
  `audit.strict.target-modified`. Policy findings use `audit.policy.` plus the
  policy rule.
- `code` and `subject` identify a strict finding, so the subject names the owner
  of a drifted target: `managed-file` with `packId` for a pack, and `link-file`
  with the link name as `id` for a link, as in the report-only audit. `origin` is
  descriptive text.
- Each strict finding has a `disposition`: `blocking`, `report-only`, or
  `waived`. A waived finding carries the waiver as fields. An expired waiver does
  not apply, so its finding stays blocking.

Findings of the report-only audit, for example hidden Unicode or source
configuration drift, are not part of strict output.

### Strict audit rules that stay in force

This decision supersedes ADR-0099. It replaces only the clause that rejects
`--format json`. The other rules continue unchanged and are restated here:

- Exit code `0`: all recorded pack and link targets match their locked SHA-256
  digests, and no blocking policy finding applies.
- Exit code `2`: at least one target is missing or modified, or a blocking policy
  finding applies, as added by
  [ADR-0109](0109-separate-project-policy-from-script-trust.md).
- Exit code `1`: command usage or policy is invalid, or project or target state
  cannot be read. JSON output then has `result: null`.
- `--fail-fast` requires `--strict` and stops the file scan after the first
  missing or modified target.
- Source-provenance and ownership-conflict statuses do not affect strict audit.
- The lock-file schema and the default audit do not change.

### Consequences

- Good, because CI gets enforcement and findings from one run.
- Good, because both formats share one evaluation and cannot drift apart.
- Good, because the change only adds fields and codes within schema version 1.
- Neutral, because strict text output prints policy findings after the file scan
  instead of before it. The scan result decides which output applies, so both
  formats render a finished evaluation. The text itself does not change.
- Bad, because `result` has two shapes for `command: "audit"`. Consumers of
  strict output check `mode`.
- Bad, because a caller that relied on the former rejection now gets a result.

### Confirmation

Process tests run strict audit in both formats on equal workspaces, parse stdout
as one JSON document, and compare exit codes. They cover clean state, drift,
links, policy, waivers, invalid state, and `--fail-fast`. Unit tests cover codes,
dispositions, ordering, and that report-only findings contain no new fields.

## Pros and Cons of the Options

### Emit a strict-only result in the existing envelope

- Good, because every finding is relevant to the exit code or explicitly marked
  as not blocking.
- Bad, because consumers that also want pack and link data need a second,
  report-only run.

### Add strict fields to the report-only audit result

- Good, because the result has one shape.
- Bad, because strict audit would run a second inspection whose findings do not
  affect the exit code.
- Bad, because the same drifted link target would appear under two codes with
  different severities.

### Keep strict audit text-only and let CI run two commands

- Good, because nothing changes.
- Bad, because the report-only audit contains no policy findings, and files can
  change between the two runs.

## More Information

- [Issue #148](https://github.com/lunarisdigitalsolutions/lunapack/issues/148)
- [ADR-0100](0100-confine-managed-file-audit-reads.md) defines how strict audit
  confines its reads.
