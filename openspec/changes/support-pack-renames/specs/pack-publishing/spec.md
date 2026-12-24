# Spec Delta

## ADDED Requirements

### Requirement: Publish redirects for replaced packs

For each ID in `replaces`, `luna publish` SHALL verify before uploading that the
same version of that ID is published and that no other pack replaces it. It SHALL
also check write access to each earlier repository before it publishes the new
release. Draft packs SHALL NOT replace published packs. It SHALL
publish and verify the new release before the redirects. It SHALL NOT change the
earlier release.

#### Scenario: Reject a rename with a version bump

- **WHEN** `new@2.0.0` replaces `old` and only `old:1.0.0` is published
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
