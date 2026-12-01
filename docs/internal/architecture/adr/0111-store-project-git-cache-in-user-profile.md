---
status: accepted
date: 2026-11-30
decision-makers:
  - Lunaris Engineering
---

# ADR-0111: Store Project Git Cache in the User Profile

## Context and Problem Statement

LunaPack stored generated Git catalog metadata below each consuming repository's
`.lunapack/git-sources` directory and relied on `luna init` to add a
`/.lunapack/` ignore rule. A missing, untracked, or replaced `.gitignore` could
therefore expose cache files as repository work and leave multi-megabyte
generated state in every consumer. The user profile already owns LunaPack's
private per-project sidecars and supplies an established
`LUNAPACK_USER_PROFILE` override for isolated automation.

## Decision Drivers

- Never require a repository `.gitignore` rule for generated cache safety.
- Keep different canonical projects isolated under one user profile.
- Preserve cached catalog performance and existing cache validation.
- Migrate valid legacy entries rather than forcing an avoidable remote refresh.
- Reuse the user's secure `.lunapack` ownership boundary without changing the
  strict user-settings document.

## Considered Options

- Keep repository-local cache and continue maintaining `.gitignore`.
- Store all project Git metadata in one shared user-profile cache without
  project namespaces.
- Store metadata in a canonical-project-hashed namespace below the user
  profile.

## Decision Outcome

Chosen option: "Store metadata in a canonical-project-hashed namespace below
the user profile," because it keeps generated state outside repositories while
preserving exact project isolation.

Git catalog metadata lives below:

```text
<profile>/.lunapack/cache/git-sources/<canonical-project-sha256>/<source-sha256>.json
```

The project key is LunaPack's canonical absolute project identity. The
lowercase SHA-256 namespace never serializes a filesystem path into a
filesystem component. The user-profile root follows
`LUNAPACK_USER_PROFILE`; link-content caches retain their existing platform
locations.

Before online or cached catalog use, Luna acquires leases for both the current
user cache entry and a matching legacy project entry. A valid legacy
`.lunapack/git-sources` file is written to the user namespace and then removed;
an invalid generated legacy entry is removed as a cache miss. If migration
fails, Luna reports the failure instead of silently retaining an ambiguous copy.

New `luna init` runs create only `lunapack.yml` and `lunapack-lock.yml`. Existing
`.gitignore` files and legacy `/.lunapack/` rules remain unchanged. Cache
inventory recognizes legacy project metadata so `luna cache clean` can also
remove unmatched stale entries.

This decision supersedes
[ADR-0110](0110-coordinate-safe-lunapack-cache-cleanup.md) for cache-location
ownership. The bounded lease and cleanup rules in that record still govern the
new and legacy roots.

### Consequences

- Good, because source metadata no longer appears in a repository, regardless
  of `.gitignore` state.
- Good, because canonical project aliases share one namespace and distinct
  projects remain isolated under one user profile.
- Good, because valid legacy entries migrate without forcing a remote
  rediscovery.
- Good, because existing user-settings YAML remains compatible; cache
  directories are derived state, not configuration.
- Bad, because each user profile retains a small per-project cache namespace
  until explicit cache cleanup.
- Bad, because missing project identity cannot be represented safely and
  therefore fails normal cache use for a non-existent project directory.

### Confirmation

Unit tests verify user-cache placement, canonical project hashing, valid legacy
migration, cleanup recognition, and unchanged `.gitignore` behavior. CLI
integration tests verify that Git discovery writes no project `.lunapack`
metadata directory. Cache tests verify that legacy entries remain lease-safe and
can be removed when migration is not possible.

## Pros and Cons of the Options

### Keep repository-local cache

- Good, because existing path construction and cache inspection remain simple.
- Bad, because repository cleanliness depends on a generated ignore rule.
- Bad, because every clone and worktree retains generated metadata.

### Share one user cache without project namespaces

- Good, because it minimizes directory count.
- Bad, because different projects could alias source identities or interfere
  with cleanup and provenance.

### Use a canonical-project user namespace

- Good, because cache content is private, project-isolated, and independent of
  repository ignore state.
- Good, because canonical aliases map to the same physical project.
- Bad, because path identity must be resolved consistently before each cache
  lookup.

## More Information

This decision implements the repository-bloat follow-up to
[issue #87](https://github.com/lunarisdigitalsolutions/lunapack/issues/87) and
extends the user-profile boundary described in
[ADR-0087](0087-store-source-ignores-in-compatible-sidecar.md).
