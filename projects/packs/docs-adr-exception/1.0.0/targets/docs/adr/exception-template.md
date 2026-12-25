---
# Remove the fields that do not apply.
status: '{proposed | accepted | rejected | expired | superseded by ADR-0123}'
date: '{YYYY-MM-DD when this record was last updated}'
owner: '{the person who answers for the exception until it ends}'
approved-by: '{who accepted the exception, and on which date}'
review-by: '{YYYY-MM-DD on which the exception ends or is decided again}'
---

# Exception: {the rule or decision, and where it does not apply}

## Rule or Decision

{Name the rule, guideline, or decision record that this exception departs
from, and link it. Quote the one requirement that is not met.}

## Reason

{Say why the rule cannot be followed here and now. Name the options that were
considered to follow it, and why each of them was set aside.}

## Scope

{Say exactly where the exception applies: which components, repositories,
environments, or customers. Everything outside this scope follows the rule.}

## Risk

{Describe what can go wrong while the exception is in effect, how likely that
is, and who would be affected.}

## Compensating Measure

{Describe what reduces the risk in the meantime, such as an extra check, a
restriction, or closer monitoring, and how to tell that it is in place.}

## Owner and Approval

- Owner: {the person who answers for the exception and for ending it}
- Approved by: {name and role, with the date of the approval}
- Also informed: {everyone who has to know that the rule does not apply here}

## Expiry and Review

{Give the date from `review-by` and say what happens on it. Either the
exception ends because the cause is fixed, or a new record supersedes this one
with a fresh decision. An exception without a date does not end.}

## Way Back

{List the steps that remove the need for the exception, with the work items
that track them.}
