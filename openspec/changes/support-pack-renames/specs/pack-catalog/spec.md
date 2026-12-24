# Spec Delta

## ADDED Requirements

### Requirement: Redirect replaced releases

A release `new@V` that lists `old` in `replaces` SHALL redirect only `old@V`
within the same source identity. An unversioned request for `old` SHALL select
the latest eligible release of `new` only when the highest known version of `old`
is redirected. LunaPack SHALL follow at most 16 redirects and SHALL reject cycles
and several packs that replace the same release. Draft releases SHALL NOT redirect
consumers.

#### Scenario: Request an exact replaced version

- **WHEN** `new@1.0.0` replaces `old` and a user requests `old@1.0.0`
- **THEN** LunaPack selects `new@1.0.0`

#### Scenario: Request a version that was not renamed

- **WHEN** only `new@2.0.0` replaces `old` and a user requests `old@1.0.0`
- **THEN** LunaPack does not redirect the request

### Requirement: Hide replaced releases

`luna discover`, `luna search`, and shell completion SHALL NOT list replaced
releases, including with `--versions` and `--show-all`. Search MAY match a new
pack by an earlier ID and SHALL label it with that ID.

#### Scenario: Browse a catalog that contains both releases

- **WHEN** a source contains `old@1.0.0` and `new@1.0.0`, which replaces it
- **THEN** discovery lists only `new`

### Requirement: Validate renames

`luna validate` SHALL fail when the source still contains a replaced release or
shows that the earlier ID had releases but never the declared version. It SHALL
warn about releases that are not renamed and versions it cannot verify.

#### Scenario: Validate a combined rename and version bump

- **WHEN** `new@2.0.0` replaces `old` and Git history contains only `old@1.0.0`
- **THEN** validation fails and lists the known versions
