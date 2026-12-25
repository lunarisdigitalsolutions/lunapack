# Design

## Context

Install and update share one planning path that receives how to handle missing
sources. Before a real update of a pack with external content, LunaPack also
plans once to find out whether anything changed.

## Goals / Non-Goals

**Goals:**

- Only an operation that changes the project asks for approval.
- No unapproved source content is fetched for a real update or `luna outdated`.

**Non-Goals:**

- Change the approval rules, the prompt, or how install handles sources.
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

## Risks / Trade-offs

- **Noninteractive updates can fail that succeeded before:** The changelog and the
  developer documentation describe the review and `--accept-sources`.
