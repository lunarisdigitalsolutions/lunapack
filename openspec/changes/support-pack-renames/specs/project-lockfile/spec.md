# Spec Delta

## ADDED Requirements

### Requirement: Migrate renamed pack records

When LunaPack saves a rename, it SHALL replace the pack ID, source provenance,
`packPath`, and references from other packs in the lock file. It SHALL keep
managed-file ownership and digests. OCI provenance SHALL describe the new release,
not the redirect artifact.

#### Scenario: Migrate a transitive pack

- **WHEN** a locked composite references `old@1.0.0` and `new@1.0.0` replaces it
- **THEN** the next update locks `new@1.0.0` and updates the reference

#### Scenario: Repeat the migration

- **WHEN** the same command runs again
- **THEN** the lock file does not change
