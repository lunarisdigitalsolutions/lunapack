# Handover: immutable pack-content cache

## Current state

Branch: `perf/discover-speed`

PR: <https://github.com/lunarisdigitalsolutions/lunapack/pull/130>

This is an incomplete implementation of the OpenSpec change in this directory. Do **not** archive the change yet and do not claim it is complete.

## Implemented

- Versioned Git/OCI pack-content cache models and strict SHA-256 integrity metadata.
- User-global roots below `<settings>/cache/pack-content/{git,oci}`.
- Lease-coordinated, private, atomic staging/promotion with unsafe-path and reparse-point rejection.
- JSON source-generation registration.
- Cache location kinds, registry definitions, and candidate enumeration.
- Git cache integration in `GitPackMaterializer` after ref resolution.
- OCI cache integration in `OciPackReleaseLoader` after remote manifest resolution.
- Basic cache publish/restore, miss, substitution, inventory, and cleanup tests.

## Known current issue

`Cleanup_WhenEntryIsCorrupt_RemovesRecognizedEntry` fails in `Lunapack.Cli.UnitTests/Cache/PackContentCacheTests.cs`: the entry is recognized by the candidate enumerator but is not included in cleanup as expected. Investigate inventory/cleanup selection and empty or malformed entries.

Latest focused command:

```powershell
dotnet test --project projects/cli/src/Lunapack.Cli.UnitTests/Lunapack.Cli.UnitTests.csproj -c Release --no-restore -- --treenode-filter "/*/*/PackContentCacheTests/*"
```

Current result: 5 passed, 1 failed.

## Files changed for this work

- `projects/cli/src/Lunapack.Cli/Cache/PackContent/*`
- `projects/cli/src/Lunapack.Cli/Cache/Locations/PackContentCacheCandidateEnumerator.cs`
- `projects/cli/src/Lunapack.Cli/Cache/CacheLocationDefinitions.cs`
- `projects/cli/src/Lunapack.Cli/Cache/CacheLocationKind.cs`
- `projects/cli/src/Lunapack.Cli/Application/Serialization/LunapackJsonContext.cs`
- `projects/cli/src/Lunapack.Cli/Sources/Git/GitPackMaterializer.cs`
- `projects/cli/src/Lunapack.Cli/Sources/Oci/OciPackReleaseLoader.cs`
- `projects/cli/src/Lunapack.Cli/Sources/Oci/OciPackSource.cs`
- `projects/cli/src/Lunapack.Cli.UnitTests/Cache/PackContentCacheTests.cs`
- `projects/cli/src/Lunapack.Cli.UnitTests/Cache/CacheLocationCatalogTests.cs`

## Required remaining work

Follow `tasks.md`. In particular:

1. Fix corrupt-entry inventory/cleanup and rerun focused cache tests.
2. Add cache location/metadata/resource-limit/concurrency tests.
3. Add Git tests for hit, changed commit/ref, equivalent transport, isolation, corruption, cancellation, no stale fallback, and script-policy preservation.
4. Add OCI tests for hit, moved tag, digest change, alias sharing, corruption, cancellation, substituted blobs, and no stale fallback.
5. Add local HTTPS OCI Distribution composite fixture with readiness, teardown, and Luna-only publish verification.
6. Refactor `scripts/Test-CliSanity.ps1` into isolated Git and OCI phases with separate cache-state/provider timings and independent budgets.
7. Update action inputs/workflows, docs, ADR-0114, release docs, and changelog.
8. Run CSharpier, focused tests, the full solution test suite, OpenSpec validation, and local sanity where possible.
9. Use a critical reviewer subagent; fix its findings.
10. Mark all tasks complete, archive the OpenSpec change using the project command, commit, push, and update PR #130.

## Important security/design constraints

- Resolve Git refs and OCI tags online before cache lookup.
- Never fall back to a cached entry when resolution fails.
- Never cache transport authorization, credentials, TLS trust, or policy decisions.
- Restore only after complete metadata/path/hash verification under a lease.
- Do not delete unknown/unmanaged children from cache roots.
- Preserve existing manifest, snapshot, script-policy, and resource-limit validation on cache hits.

## Unrelated files — do not stage or modify

- `.gitignore`
- `.vscode/settings.json`
- `lunapack-lock.yml`
- `lunapack.yml`
- `.lunapack-testing/`
- `projects/packs/**/.lunapack-test-profile/`
- `TestResults/`

## Validation already observed

- Cache foundation build succeeded earlier after source-generation/analyzer cleanup.
- `PublishAndRestore`, substituted-file failure, miss, normal cleanup, and inventory/stage tests pass.
- One corrupt-entry cleanup test fails as noted above.
- No implementation commit has been made for this work yet.
