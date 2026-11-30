# Spec Delta

## ADDED Requirements

### Requirement: Represent versioned project policy

The version-1 `lunapack.yml` schema SHALL allow one optional top-level
`policy` object. A present policy SHALL require integer `version: 1`, SHALL
allow `enforcement` values `report` and `block`, and SHALL default omitted
enforcement to `report`. Unknown policy properties SHALL be invalid in
current-schema validation.

#### Scenario: Validate policy with omitted defaults

- **WHEN** a version-1 project configuration contains only `policy.version: 1`
- **THEN** schema validation succeeds and policy evaluation uses report
  enforcement with no rules

#### Scenario: Validate blocking policy

- **WHEN** a policy declares version `1` and `enforcement: block`
- **THEN** schema validation succeeds

#### Scenario: Reject unsupported policy version

- **WHEN** a policy declares a version other than integer `1`
- **THEN** schema validation fails

#### Scenario: Preserve documents without policy

- **WHEN** an existing valid version-1 project configuration omits `policy`
- **THEN** schema validation succeeds without a project schema migration

### Requirement: Represent normalized source selectors

The project schema SHALL define `policy.sources.allow` and `deny` as unique
arrays of source selectors. Each selector SHALL require `type` from `local`,
`git`, or `oci`; a `local` selector MAY use only `path`, while `git` and `oci`
selectors MAY use only normalized `url` and `path` constraints. Invalid or
unsafe source locations SHALL fail schema validation.

#### Scenario: Validate a local selector

- **WHEN** a selector declares `type: local` and a safe project-relative path
- **THEN** schema validation accepts the selector

#### Scenario: Validate a remote selector

- **WHEN** a Git or OCI selector declares a valid credential-free URL and
  optional normalized path
- **THEN** schema validation accepts the selector

#### Scenario: Reject a selector field for the wrong type

- **WHEN** a local selector supplies `url` or a remote selector supplies an
  unsupported property
- **THEN** schema validation fails

#### Scenario: Reject duplicate selectors

- **WHEN** an allow or deny collection contains the same selector twice
- **THEN** schema validation fails

### Requirement: Represent Git and script policy rules

The project schema SHALL allow `policy.git.requireCommitPin` as a Boolean.
It SHALL allow `policy.scripts.allowedModes` as a non-empty, unique subset of
`prompt`, `run`, and `skip`. Omitted rule objects or properties SHALL impose no
corresponding restriction.

#### Scenario: Validate all script modes

- **WHEN** `allowedModes` contains unique supported script modes
- **THEN** schema validation succeeds

#### Scenario: Reject an empty or unknown mode list

- **WHEN** `allowedModes` is empty, duplicated, or includes another value
- **THEN** schema validation fails

#### Scenario: Default omitted Git pinning

- **WHEN** `policy.git.requireCommitPin` is omitted
- **THEN** schema validation succeeds and runtime policy does not require a
  commit ref

### Requirement: Represent exact expiring waivers

The project schema SHALL allow `policy.waivers` as unique records containing a
supported policy rule code, non-empty canonical `subject`, non-empty `reason`,
and an ISO calendar `expiresOn` value. Policy records with missing values,
unknown rule codes, duplicate complete records, or invalid dates SHALL fail
validation.

#### Scenario: Validate a scoped waiver

- **WHEN** a waiver contains a supported rule, canonical subject, reason, and
  valid calendar date
- **THEN** schema validation accepts the waiver

#### Scenario: Reject an unknown rule

- **WHEN** a waiver names a rule code outside the version-1 policy vocabulary
- **THEN** schema validation fails

#### Scenario: Reject an incomplete waiver

- **WHEN** a waiver omits subject, reason, or expiration
- **THEN** schema validation fails
