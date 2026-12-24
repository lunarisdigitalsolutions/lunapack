---
status: accepted
date: 2026-12-24
decision-makers:
  - Lunaris Engineering
---

# ADR-0123: Skip Redirects for Packs a Registry Never Contained

## Context and Problem Statement

[ADR-0119](0119-redirect-renamed-packs-from-the-new-release.md) requires that
`luna publish` finds the same version of every ID in `replaces` before it
publishes the new release. A registry that never contained the earlier ID
cannot pass this check. This blocks the first publication of a catalog to a new
registry, although no consumer of that registry can have installed the earlier
ID from it.

How can Luna publish a renamed pack to such a registry and still reject a rename
that is combined with a version bump?

## Decision Drivers

- A renamed pack can be published to a registry that never contained the
  earlier ID.
- A wrong version is still an error.
- Registries answer a missing tag and a missing repository in different ways.
  A wrong guess must not hide an error.
- Repeated runs keep adding missing redirects.

## Considered Options

- Skip an earlier ID when its tag list is "not found" or empty.
- Skip an earlier ID when the manifest lookup returns `NAME_UNKNOWN`.
- Add a command option that skips the check.

## Decision Outcome

Chosen option: "Skip an earlier ID when its tag list is 'not found' or empty,"
because the tag list is the only request whose answer is about the repository
and not about one tag.

When `old:V` is not found, Luna lists the tags of the `old` repository:

- **"Not found" (HTTP 404) or a list without tags:** the repository is absent.
  Luna publishes `new:V`, adds no redirect for `old`, and reports that `old` was
  never published in the source.
- **A list with tags:** the repository exists without `V`. Publication fails as
  before.
- **Any other answer**, for example denied access, a timeout, or a list above
  the resource limit: Luna cannot tell. Publication fails as before.

All other checks of ADR-0119 stay. Luna does not check write access to an absent
repository, does not create it, and does not report its other versions. The
result of the command lists only the IDs that have a redirect.

Resolution does not change. An earlier ID without a redirect does not resolve in
that source. The `replaces` list of the new release alone redirects nothing.

If the earlier release is published to the source later, a repeated run with
unchanged content finds it and adds the redirect.

### Consequences

- Good, because a catalog with renamed packs can be published to a new registry.
- Good, because the decision does not depend on registry-specific error codes.
- Bad, because the check needs one more request for each absent ID.
- Bad, because a registry that hides an existing repository behind 404 from the
  publisher is read as absent. The pack is then published without that redirect.
  A repeated run with read access adds it.
- Bad, because `luna validate` still warns that such a release has no redirect.

### Confirmation

Unit tests in `OciPackPublisherTests.Redirects.cs` publish to a registry without
the earlier repository, for a 404 and for an empty tag list. They also cover a
mixed `replaces` list, a later repeated run, a repository without the version,
and a tag list that cannot be read.

## Pros and Cons of the Options

### Skip an earlier ID when its tag list is "not found" or empty

- Good, because the OCI distribution specification defines 404 for the tag list
  of an unknown repository.
- Bad, because it needs an additional request.

### Skip an earlier ID when the manifest lookup returns `NAME_UNKNOWN`

- Good, because it needs no additional request.
- Bad, because some registries answer `MANIFEST_UNKNOWN` or an empty 404 for a
  missing repository too, and the registry client does not read error codes.

### Add a command option that skips the check

- Good, because the author decides.
- Bad, because the option also hides a wrong version, and CI workflows would
  set it for every publication.
