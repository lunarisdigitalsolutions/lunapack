---
status: accepted
date: 2027-01-02
---

# Report PR dependency licenses in the Actions summary

## Context and Problem Statement

GitHub restricts `pull_request_target` by default on public repositories. The
dependency license workflow failed to start, so it could not report new or
upgraded dependencies that need license review. The review should remain
advisory and should not require write access to pull requests.

## Decision Drivers

- Run the review on public pull requests under the default Actions policy.
- Keep the review script and license policy on the exact PR base commit.
- Review head lockfiles without checking out or executing the head.

## Considered Options

- Use `pull_request` and report through the Actions job summary.
- Enable `pull_request_target` and retain the bot comment.

## Decision Outcome

Use `pull_request` with read-only `contents` permission. Check out the event's
base SHA without persisting credentials, fetch the PR head ref, and confirm
both commits match the event before running the base script. The script reads
head lockfiles from Git objects. The workflow uses no repository secrets.
No Actions policy change is required.

### Consequences

Contributors open the Actions run summary for findings and review status.
The workflow does not create or update a PR comment.

On `pull_request`, the PR can change the workflow definition. The revision
checks describe how this workflow is written, so keep the check advisory and
non-required. Fork PRs normally have restricted tokens and no repository
secrets; same-repository PRs do not get those fork-specific protections.
Review changes to the workflow, scanner, and license policy before merging.

Checkout and scanner failures are advisory and reported as incomplete in the
summary. Their step time limits leave time to write that summary within the
job limit. GitHub cancellation or a hard job timeout can prevent that step
from running.

### Confirmation

Check that the **Advisory dependency license review** job runs on a PR and
displays **New and upgraded dependency licenses** in its summary. The focused
license tests verify findings and summary output.
