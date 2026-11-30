# Design

## Context

See `proposal.md` for the motivation and the delta specs for the observable
contract. LunaPack already separates portable configuration from resolved lock
state, normalizes source identity through `SourceIdentityNormalizer`, resolves
Git refs to immutable commits, and has a dominant lifecycle-script denial
boundary. The project-policy design builds on those authorities rather than
creating another source comparison or trust system.

`lunapack.yml` is loaded by a tolerant YAML reader, while the published schema
is strict. That permits an additive optional property without a project schema
migration, but a CLI that predates this change will ignore the property.
Blocking policy therefore protects consumers using a policy-aware LunaPack
version; it cannot constrain an older executable.

## Goals / Non-Goals

**Goals:**

- Keep governance portable and reviewable in `lunapack.yml`.
- Evaluate exact normalized identities in planning and against offline lock
  evidence in strict audit.
- Apply blocking findings before source consent, script trust, or mutation.
- Support a staged report-to-block rollout without changing policy semantics
  between modes.
- Represent policy waivers narrowly enough that a waiver cannot become a
  general exception.
- Reuse existing source provenance and lock data without adding lock-state
  policy copies.

**Non-Goals:**

- Organization, enterprise, or inherited policy.
- Signature, identity-provider, pack-publisher, or registry-attestation rules.
- Wildcards, regular expressions, or repository-host grouping in policy version 1.
- A CLI policy editor, policy synchronization service, or policy lock file.
- Sandboxing scripts or replacing source/pack trust.
- Altering `pack.yml`; packs cannot grant themselves policy authority.
- Making old LunaPack binaries enforce a property they do not understand.

## Decisions

### Keep policy above trust in project configuration

The top-level `policy` object is separate from `trust`:

```yaml
schemaVersion: 1
sources:
  - name: engineering
    type: git
    url: https://github.com/acme/engineering-packs
    ref: refs/heads/main
packs: []
policy:
  version: 1
  enforcement: report
  sources:
    allow:
      - type: git
        url: https://github.com/acme/engineering-packs
    deny:
      - type: local
  git:
    requireCommitPin: true
  scripts:
    allowedModes:
      - prompt
      - skip
  waivers:
    - rule: git-commit-pin-required
      subject: git:github.com/acme/engineering-packs#/
      reason: Migration to commit-pinned sources
      expiresOn: 2026-12-31
```

Policy reduces authority; trust grants authority. Combining them would make
portable trust acknowledgements, user trust, and governance rules share one
surface and would increase the chance that a grant accidentally affects a
restriction. A separate `lunapack-policy.yml` was rejected because it would add
a third state document, create new missing/atomicity rules, and be completely
invisible to older CLIs even when `lunapack.yml` is inspected.

The containing document remains schema version `1`; `policy.version` evolves
independently. A present policy without `version` or with an unsupported version
is invalid.

### Use structured exact selectors over source names or patterns

Selectors are type-tagged records. `url` is normalized with the existing Git or
OCI source authority, `path` uses the existing source-path normalization, and
local `path` remains project-relative and slash-only. A selector matches when
all fields it supplies match; omitted `url` or `path` constrains only the
remaining fields. Ref is intentionally absent from selector syntax because pin
policy owns revision requirements.

Policy matching never consumes a configured source name. Renaming a source does
not change its policy result, and an external source proposed under a new name
cannot evade a location rule. Exact selectors avoid the ambiguity and
normalization hazards of URL globs. Version 2 can add a deliberately scoped
pattern language if real repository use requires it.

### Introduce one governance evaluator

Add a policy feature boundary under the CLI's existing governance concerns,
separate from lifecycle-hook execution and source transport. Its responsibilities
are:

1. Convert configured sources, planned external sources, and lock provenance to
   normalized `PolicySourceIdentity` values.
2. Match source allow/deny selectors and pin requirements.
3. Match the selected script mode.
4. Resolve exact waivers.
5. Return deterministic findings independently of enforcement mode.

The result contains one record per rule-and-subject pair:

```text
rule:    project-policy.git-commit-pin-required
subject: git:github.com/acme/engineering-packs#/
state:   active | waived
origin:  pack-source | link-source | external-source | script-mode
message: ...
```

`ProjectPolicy` is a pure validated model. Enforcement is applied by lifecycle
and audit orchestration, not by model matching. This keeps report and block
behavior identical except for the operation outcome.

The `PolicySourceIdentity` location subject excludes mutable refs for
source-allow/deny and Git pin findings. The rule code identifies the pin check,
so one waiver remains valid when a symbolic ref is canonicalized after source
resolution. Script-mode findings use `script-mode:<prompt|run|skip>`.
Active waivers match only this complete rule-and-subject key. Stable ordering
is rule code, canonical subject, then origin.

### Resolve policy at side-effect boundaries

Install, update, link planning, and pack-defined external-source planning use a
policy guard before the operation would contact a source or request source
addition approval. A caller that evaluates several stages combines findings in
a shared operation result so equivalent pack references do not duplicate
diagnostics.

After graph and parameter resolution identify the final source set, planning
performs one complete policy pass. This second pass catches transitive and
external requirements whose identities were unavailable during initial catalog
discovery. A report-only result continues through the existing path. A blocked
result returns before source consent, script trust, hook authorization, managed
files, configuration, or lock mutation.

Script-mode policy is evaluated separately at the start of install, update, and
uninstall lifecycle planning. It must precede `LifecycleHookAuthorizer`,
including `--scripts run`, persisted trust, confirmation, and command
resolution. Existing `trust.deny.scripts` remains independently dominant for
script execution and is not represented as a project-policy waiver.

### Reuse lock provenance for strict audit

Strict audit builds policy source identities from existing records:

- configured pack source identity plus Git/OCI provenance;
- configured link source identity plus effective Git ref;
- each pack's external-source fingerprint, canonical requested ref, and
  resolved commit.

No policy snapshot is copied into `lunapack-lock.yml`. The lock continues to
record what was installed; `lunapack.yml` remains the current governing intent.
Strict audit does not contact remotes or resolve symbolic refs. It compares
configured refs with the pin rule while retaining resolved commits as evidence.

Malformed policy produces the existing operation-error result and exit code `1`.
Unwaived blocking findings join managed-content drift in the integrity result
and exit code `2`. Report-only and waived findings remain visible but do not
change the exit code. `--fail-fast` keeps its existing target-scan behavior.

### Require short-lived exact waivers

Each waiver contains rule, canonical subject, reason, and calendar expiration.
Runtime validation rejects duplicate rule/subject pairs. The evaluator uses the
current UTC date; a waiver is active through `expiresOn` and inactive on the
following day. Expired records remain in policy for review and audit history.

Waivers are exact by design. There is no wildcard, source-name waiver, global
policy bypass, or user-local waiver. A finding remains active if either its
rule or subject differs. This supports temporary migrations but prevents a
source exception from silently covering commit pinning or script-mode policy.

### Keep schema and serialization compatibility additive

Add policy records to `ProjectConfiguration` and the static YAML context. Do
not add policy-derived state to `ProjectLockFile`, user settings, or
`pack.yml`. Extend `projects/schema/lunapack.schema.json` with strict validation.

Omission keeps every model default behavior unchanged. Current schema
validation rejects unknown policy versions, rule codes, selectors, modes, or
waiver values. Runtime reads continue to ignore unknown properties for forward
compatibility in the same way as other project fields.

## Risks / Trade-offs

- [Risk] Older LunaPack versions ignore the additive policy and can bypass its
  blocking intent. → Document the minimum policy-aware CLI version and require
  CI/tooling to install it when policy is relied upon.
- [Risk] Report-only mode can reveal policy debt without reducing authority. →
  Make the default safe for rollout, show every finding, and keep the explicit
  block transition in version-controlled policy.
- [Risk] A source allowed before resolution is still network-dependent or
  compromised. → Policy governs location and revision inputs, not attestation;
  existing transport, digest, authoritative-manifest, and trust controls remain
  active.
- [Risk] Exact source subjects are less convenient for large repository fleets.
  → Prefer a deliberate, explicit version-1 vocabulary over hidden URL globs;
  evaluate pattern syntax only in a later compatible schema revision.
- [Risk] Waiver subjects can drift when source spelling changes. → Use canonical
  output in diagnostics and document exact matching; strict audit then exposes
  the inactive waiver through the underlying finding.
- [Risk] Strict audit policy state differs from the evidence used when content
  was installed. → This is intentional: audit evaluates current project
  governance against installed provenance. No lock snapshot is treated as
  policy authority.
- [Risk] A denied unused configured source can be touched by broad catalog
  discovery. → Evaluate before source access; whether the operation reports
  one or no later source remains subject to existing catalog partial-failure
  behavior, but a blocking finding must prevent that denied access.

## Migration Plan

1. Release additive schema/model support with report enforcement as the default.
2. Document `policy`, canonical subject examples, rollout, downgrade behavior,
   and strict-audit exit semantics.
3. Teams may first add policy and review findings without changing successful
   operations.
4. Teams switch `enforcement` to `block` after resolving or narrowly waiving
   active findings.
5. CI uses a documented policy-aware LunaPack version for strict audit.
6. To disable the feature, remove `policy`; to pause blocking, change
   `enforcement` to `report`. Existing lock state needs no migration.

## Open Questions

None. Organization inheritance is explicitly deferred.
