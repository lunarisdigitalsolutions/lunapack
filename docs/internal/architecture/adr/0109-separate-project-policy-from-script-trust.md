---
status: accepted
date: 2026-11-30
decision-makers:
  - Lunaris Engineering
---

# ADR-0109: Separate Project Policy From Script Trust

## Context and Problem Statement

LunaPack had portable and user-scoped script trust plus dominant script denial,
but no repository-owned rule that could constrain source selection, mutable Git
refs, or lifecycle script modes before authorization. A policy capability needs
to reduce authority without becoming another trust grant and needs to apply to
both planned and installed provenance.

## Decision Drivers

- Keep repository governance portable, reviewable, and separate from user
  acknowledgement.
- Match normalized source identity rather than mutable display names.
- Prevent project, user, source, pack, or invocation approval from overriding a
  blocking policy.
- Permit report-first rollout without changing finding identity after blocking
  enforcement begins.
- Reuse lock provenance during offline strict audit.
- Preserve version-1 project configuration compatibility and defer inherited
  organization policy.

## Considered Options

- Add top-level `policy` to `lunapack.yml`.
- Add governance fields below `trust.policy`.
- Create a separate `lunapack-policy.yml`.

## Decision Outcome

Chosen option: "Add top-level `policy` to `lunapack.yml`", because governance
restricts authority while trust grants authority, and both consumers and older
CLIs should continue to see one portable project document.

Policy has an independent `version`. Version 1 supports `report` and `block`
enforcement, exact normalized selectors for local, Git, and OCI sources,
Git commit-pin requirements, allowed lifecycle script modes, and exact
expiring waivers. Deny selectors win over allow selectors. An allow collection,
when present, constrains every source not matched by it.

Policy is evaluated at planning boundaries before source access, source-addition
consent, script trust, executable resolution, hook execution, or project
mutation. A blocking finding cannot be overridden by `--scripts run`,
portable/user trust, or interactive confirmation. Existing script denial remains
an independent dominant trust restriction.

Strict audit evaluates the current policy against configured and locked
provenance without network access. Blocking active findings use the existing
integrity-violation result; report-only and waived findings remain visible
without changing an otherwise clean audit result.

Source selectors use `SourceIdentityNormalizer`; source names never participate
in policy identity. Selectors are exact structured values. Version 1 excludes
URL globs, regular expressions, repository-host inheritance, attestation, and
organization policy.

### Consequences

- Good, because policy and trust have distinct data and authorization
  responsibilities.
- Good, because a source rename does not evade a location rule.
- Good, because the same evaluator produces planning and strict-audit findings.
- Good, because omitted policy preserves prior project behavior.
- Bad, because older CLIs ignore an additive field and cannot enforce it;
  automation must run a policy-aware CLI version.
- Bad, because exact selector lists require explicit maintenance for each
  source location.

### Confirmation

Schema and state-store tests verify version-1 compatibility and round-trip
preservation. Evaluator unit tests verify normalized selector matching, deny
precedence, pinning, script modes, exact expiry, and deterministic deduplication.
Lifecycle security and CLI process tests verify side-effect boundaries,
non-bypass by trust, and strict-audit exit behavior.

## Pros and Cons of the Options

### Top-level `policy` in `lunapack.yml`

- Good, because existing project state remains one portable configuration
  document.
- Good, because schema versioning and tolerant optional-field reads already
  exist at this boundary.
- Bad, because old binaries can ignore the additive field.

### `trust.policy`

- Good, because script-mode rules are physically near current authorization.
- Bad, because source allow/deny and waivers would appear to be user trust.
- Bad, because it increases the chance that positive grants weaken governance.

### Separate `lunapack-policy.yml`

- Good, because governance ownership can be separated with repository policy.
- Bad, because it adds missing-file, atomic-update, and migration behavior.
- Bad, because older CLIs would have no visible signal in the existing project
  configuration.

## More Information

See
[ADR-0056](0056-normalized-source-fingerprint-authority.md),
[ADR-0060](0060-make-script-denial-dominant.md),
[ADR-0074](0074-evolve-yaml-schemas-compatibly.md), and
[ADR-0099](0099-define-strict-audit-exit-codes.md).
