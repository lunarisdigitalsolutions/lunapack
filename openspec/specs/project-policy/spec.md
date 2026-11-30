# project-policy Specification

## Purpose

Define the portable governance contract that lets a repository constrain LunaPack
source consumption, Git revision selection, and lifecycle-script modes.

## Requirements

### Requirement: Define optional project policy

`lunapack.yml` SHALL allow one optional top-level `policy` object. A present
policy SHALL require integer version `1`; an omitted policy SHALL mean no
project-policy rules apply. The containing project configuration SHALL retain
its existing schema version.

#### Scenario: Preserve a project without policy

- **WHEN** a valid project configuration omits `policy`
- **THEN** LunaPack preserves the existing source, planning, trust, script, and
  audit behavior

#### Scenario: Accept version-one policy

- **WHEN** a version-1 project configuration contains a `policy.version` value
  of `1`
- **THEN** the project configuration remains a valid version-1 document

#### Scenario: Reject an unknown policy version

- **WHEN** a project policy declares a version other than `1`
- **THEN** LunaPack rejects the configuration before planning or strict audit

### Requirement: Default policy to report-only enforcement

Policy `enforcement` SHALL accept `report` or `block`. Omission SHALL default to
`report`. LunaPack SHALL NOT mutate the default value into an explicitly
persisted policy property during an unrelated state update.

#### Scenario: Report by default

- **WHEN** a policy omits `enforcement` and a rule produces a finding
- **THEN** LunaPack reports the finding without treating it as a blocking
  failure

#### Scenario: Select blocking enforcement

- **WHEN** a policy explicitly sets `enforcement: block` and an unwaived rule
  produces a finding
- **THEN** LunaPack treats the finding as a blocking policy violation

### Requirement: Match normalized source identities

Source selectors SHALL identify `local`, `git`, or `oci` sources by their
normalized identity fields. A selector SHALL require `type`; `url` and `path`
are optional constraints when valid for that type. A selector SHALL match only
when every supplied field matches. Source names SHALL NOT participate in
policy matching.

#### Scenario: Match a normalized Git repository

- **WHEN** a Git source policy selector supplies a URL that differs from a
  consumed source only in supported spelling normalization
- **THEN** LunaPack treats the selector and source as the same repository
  identity

#### Scenario: Match a constrained repository path

- **WHEN** a selector supplies a normalized repository path
- **THEN** LunaPack matches only source identities with that exact path

#### Scenario: Ignore a renamed source

- **WHEN** a configured source is renamed without changing its location
- **THEN** the same source policy selector continues to match it

#### Scenario: Reject an invalid selector

- **WHEN** a policy selector contains a property unsupported for its source
  type or an invalid location/path value
- **THEN** project-configuration validation fails

### Requirement: Compose source allow and deny rules monotonically

A policy MAY contain source `allow` and `deny` selector collections. Deny SHALL
win when selectors from both collections match. When `allow` is present, a
source with no matching allow selector SHALL produce a not-allowed finding.
When `allow` is omitted, absence of a deny match SHALL impose no source
restriction.

#### Scenario: Apply deny after allow

- **WHEN** one allow selector and one deny selector match the same consumed
  source
- **THEN** LunaPack reports the source-denied rule

#### Scenario: Reject a source outside the allow list

- **WHEN** a policy contains an allow list and a consumed source matches no
  entry
- **THEN** LunaPack reports a source-not-allowed finding

#### Scenario: Preserve sources when no restriction matches

- **WHEN** a source policy has no allow list and no deny selector matches the
  consumed source
- **THEN** no source-policy finding is produced

### Requirement: Apply policy to every consumed source

LunaPack SHALL evaluate source policy for configured pack and link sources and
for pack-defined external sources that enter a resolved plan. Strict audit
SHALL evaluate the configured identities and external-source provenance
recorded in the lock file. Proposed missing external sources SHALL be evaluated
before source-addition consent.

#### Scenario: Check a proposed external source before approval

- **WHEN** planning discovers a missing external Git source and the policy
  denies its normalized identity
- **THEN** LunaPack reports or blocks the finding before prompting to add the
  source

#### Scenario: Check locked external provenance

- **WHEN** strict audit reads an external-source lock record whose normalized
  identity is denied
- **THEN** the policy evaluator reports the source-denied finding against the
  owning pack and external-source alias

#### Scenario: Check a Git link source

- **WHEN** planning or strict audit processes a configured source used by a
  Git-backed link
- **THEN** the same source rules apply as for pack discovery

### Requirement: Require immutable Git refs when configured

The policy property `git.requireCommitPin` SHALL be Boolean and SHALL default to
false. When true, each Git source used by a plan or represented by strict-audit
lock evidence SHALL provide a full 40- or 64-character hexadecimal ref.
Resolving a symbolic ref to an immutable commit SHALL NOT satisfy the
configured-ref requirement.

#### Scenario: Accept an exact commit ref

- **WHEN** Git pinning is required and a consumed source uses a full commit
  hash
- **THEN** no commit-pin finding is produced

#### Scenario: Reject a symbolic ref

- **WHEN** Git pinning is required and a consumed source uses a branch or tag
  ref even though it resolves to a commit
- **THEN** LunaPack reports a git-commit-pin-required finding for the source

#### Scenario: Reject an omitted Git ref

- **WHEN** Git pinning is required and a consumed source relies on remote HEAD
- **THEN** LunaPack reports a git-commit-pin-required finding for the source

#### Scenario: Audit locked symbolic provenance

- **WHEN** strict audit evaluates locked Git provenance that records a branch
  ref and a resolved commit
- **THEN** the symbolic requested ref still produces a commit-pin finding

### Requirement: Restrict lifecycle script modes

The optional policy property `scripts.allowedModes` SHALL contain unique values
from `prompt`, `run`, and `skip`. LunaPack SHALL evaluate the selected
invocation mode before script trust, source or pack grants, interactive
confirmation, command resolution, hook execution, and project mutation.

#### Scenario: Block a disallowed run mode

- **WHEN** blocking policy allows only `prompt` and `skip`, and a lifecycle
  command selects `--scripts run`
- **THEN** policy rejects the mode before trust or lifecycle authorization can
  permit script execution

#### Scenario: Preserve a permitted default mode

- **WHEN** the policy permits `prompt` and the command uses its default script
  mode
- **THEN** normal trust and confirmation behavior remains available

#### Scenario: Report a disallowed mode without blocking

- **WHEN** report enforcement contains `scripts.allowedModes` that excludes the
  selected mode
- **THEN** LunaPack reports the script-mode-not-allowed finding and continues
  with existing lifecycle authorization

### Requirement: Keep policy denial above trust authority

A blocking project-policy finding SHALL take precedence over every invocation
script mode, portable or user trust grant, source grant, pack grant, and
interactive script approval. Trust SHALL NOT convert a denied source or
disallowed script mode into an authorized lifecycle action.

#### Scenario: Prevent trust from overriding a source denial

- **WHEN** blocking policy denies a source and the current user trusts that
  source or one of its packs
- **THEN** LunaPack blocks the affected plan without using the trust grant

#### Scenario: Prevent run mode from overriding pin policy

- **WHEN** blocking policy requires a commit pin but the plan selects a Git
  branch and uses `--scripts run`
- **THEN** LunaPack blocks the affected plan before script authorization

### Requirement: Record narrowly scoped policy waivers

A policy MAY contain waivers with a supported rule code, an exact canonical
subject, a non-empty reason, and an ISO calendar expiration date. A waiver
SHALL apply only to the same rule and subject, SHALL be unique by that pair, and
SHALL remain active through its expiration date in UTC. Expired or mismatched
waivers SHALL NOT suppress a finding.

#### Scenario: Apply an exact active waiver

- **WHEN** a finding has the same rule code and canonical subject as a
  non-expired waiver
- **THEN** LunaPack marks the finding as waived and does not count it as a
  blocking violation

#### Scenario: Reject a duplicate waiver scope

- **WHEN** two waivers use the same rule code and canonical subject
- **THEN** project-policy validation fails

#### Scenario: Keep an expired finding active

- **WHEN** the current UTC date is after a waiver's expiration date
- **THEN** the waiver does not suppress the underlying finding

#### Scenario: Keep waivers rule-specific

- **WHEN** an active waiver matches a source-denied finding but a different
  rule produces a finding for the same source
- **THEN** the waiver suppresses only the source-denied finding

### Requirement: Report deterministic policy findings

Every policy finding SHALL include a stable rule code, severity, canonical
subject, and human-readable message. Report-only and blocking evaluations SHALL
use the same finding identity. Repeated encounters with one rule and subject
during an operation SHALL produce at most one active finding.

#### Scenario: Deduplicate one plan subject

- **WHEN** multiple pack references consume the same denied source
- **THEN** LunaPack reports one finding for that source and rule

#### Scenario: Keep report and block identity stable

- **WHEN** the same policy finding is evaluated under report and block
  enforcement in otherwise equivalent operations
- **THEN** its rule code and canonical subject remain unchanged
