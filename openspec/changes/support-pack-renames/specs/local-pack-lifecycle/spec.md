# Spec Delta

## ADDED Requirements

### Requirement: Continue renamed packs

Commands that save project state SHALL migrate every redirect they encounter in
requested roots, dependencies, and locked packs. They SHALL keep the version pin,
destination, remaps, file ownership, and trust. `luna update` SHALL offer a rename
when the version is unchanged. Read-only commands and dry runs SHALL report the
rename without changing state.

#### Scenario: Apply a rename without a version change

- **WHEN** an installed `old@1.0.0` is replaced by `new@1.0.0`
- **THEN** `luna update` saves the new ID and runs no lifecycle hooks

#### Scenario: Apply a rename with a later version

- **WHEN** `new@2.0.0` is also available
- **THEN** `luna update` installs it and runs update hooks only

#### Scenario: Restore a failed migration

- **WHEN** an update that includes a rename fails
- **THEN** project files, configuration, lock, and user trust keep the earlier ID

#### Scenario: Keep the locked source

- **WHEN** another configured source contains an unrelated pack with the new ID
- **THEN** `luna update` keeps the pack from the locked source

#### Scenario: Reject an incomplete rename

- **WHEN** `old@1.0.0` is installed and only `new@1.1.0` replaces `old`
- **THEN** `luna update` fails and changes nothing

#### Scenario: Keep a locked rename

- **WHEN** a locked composite references `old@1.0.0`, the project uses
  `new@1.0.0`, and that version leaves the catalog
- **THEN** LunaPack keeps using the locked release

#### Scenario: Decline a prompted rename

- **WHEN** the user confirms no update in `luna update --prompt`
- **THEN** LunaPack changes nothing

#### Scenario: Confirm another prompted update

- **WHEN** the user declines a rename but confirms another update
- **THEN** LunaPack applies the update and all renames, and reports each rename

#### Scenario: Block a source by policy

- **WHEN** project policy blocks a configured source
- **THEN** LunaPack rejects the command without searching sources for renames

#### Scenario: Detect a changed OCI release

- **WHEN** the locked OCI release of a renamed pack changed in the registry
- **THEN** `luna outdated` reports an integrity violation and `luna update` fails

### Requirement: Reject conflicting renames

LunaPack SHALL merge entries for both IDs when version, destination, and remaps
agree. Otherwise, or when a Luna Link uses the new ID, it SHALL fail before any
change. It SHALL also fail when a requested root was renamed to a release that is
not directly installable, or when a locked pack with the new ID comes from another
source than the rename.

#### Scenario: Install both IDs with different settings

- **WHEN** both IDs are installed with different destinations
- **THEN** LunaPack names both entries and changes nothing
