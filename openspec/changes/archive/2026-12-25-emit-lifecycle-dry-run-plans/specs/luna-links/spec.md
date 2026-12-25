# Spec Delta

## MODIFIED Requirements

### Requirement: Reject pack-only options for named links

When a reference names a configured link, `luna install` SHALL reject `--dry-run`,
and `luna update` SHALL reject `--dry-run` and `--remove-modified`. When a
reference names an installed link, `luna uninstall` SHALL reject `--dry-run`.
LunaPack SHALL check this for all references before it processes the first one.

#### Scenario: Reject a dry run for a link install

- **WHEN** a user supplies `--dry-run` while installing a named link
- **THEN** LunaPack fails without installing the link or changing project state

#### Scenario: Reject a pack-only option for packs and links together

- **WHEN** a user runs `luna update <pack> <link> --remove-modified`
- **THEN** LunaPack fails without updating the pack or the link

#### Scenario: Reject a dry run for a link uninstall

- **WHEN** a user supplies `--dry-run` while uninstalling an installed link, also
  together with a pack
- **THEN** LunaPack fails without removing the link or the pack
