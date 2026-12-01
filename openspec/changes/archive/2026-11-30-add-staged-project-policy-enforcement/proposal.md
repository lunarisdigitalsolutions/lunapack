# Proposal

## Why

Teams cannot currently declare repository-level constraints for acceptable
sources, immutable Git inputs, or lifecycle-script modes. Trust controls who may
execute a script, but it cannot express or report broader project governance,
and strict audit cannot enforce governance against installed provenance.

## What Changes

- Add an optional, independently versioned top-level `policy` object to
  `lunapack.yml`.
- Support source allow/deny rules based on normalized source identities, a
  required-commit setting for Git sources, and an allowed lifecycle-script mode
  set.
- Default policy enforcement to report-only mode, with explicit blocking mode
  for teams ready to gate lifecycle planning.
- Evaluate policy before source consent, script trust, hook execution, or
  project mutation; in blocking mode, user trust and `--scripts run` cannot
  override a project-policy denial.
- Add exact, expiring waivers that require a rule, normalized subject, and
  reason.
- Evaluate locked provenance during `luna audit --strict`; blocking,
  unwaived policy findings contribute to the existing integrity-violation exit
  code.
- Preserve projects without policy and defer organization-wide inheritance.

## Capabilities

### New Capabilities

- `project-policy`: define, validate, resolve, waive, and report repository-level
  source, Git pinning, and script-mode policy.

### Modified Capabilities

- `cli-project-configuration`: preserve optional portable policy when project
  state is read and written.
- `manifest-schemas`: add the versioned project-policy structure to the
  `lunapack.yml` schema without changing the containing document's version.
- `local-pack-lifecycle`: apply policy findings during install/update planning,
  script-mode selection, and strict audit.

## Impact

- Affects `ProjectConfiguration`, `ProjectStateStore`, YAML serialization, and
  `projects/schema/lunapack.schema.json`.
- Adds a policy evaluator around normalized Git, local, and OCI source
  identities and a stable finding/waiver model.
- Integrates with pack and link planning, external-source approval,
  lifecycle-hook authorization, and strict audit.
- Requires CLI unit, security, schema, and process coverage for compatibility,
  report-only behavior, blocking precedence, waiver scope and expiry, and audit
  exit codes.
- Requires public policy/configuration guidance, internal architecture
  documentation, an ADR for the governance boundary, and an external CLI
  changelog entry.
