# Proposal

## Why

Pack IDs are matched exactly, so renaming a pack breaks project configuration,
locks, composite references, remaps, and script trust. Authors can only avoid
this by keeping the earlier pack folder forever.

## What Changes

- Add optional `replaces` metadata to `pack.yml`. A release redirects the same
  version of each listed ID within its source.
- Follow redirects for local, Git, and OCI sources, and save the new ID in
  `lunapack.yml`, `lunapack-lock.yml`, and user trust.
- Hide replaced releases in discover, search, and completion. Show redirects in
  inspect, outdated, update, and validate.
- Publish an OCI redirect artifact to the repository of each replaced ID.
- Validate that a rename keeps its version, has one replacement, and does not
  coexist with the replaced release.
- Keep redirects between sources, pack splits, and renames combined with a
  version bump out of scope.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `manifest-schemas`: Define `replaces`.
- `pack-catalog`: Hide replaced releases and report redirects.
- `local-pack-lifecycle`: Continue installed packs under their new ID.
- `oci-pack-sources`: Resolve redirect artifacts.
- `pack-publishing`: Publish redirect artifacts.
- `project-lockfile`: Migrate resolved pack records.

## Impact

Manifest, lock, and configuration schema versions do not change. Earlier CLI
versions ignore `replaces`, so CLI support must be released before maintained
packs are renamed.
