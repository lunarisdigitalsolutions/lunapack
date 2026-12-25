# Spec Delta

## ADDED Requirements

### Requirement: Reject pack-only options for named links

When a reference names a configured link, `luna install` SHALL reject `--dry-run`,
and `luna update` SHALL reject `--dry-run` and `--remove-modified`. LunaPack SHALL
check this for all references before it processes the first one.

#### Scenario: Reject a dry run for a link install

- **WHEN** a user supplies `--dry-run` while installing a named link
- **THEN** LunaPack fails without installing the link or changing project state

#### Scenario: Reject a pack-only option for packs and links together

- **WHEN** a user runs `luna update <pack> <link> --remove-modified`
- **THEN** LunaPack fails without updating the pack or the link

### Requirement: Ignore well-formed pack input for named links

When every reference names a configured link, `luna install` and `luna update`
SHALL ignore well-formed `--parameter` and `--skip-variable` values and
`--no-variables`, and `luna install` SHALL ignore `--destination`, without
applying pack rules about their combination or meaning. LunaPack SHALL reject
malformed parameter and variable input before it changes a link.

#### Scenario: Install a link with options that packs cannot combine

- **WHEN** a user installs only a named link with `--destination` and a remapping,
  or with `--no-variables` and `--skip-variable`
- **THEN** LunaPack installs the link and applies only the remapping

#### Scenario: Reject malformed input for a link

- **WHEN** a user installs or updates a named link with a `--parameter` value that
  is not `<name>=<value>`
- **THEN** LunaPack fails without changing the link or project state
