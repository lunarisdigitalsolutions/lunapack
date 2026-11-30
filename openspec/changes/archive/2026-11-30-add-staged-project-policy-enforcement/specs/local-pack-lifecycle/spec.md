# Spec Delta

## ADDED Requirements

### Requirement: Evaluate source policy during planning

Install, update, and link planning SHALL evaluate project source and Git-pin
policy for every source identity that the operation would consume. LunaPack
SHALL perform the check before contacting a denied source, prompting to add a
missing external source, authorizing scripts, or mutating project state.

#### Scenario: Reject a denied source before access

- **WHEN** blocking policy denies the normalized identity of a source required
  by an install plan
- **THEN** LunaPack reports the finding before remote source access or project
  mutation and does not continue that plan

#### Scenario: Warn and continue for an unpinned source

- **WHEN** report-only policy requires commit pins and a plan consumes a Git
  branch
- **THEN** LunaPack reports the finding and continues source planning

#### Scenario: Check a missing external source before consent

- **WHEN** a pack-defined external source would be added to the workspace and
  violates blocking policy
- **THEN** LunaPack does not prompt for source addition and leaves project state
  unchanged

#### Scenario: Check a planned link

- **WHEN** a configured link consumes a source or Git ref that violates policy
- **THEN** planning reports or blocks the finding before target mutation

### Requirement: Preserve report-only planning compatibility

Report enforcement SHALL emit policy warnings while preserving the operation's
existing result when no independent planning, trust, validation, or
transaction error occurs. A report-only dry run SHALL present the findings and
complete without changing project state.

#### Scenario: Complete a report-only plan

- **WHEN** a valid install or update plan has only report-only policy findings
- **THEN** LunaPack reports every unwaived finding and completes the plan under
  existing lifecycle rules

#### Scenario: Preview report-only findings

- **WHEN** a dry run produces report-only findings
- **THEN** the dry run reports them without executing hooks or changing project
  files, configuration, or lock state

### Requirement: Stop blocked plans before side effects

Blocking enforcement SHALL make an unwaived policy finding a non-success plan
result before script authorization, hook execution, managed-file mutation,
source addition, or project-state persistence. Trust, `--scripts run`, and
interactive approval SHALL NOT bypass the policy result.

#### Scenario: Block before source consent

- **WHEN** a missing external source has a blocking policy finding
- **THEN** LunaPack returns non-success without asking for source-addition
  consent or recording the source

#### Scenario: Block before script trust

- **WHEN** a plan has a blocking policy finding and also resolves a matching
  source or pack trust grant
- **THEN** LunaPack stops the plan without using the grant to continue

#### Scenario: Preserve prior state after blocking

- **WHEN** a blocking policy finding occurs during install or update planning
- **THEN** LunaPack leaves managed files, `lunapack.yml`, and
  `lunapack-lock.yml` unchanged

### Requirement: Apply script-mode policy to lifecycle commands

Install, update, and uninstall SHALL evaluate the selected lifecycle-script
mode against project policy. Report enforcement SHALL continue with the normal
authorization path; block enforcement SHALL stop the operation before script
trust or command resolution.

#### Scenario: Block run mode before authorization

- **WHEN** blocking policy excludes `run` and an install or update selects
  `--scripts run`
- **THEN** LunaPack rejects the command before consent, persisted trust, or
  executable resolution

#### Scenario: Permit skip mode for cleanup

- **WHEN** policy permits `skip` and a user uninstalls with `--scripts skip`
- **THEN** LunaPack applies the existing digest-protected uninstall flow without
  authorizing scripts

#### Scenario: Report a disallowed uninstall mode

- **WHEN** report-only policy excludes the selected uninstall script mode
- **THEN** LunaPack reports the mode finding and continues existing uninstall
  authorization

### Requirement: Evaluate policy against strict-audit lock evidence

`luna audit --strict` SHALL evaluate project policy using the configured
identities, Git refs, and external-source evidence recorded in
`lunapack.yml` and `lunapack-lock.yml`. This SHALL require no network access
and SHALL not mutate project state. A policy does not apply to managed content
that has no source-policy or Git-ref subject.

#### Scenario: Audit denied installed provenance

- **WHEN** blocking policy denies a normalized source identity recorded by an
  installed pack or link
- **THEN** strict audit reports the source-policy violation

#### Scenario: Audit external-source pinning

- **WHEN** policy requires Git commit pins and locked external-source evidence
  records a symbolic ref
- **THEN** strict audit reports the commit-pin violation without contacting the
  remote

#### Scenario: Preserve offline strict audit

- **WHEN** strict audit evaluates policy
- **THEN** it uses only loaded project and lock state and performs no network
  resolution

### Requirement: Map strict policy findings to audit outcomes

Strict audit SHALL report every unwaived policy finding. Blocking, unwaived
policy findings SHALL contribute to the existing integrity-violation outcome;
report-only or waived findings SHALL NOT fail an otherwise clean strict audit.
Malformed or unsupported policy SHALL remain an operation error.

#### Scenario: Return integrity failure for blocking policy

- **WHEN** strict audit completes with one or more unwaived policy findings
  under block enforcement and no operation error
- **THEN** it returns exit code `2`

#### Scenario: Preserve success for report-only policy

- **WHEN** strict audit has only report-only policy findings and every locked
  target matches
- **THEN** it reports the findings and returns exit code `0`

#### Scenario: Preserve success for waived blocking policy

- **WHEN** every blocking policy finding is covered by an active exact waiver
  and managed targets match
- **THEN** strict audit reports the waivers and returns exit code `0`

#### Scenario: Return operation error for invalid policy

- **WHEN** strict audit cannot load or validate project policy
- **THEN** it reports an operation error and returns exit code `1`

### Requirement: Keep fail-fast limited to managed-target scanning

`--fail-fast` SHALL retain its existing target-scan behavior. Strict audit
SHALL still evaluate and report the complete deterministic policy result; a
policy finding SHALL NOT silently make one lock target replace another during
integrity scanning.

#### Scenario: Report all policy findings with fail-fast

- **WHEN** strict audit uses `--fail-fast` and multiple policy findings exist
- **THEN** it reports all deterministic policy findings before applying the
  existing fail-fast managed-target scan
