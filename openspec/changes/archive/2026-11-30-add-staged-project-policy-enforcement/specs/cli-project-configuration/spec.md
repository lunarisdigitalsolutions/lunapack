# Spec Delta

## ADDED Requirements

### Requirement: Preserve portable project policy

Commands that read and persist `lunapack.yml` SHALL preserve a valid top-level
project `policy` object when that command does not edit policy. Initialization
SHALL omit the optional object, and an existing project configuration without
policy SHALL remain valid.

#### Scenario: Preserve policy during an unrelated source update

- **WHEN** a user adds, removes, renames, or configures a source in a project
  with valid policy
- **THEN** LunaPack retains the complete policy object in `lunapack.yml`

#### Scenario: Preserve policy during a pack update

- **WHEN** install or update persists new pack state in a policy-bearing project
- **THEN** LunaPack retains the policy rules and waivers without reinterpretation
  or default expansion

#### Scenario: Initialize without policy

- **WHEN** a user initializes a project
- **THEN** the generated version-1 `lunapack.yml` omits `policy`

#### Scenario: Load legacy configuration

- **WHEN** a valid existing configuration omits the optional project policy
- **THEN** loading and later state persistence succeed without a migration

### Requirement: Reject invalid policy atomically

Project-policy validation SHALL occur with normal project-state validation
before a configuration or lifecycle command mutates files. If policy is invalid,
LunaPack SHALL report the policy error and preserve `lunapack.yml`,
`lunapack-lock.yml`, managed files, and unrelated source or trust state.

#### Scenario: Reject policy and preserve state

- **WHEN** a lifecycle or configuration command loads a project with an invalid
  policy version, selector, mode, or waiver
- **THEN** LunaPack returns a non-success result without changing project state

#### Scenario: Validate all changes before persistence

- **WHEN** a configuration command would preserve valid policy but another
  requested change is invalid
- **THEN** LunaPack writes neither the requested change nor a partial
  normalization of policy
