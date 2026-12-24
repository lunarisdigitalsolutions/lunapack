# Tasks

## 1. Declaration and resolution

- [x] 1.1 Add `replaces` to the pack schema, manifest model, and validation.
- [x] 1.2 Resolve redirects, chains, cycles, and ambiguous claims in the catalog.
- [x] 1.3 Hide replaced releases in discover, search, and completion.

## 2. Consumer state

- [x] 2.1 Migrate configuration, lock, remaps, and project trust.
- [x] 2.2 Carry user trust after the project transaction succeeds.
- [x] 2.3 Restore the earlier state when an operation fails.
- [x] 2.4 Report renames in install, update, outdated, inspect, and validate.

## 3. OCI

- [x] 3.1 Define and validate the redirect artifact.
- [x] 3.2 Follow redirects by direct lookup, without registry enumeration.
- [x] 3.3 Publish redirects after the new release and support repeated runs.

## 4. Validation and documentation

- [x] 4.1 Validate version matches with the source and its Git history.
- [x] 4.2 Test local, Git, and OCI renames with `dotnet test projects/cli/src/Lunapack.slnx`.
- [x] 4.3 Document the manifest, rename guide, commands, ADR, and changelog.
