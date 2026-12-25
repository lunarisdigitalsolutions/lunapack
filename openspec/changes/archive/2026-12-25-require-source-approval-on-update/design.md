# Design

## Context

Install and update share one planning path that receives how to handle missing
sources. Before a real update of a pack with external content, LunaPack also
plans once to find out whether anything changed.

## Goals / Non-Goals

**Goals:**

- Only an operation that changes the project asks for approval.
- No unapproved source content is fetched for a real update or `luna outdated`.
- Security confirmations need an explicit yes.

**Non-Goals:**

- Change the approval rules or how install handles sources.
- Avoid contact with an unapproved source. Its ref identifies the source, so LunaPack
  resolves the ref before it can ask. Project policy can deny the source earlier.
- Avoid the fetch in a dry run, which needs the content to plan the file changes.
- Roll back references that were processed before a later one fails.

## Decisions

### Name the handling of missing sources

Callers state explicitly whether they require approval, preview the proposal, or
only detect it. There is no default, so a new caller cannot choose by omission.

### Stop the change check at an unapproved source

The check reports that there is something to apply and leaves the question to the
update itself. The user is asked once, before the content is fetched.

### Record a source when its files are unchanged

The comparison needs the content of the new source and therefore its approval.
Without a record, every later update would ask again.

### State the default of every confirmation

Callers pass the default explicitly. An unreadable answer always declines. The
confirmation of a routine update keeps yes as its default, because it follows an
update command and grants no new authority.

## Risks / Trade-offs

- **Pressing Enter no longer accepts some prompts:** The prompt shows `[y/N]`, and the
  changelog lists the affected confirmations.
- **Noninteractive updates can fail that succeeded before:** The changelog and the
  developer documentation describe the review and `--accept-sources`.
