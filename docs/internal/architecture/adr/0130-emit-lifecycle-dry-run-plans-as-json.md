---
status: accepted
date: 2026-12-25
decision-makers:
  - Lunaris Engineering
---

# ADR-0130: Emit Lifecycle Dry-Run Plans as JSON

## Context and Problem Statement

`luna install --dry-run` and `luna update --dry-run` render a plan as text, and
`luna uninstall` has no preview. Automation that wants to review a change before
it applies it must parse sentences, and a refused operation is only an error
message.

How can automation read a lifecycle plan that always matches the command, without
exposing sensitive data?

## Decision Drivers

- A plan must come from the planner that the real command uses.
- Existing text output and exit codes must not change.
- Consumers must recognize a rejected or incomplete plan without parsing
  messages.
- Plans are stored in build logs. They must not contain source locations, local
  paths, parameter values, hook commands, or file contents.
- The versioned envelope and its compatibility rules from
  [ADR-0090](0090-version-cli-json-diagnostics.md) stay in force.

## Considered Options

- Emit the plan of one dry run in the existing envelope.
- Emit JSON for real changes too.
- Provide a separate `luna plan` command.

## Decision Outcome

Chosen option: "Emit the plan of one dry run in the existing envelope," because
it reuses the options, the planner, and the envelope that consumers already know.

`luna install`, `luna update`, and `luna uninstall` accept `--format json`
together with `--dry-run`. `luna uninstall` gets `--dry-run`, and its removal
decisions move into a planner that the real command executes.

- One document describes one operation. JSON accepts one reference, because the
  second operation would start from a state that a preview cannot know. An update
  without a reference is one operation and stays allowed.
- `result.outcome` is `planned`, `partial`, or `rejected`. A plan is `partial`
  only when a hook condition depends on an earlier script or when uninstall hooks
  cannot be loaded.
- A rejected plan has a result and exit code `1`. Invalid usage and unreadable
  project state have `result: null` and exit code `1`. No exit code is added.
- Planning stops at the first conflict, so a rejected plan contains one
  rejection. Its `plan.*` code is stable, and its message is a fixed text. The
  detailed message goes to standard error.
- Policy findings use `plan.policy.` plus the policy rule and the dispositions of
  [ADR-0124](0124-emit-strict-audit-findings-as-json.md). The subject of a source
  finding is its origin, for example `source engineering`, because the canonical
  policy subject contains the location of the source. It has its own kind,
  `policy-origin`, so that consumers do not join it with the `policy-subject` of
  an audit finding.
- A preview checks that the resulting project state can be saved, with the check
  that the command makes before it changes files. Otherwise a preview could
  accept a change that the command refuses because of a resource limit. This is
  the only change to existing text previews: they now fail in this case.
- A switch of a pack to another source stays a valid plan, because a user can
  confirm it in a terminal. No option confirms it, so the plan has a report-only
  finding that tells automation not to run the update.
- A new external source also stays a valid plan. An install or update preview
  can fetch its content temporarily without approval and sets
  `approvalRequired: true`. The real command requires consent before fetching
  the content. The preview checks the resulting state even when adding a source
  is the only change.
- Enumerated values are open. A new value is a compatible change, and consumers
  must not assume a meaning for a value they do not know.
- JSON mode never prompts. It behaves like a terminal that is not interactive.

A preview resolves packs like the real command. It can contact sources and fill
the caches in the user profile, but it writes nothing to the project.

### Consequences

- Good, because a preview and the command use the same planners.
- Good, because a script can review target owners, local edits, new sources, and
  hook consent as data.
- Good, because the change only adds commands, fields, and codes within schema
  version 1.
- Neutral, because a plan describes the state at the time of the preview. The
  command plans again when it runs.
- Neutral, because a planned preview does not prove that the command succeeds. A
  script can fail or a user can decline a question, including source approval.
- Bad, because several conflicts need several runs.
- Bad, because links have no preview, so scripts must treat them separately.

### Confirmation

Checked-in JSON documents cover each outcome. Process tests parse standard output
as one document, compare exit codes with text output, and hash the workspace
before and after. The tests then run the real command in the same workspace:

- For a rejected plan, the command must fail with the message of the text preview
  and leave the workspace unchanged.
- For any other plan, each file must match its action, including the content of a
  backup, and no other project file may change. Requested packs, installed packs
  with their versions, and configured sources must equal the state before the
  command plus the changes in the plan.
- For a source switch, the command must fail without a terminal.
- For a new external source, the preview must work without approval. The update
  must then fail unchanged without consent and match the plan with
  `--accept-sources`.

The scenarios cover every file action and every pack and source change of the
contract. They do not compare the content that a merge writes, the lock entries of
files, remappings, or the order of hooks with the plan. Leak tests search
standard output for paths, source locations, parameter values, and hook commands.

## Pros and Cons of the Options

### Emit the plan of one dry run in the existing envelope

- Good, because text and JSON render the same plan.
- Bad, because `--format json` is only valid together with another option.

### Emit JSON for real changes too

- Good, because one format covers preview and result.
- Bad, because a real change prompts, runs hooks that write output, and can fail
  after it started. That needs its own contract.

### Provide a separate `luna plan` command

- Good, because the name states the purpose.
- Bad, because it would repeat every option of three commands, and the two
  previews could differ.

## More Information

- [Issue #149](https://github.com/lunarisdigitalsolutions/lunapack/issues/149)
- [ADR-0093](0093-protect-modified-targets-removed-by-updates.md) defines how
  updates treat modified targets.
