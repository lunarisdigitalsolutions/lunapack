# Tasks

## 1. Cache ownership and active lease foundation

- [x] 1.1 Add one cache-location catalog and shared temporary-path authority for
      the Git link cache, project Git metadata, and the four documented
      temporary roots; update existing producers to use it, and verify focused
      unit tests for Windows, Linux, and macOS resolution, missing roots, and
      Windows-style workspace input.
- [x] 1.2 Implement bounded per-location lease buckets and typed acquire,
      inactive, and active results; verify focused tests for stable hashing,
      cross-handle exclusion, release after disposal, and reuse after the
      owning process is gone.
- [x] 1.3 Hold leases across project Git metadata, Git link cache, Git
      discovery, pack/external-source operation, link snapshot, and OCI temporary
      lifetimes; verify unit tests preserve each existing behavior and
      integration coverage observes active work as leased until disposal.
- [x] 1.4 Create ADR-0109 from the MADR template, record its later supersession
      by ADR-0110, add it to the ADR index, and
      update the internal runtime cache-lifetime guidance; verify the decision
      matches the implemented lease and root catalog boundaries.
- [x] 1.5 Move project Git catalog metadata to a project-hashed user-profile
      cache, migrate valid legacy repository entries, stop adding the obsolete
      cache rule to `.gitignore`, and verify new work produces no project cache
      directory.

## 2. Safe inventory and cleanup engine

- [x] 2.1 Implement immutable location/entry inventory and selection results with
      injected `TimeProvider`; verify unit tests for nested byte accounting,
      newest timestamp selection, absent locations, future timestamps, the
      inclusive `--days` boundary, `0` days, and negative-day rejection.
- [x] 2.2 Implement catalog-shape classification and path/alias containment;
      verify focused security tests reject traversal, rooted paths, symlinks,
      junctions, reparse points, lease-directory entries, and unknown children
      without following or deleting outside targets.
- [x] 2.3 Implement lease-guarded recursive deletion for recognized entries and
      bounded active/error aggregation; verify unit tests preserve each root,
      handle read-only trees, skip an entry that becomes active after preview,
      delete later entries after one failure, and return every failure.

## 3. CLI commands and consumer guidance

- [x] 3.1 Register `luna cache info`, bypass normal preference resolution, and
      render locations, entries, size, age, active/eligible state, and
      diagnostics without mutation; verify CLI tests run with missing or
      unreadable project/user state and contact neither sources nor
      credential stores.
- [x] 3.2 Register `luna cache clean` and `luna cache prune --days N` with
      preview, default-No confirmation, `--yes`, no-candidate behavior, active
      skips, and aggregate exit status; verify integration tests cover
      interactive decline/accept, non-interactive refusal/override, active
      races, and partial deletion failure continuation.
- [x] 3.3 Add `docs/developer/cli/commands/cache.md`, add the command to
      `docs/developer/cli/commands.md` and
      `projects/website/src/sidebars.js`, and update
      `docs/developer/cli/environment.md` and
      `docs/developer/cli/links.md`; verify command help and examples match and
      the developer website builds.
- [x] 3.4 Replace obsolete manual-cleanup and no-cache-command guidance in
      `docs/developer/advanced/git-source-behavior.md`, add the externally
      observable feature under `projects/cli/CHANGELOG.md` `Unreleased`, and
      verify documentation links plus the website changelog build.

## 4. Integrated validation

- [x] 4.1 Run
      `openspec validate add-safe-cache-management-commands --type change
--strict --no-interactive --json`, then verify proposal, spec, design,
      tasks, and linked issue #87 remain consistent with the final command
      contract.
- [x] 4.2 Run `npm run lint` and
      `npm run --prefix projects/website build`; verify Markdown, links,
      website navigation, changelog rendering, and formatting checks pass.
- [x] 4.3 Run
      `dotnet build projects/cli/src/Lunapack.slnx --configuration Release`
      and
      `dotnet test --solution projects/cli/src/Lunapack.slnx --configuration
Release --no-build`; verify all CLI, unit, integration, and security
      suites pass.
- [x] 4.4 Review the final diff for cache-root escape, alias, lease-release,
      confirmation, and partial-failure regressions; fix every actionable
      finding and rerun the affected focused tests plus tasks 4.1 through 4.3.

## Workflow follow-up

- Archive `add-safe-cache-management-commands` after all tracked tasks and
  review requirements pass.
- Verify the archived change and synchronized `cli-cache-management` main spec.
