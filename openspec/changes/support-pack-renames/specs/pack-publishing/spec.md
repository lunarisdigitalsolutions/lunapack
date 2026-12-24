# Spec Delta

## ADDED Requirements

### Requirement: Publish redirects for replaced packs

For each ID in `replaces`, `luna publish` SHALL verify before uploading that the
same version of that ID is published and that no other pack replaces it. It SHALL
also check write access to each earlier repository before it publishes the new
release. Draft packs SHALL NOT replace published packs. It SHALL
publish and verify the new release before the redirects. It SHALL NOT change the
earlier release.

When the target source has no repository for an earlier ID, `luna publish` SHALL
publish the new release without a redirect for that ID and SHALL report the ID.
It SHALL treat the repository as absent only when the registry answers the tag
list of that repository with "not found" or with no tags. Any other answer SHALL
count as an existing repository.

#### Scenario: Reject a rename with a version bump

- **WHEN** `new@2.0.0` replaces `old` and only `old:1.0.0` is published
- **THEN** publication fails and uploads nothing

#### Scenario: Publish to a source that never contained the earlier ID

- **WHEN** `new@1.0.0` replaces `old` and the target source has no `old`
  repository
- **THEN** publication succeeds, adds no redirect, and reports that `old` was
  never published in that source

#### Scenario: Redirect only the earlier IDs that the source contains

- **WHEN** `new@1.0.0` replaces `old` and `older`, and the target source contains
  only `old:1.0.0`
- **THEN** publication redirects `old:1.0.0` and reports that `older` was never
  published in that source

#### Scenario: Keep the error when the tag list is not available

- **WHEN** `old:1.0.0` is not found and the registry denies the tag list of `old`
- **THEN** publication fails and uploads nothing

#### Scenario: Reject missing write access

- **WHEN** the credentials cannot write to the repository of an earlier ID
- **THEN** publication fails before the new release is published

#### Scenario: Keep a redirect added by another publisher

- **WHEN** another redirect for the same release appears before publication ends
- **THEN** LunaPack reports the conflict and does not replace that redirect

#### Scenario: Report a partial publication

- **WHEN** the new release is published but a redirect fails
- **THEN** LunaPack returns nonzero and lists the missing redirect

## MODIFIED Requirements

### Requirement: Reject existing versions without overwriting

Normal publication SHALL fail if the target version tag already exists,
including an incompatible artifact or an identical prior release. Luna SHALL
not silently move version tags or offer an overwrite shortcut. It SHALL
explain that releases are immutable and instruct the author to increment the
manifest version. When the manifest declares `replaces`, Luna SHALL accept an
existing release whose pack content digest matches, so that a repeated run can add
missing redirects.

#### Scenario: Republish unchanged version

- **WHEN** `dotnet-project:1.4.0` already exists in the target repository and its
  manifest does not declare `replaces`
- **THEN** publication returns nonzero and leaves the existing tag/digest unchanged

#### Scenario: Complete missing redirects

- **WHEN** an identical release that declares `replaces` already exists
- **THEN** Luna leaves the release unchanged and publishes the missing redirects

#### Scenario: Encounter an existing incompatible tag

- **WHEN** another artifact already occupies the requested version tag
- **THEN** Luna rejects publication rather than replacing that artifact
