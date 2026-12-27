# Design

## Context

Install and update already build a complete plan before they change anything. The
text dry run renders that plan. Uninstall decides what to remove inside the code
path that removes it. ADR-0090 defines the versioned JSON envelope, and ADR-0124
defines finding dispositions and the `owner` and `policy` shapes.

## Goals / Non-Goals

**Goals:**

- A script reads the plan that the text preview renders, from the same planner
  that the real command uses.
- A script can tell a plan it may apply from one that is incomplete or rejected
  without parsing messages.
- A preview runs no hook, asks no question in JSON mode, and changes no project
  file or state.

**Non-Goals:**

- Report more than the first conflict, or plan several references together.
- Preview links, show file differences, or work without the sources.
- Change text output, exit codes, or how a command decides.

## Decisions

### Share one planner for uninstall

The removal decisions move into a planner that returns every file of the removed
packs with its action. The real command executes the entries that delete a file or
remove a section, and the preview renders all of them. A preview that decided on
its own could promise something else than the command does.

### Return one operation per document

Several references are independent operations. The second one starts from the
state that the first one leaves behind. A preview cannot know that state, so one
document for several references would be wrong. JSON accepts one reference. An
update without a reference is one operation in the real command too, so JSON
accepts it.

### Classify a rejection where it is decided

An operation result can carry a typed rejection with the target, pack, owner, or
source that it concerns. The mapper turns it into a code and a fixed message. The
detailed sentence stays on standard error, because it can contain paths and
source locations. A rejection without a type is reported as `plan.rejected`.

Planning stops at the first conflict, as before. A rejected plan therefore
contains one rejection plus the policy findings known by then.

### Separate a rejection from a failure

A rejected plan means that the request was valid and the project was readable,
but the command would refuse to run. It has a result. Invalid usage and
unreadable project state have `result: null`, like all other JSON commands.

### Report partial plans only for real gaps

Two things cannot be known in advance: a hook condition that depends on the
result of an earlier script, and the uninstall hooks of a release that its source
no longer provides. Only these make a plan `partial`.

### Do not repeat a policy subject that contains a location

Strict audit identifies a source rule by its canonical subject, which contains
the repository location or local path. Plans must not print these. The subject of
a source finding is therefore its origin, for example `source engineering`. It has
the kind `policy-origin`, because it cannot be compared with an audit subject.

### Mark content that LunaPack did not write

An action says what happens to a target. `localModification` says what happens to
content that LunaPack did not write there. The planner compares the file on disk
with the digests in the lock file. It also records targets that an update leaves
alone although they were edited, because a reader of the plan expects them.

### Check the resulting state

The command checks that the resulting state can be saved before it changes files.
The preview runs the same check on the planned state and writes nothing. An update
that has nothing to save skips it, like the command.

### Report a source switch that automation cannot confirm

A switch to another source needs an answer in a terminal, and no option replaces
it. The plan is valid, so it is not rejected. A report-only finding tells a script
that it cannot run this update.

### Never prompt in JSON mode

A prompt in a machine-readable run would block a script or put text between
documents. JSON mode uses the existing behavior for a terminal that is not
interactive: defaults apply, and a missing required parameter rejects the plan.

## Risks / Trade-offs

- **A plan can be outdated when it is applied:** Files, sources, and trust can
  change after the preview. The command plans again.
- **A planned update may still require source approval:** A preview can fetch
  new source content temporarily to plan changes without acquiring consent.
  The plan reports `approvalRequired: true`; consent is needed to apply it.
- **New actions can appear:** Consumers must accept unknown enum values.
