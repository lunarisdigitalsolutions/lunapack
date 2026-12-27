# Local pack lifecycle

## ADDED Requirements

### Requirement: Promote an installed dependency to a requested pack

LunaPack SHALL add a compatible installed dependency to `lunapack.yml` as a
requested root at its locked release. LunaPack SHALL validate project policy,
the recorded source and release, and direct installability. Promotion SHALL
preserve the lock, managed targets and ownership, and local edits without
rendering files, approving external sources, or running hooks.

#### Scenario: Promote the locked release

- **WHEN** `luna install <pack-id>` names a directly installable dependency
  already in the lock
- **THEN** LunaPack adds the root using the locked destination and release
  even if a newer release is available
- **AND** it records a version pin only if an exact version was requested

#### Scenario: Preview a promotion

- **WHEN** the same request includes `--dry-run`
- **THEN** LunaPack reports the locked release and the proposed addition
  without writing files or state, prompting for parameters, or running hooks

#### Scenario: Reject an incompatible promotion

- **WHEN** the request specifies a different version or destination, or
  supplies parameter, variable, adoption, or remapping options
- **THEN** LunaPack rejects the request before mutation and identifies how
  to request the installed dependency as it is

#### Scenario: Reject a dependency whose recorded release cannot be installed directly

- **WHEN** policy blocks the promotion, the recorded source or release cannot
  be verified, or the release is not directly installable
- **THEN** LunaPack reports the reason and leaves the workspace unchanged

#### Scenario: Uninstall one of the roots after promotion

- **WHEN** either the promoted dependency or its original dependent root is
  uninstalled
- **THEN** LunaPack keeps the dependency and its files while another
  requested root still requires it
