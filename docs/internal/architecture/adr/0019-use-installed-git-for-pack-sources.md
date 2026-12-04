---
status: accepted
date: 2026-08-17
---

# ADR-0019: Use installed Git for pack sources

## Context and Problem Statement

LunaPack must consume packs from Git repositories without adding a Git client
library or retaining repository metadata, while allowing verified immutable
pack material to be reused after every current remote resolution. A branch change
must not alter an in-progress installation. Local sources remain supported and
must retain their current semantics.

## Decision Drivers

- Preserve reproducible pack provenance.
- Avoid shell interpretation of source-controlled input.
- Transfer no history or unrelated pack content.
- Keep temporary transport state outside project configuration.

## Considered Options

- Invoke the installed Git executable with an argument-safe process boundary.
- Use a Git client NuGet package.
- Clone repositories into configured project source directories.

## Decision Outcome

Chosen option: "Invoke the installed Git executable with an argument-safe
process boundary", because it preserves portable source configuration without
adding a transport dependency or retaining repository clones.

Git commands use `ProcessStartInfo.ArgumentList` with shell execution disabled,
bounded diagnostics, cancellation, timeout enforcement, and process-tree
cleanup. Discovery resolves every source to a commit SHA before reading trees.
It fetches shallow filtered content, reads manifests with tree commands, and
caches validated catalog metadata under `.lunapack/git-sources`. Installation and
update sparse-check out each selected pack at the resolved commit in a unique
directory under the .NET environment temporary-directory root. The workspace is
removed after planner input has been captured.

Git lock provenance records repository URL, configured ref and path when set,
and the immutable resolved commit. After the configured remote and ref are
resolved online, Luna may restore verified selected pack content from
`.lunapack/cache/pack-content/git`, keyed by credential-free normalized source
identity, selected pack root, full commit, and cache format. Restores use a
private operation workspace, rerun normal manifest and lifecycle validation,
and never contain transport-policy decisions, credentials, or command lines.
Repository `.git` state is isolated outside the selected pack before cache
publication and snapshotting. Invalid entries are misses that are refetched;
resolution or transport failure cannot fall back to stale pack content.

### Consequences

- Good, because branch movement cannot change pack content during one operation.
- Good, because local source ranking and lifecycle behavior remain shared.
- Good, because temporary workspaces do not pollute consuming projects.
- Bad, because Git must be installed and compatible with shallow filtered fetches.
- Bad, because every catalog operation resolves remote state before cache reuse.
- Bad, because verified immutable pack bytes consume user-profile cache space
  until normal cache cleanup.

### Confirmation

Unit tests cover process failures, ref parsing, source paths, cache integrity,
transport aliases, changed commits, corrupt-entry rebuilding, cancellation, and
current transport-policy enforcement. Real-local-Git integration tests cover
default-branch discovery, sparse materialization, repository-root selection,
lifecycle state, cache-hit isolation, and immutable lock provenance.

## More Information

This decision extends [ADR-0014](0014-adopt-source-dispatched-pack-catalog.md)
and [ADR-0016](0016-split-portable-configuration-from-resolved-lock-state.md).
