# Spec Delta

## ADDED Requirements

### Requirement: Resolve OCI pack redirects

LunaPack SHALL look for the tag `lunapack-redirect-<version tag>` before it
selects an OCI release. It SHALL follow a redirect only when the artifact is valid
and the new release lists the earlier ID in `replaces`. The lookup SHALL NOT need
registry enumeration. Errors other than a missing tag SHALL NOT select the
earlier release.

#### Scenario: Follow a confirmed redirect

- **WHEN** the repository of `old` redirects version `1.0.0` to `new` and
  `new:1.0.0` lists `old`
- **THEN** LunaPack selects `new:1.0.0` and locks its digests

#### Scenario: Fail to read a redirect

- **WHEN** the registry returns an authorization or network error for the redirect
- **THEN** LunaPack reports the error and does not select `old:1.0.0`

#### Scenario: Use an existing lock

- **WHEN** a lock records `old:1.0.0` and a redirect is published later
- **THEN** the locked digest still resolves unchanged content
