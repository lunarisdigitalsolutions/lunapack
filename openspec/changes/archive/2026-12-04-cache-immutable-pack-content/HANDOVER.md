# Handover: immutable pack-content cache

## Completed state

Branch target: `perf/discover-speed`

PR: <https://github.com/lunarisdigitalsolutions/lunapack/pull/130>

The `cache-immutable-pack-content` implementation is complete. The critical
read-only review findings were fixed, the focused and full test suites pass, the
local two-provider sanity completed with its normal timing budgets, and every
item in `tasks.md` is complete. The change is archived as
`2026-12-04-cache-immutable-pack-content`; all six affected base specs validate
strictly. It is ready to commit, push to `HEAD:perf/discover-speed`, and describe
as completed in PR #130.

## Delivered behavior

- Verified immutable Git and OCI pack bytes persist under
  `<settings>/cache/pack-content/{git,oci}`.
- Git identities are credential-free normalized repository identities plus the
  full resolved commit, selected pack root, resolved manifest identity, and
  cache format. OCI identities include the normalized registry/repository,
  manifest/config/content digests, selected pack root, and cache format.
- Git refs, including exact SHA-1/SHA-256 locks, and OCI mutable tags are
  resolved or verified online before any content-cache reuse. Resolution,
  authorization, credential, and transport-policy failures never fall back to
  stale cached bytes.
- Hits are restored into leased private staging workspaces, verified with exact
  metadata/layout/path/hash checks, and passed through normal manifest,
  snapshot, lifecycle, script-policy, resource-limit, and provenance validation.
- Integrity-invalid entries are cache misses. Semantic-invalid hits are
  invalidated. Misses use `PublishReplacing` so corrupt recognized entries can
  be quarantined and rebuilt without deleting unknown or unmanaged children.
- Cache metadata and file reads are bounded. Publication and restoration reject
  malformed/null records, unsafe paths, links/reparse points, extra layout,
  substituted bytes, and excess files or bytes.
- Entry, staging, quarantine, inventory, and cleanup operations use coordinated
  leases and recognize only owned candidate shapes. Active work is preserved.
- Git repository metadata is stored with `--separate-git-dir`; a root pack never
  includes `.git`, refs, index, config, or object data. Equivalent normalized Git
  transports share content only after current transport authorization.
- Git resolution uses bounded single-flight memoization. A sole canceled waiter
  cancels/evicts the in-flight resolution, while remaining waiters keep a shared
  operation alive. Catalog provider fanout is capped at four and source/work
  counts are preflighted against `FilesPerGraph`.
- OCI cache-hit tests prove unchanged content performs one fresh manifest
  request and zero extra blob transfers. Moved tags, pinned old digests,
  equivalent source aliases, corruption repair, substitution, cancellation,
  unsafe archives, and no-stale behavior are covered.
- `luna validate` now includes OCI catalog candidates through the normal source
  and aggregate-manifest-budget path.
- Windows private-directory setup, nested restore parents, stage/quarantine
  promotion, and file moves use bounded cancellation-aware retry for transient
  sharing/access-denied errors. Explicit private ACL hardening is retained.
- `luna cache info`, `clean`, and `prune` inventory and reclaim recognized Git/OCI
  content entries and report provider/validation state without credentials.

## Local OCI registry sanity fixture

- `.github/actions/cli/oci-registry` and the three registry scripts start pinned
  Distribution registry v3.0.0 on loopback HTTPS with a generated one-day CA
  and localhost certificate.
- Trust is process-scoped through `LUNAPACK_OCI_TEST_CA_CERTIFICATE`; custom-root
  mode retains hostname and chain validation and is never persisted as pack
  identity, cache state, or user configuration.
- Readiness, Luna-only publication verification, repository/tag/digest checks,
  process identity/state validation, and failure/cancellation-safe teardown are
  implemented without an external OCI CLI or Docker dependency.
- The main CLI sanity action completes Git before starting OCI, preserving
  provider attribution when fixture setup fails.

## Provider-isolated CLI sanity

- Git and OCI use separate workspaces, profiles, sources, and teardown phases;
  neither provider can supply fallback content for the other.
- Both providers run discover/search/validate/inspect/install/audit/outdated/
  update/uninstall and record catalog initial/repeat plus materialization hit or
  miss state.
- Reports contain provider, command, phase, cache state, tier, raw seconds,
  budget, and outcome, with separate provider tables and totals.
- Independent action inputs gate Git hit/network at 15/90 seconds and OCI
  hit/network at 30/120 seconds. `0` disables only the selected gate; legacy
  common controls remain compatible. Assertions run after the full report.

## Validation completed

- Focused Git/catalog tests: 98 passed.
- Focused `PackContentCacheTests`: 31 passed.
- Full Release solution: 1,896 total, 1,873 passed, 23 platform skips, 0 failed.
- Full Windows local two-provider sanity with default budgets: Git total
  18.595446 seconds, OCI total 146.982891 seconds; all gated commands passed,
  all lifecycle operations completed, no cache/ACL warnings occurred, Luna-only
  publication/digest assertions passed, and registry/workspace teardown passed.
- CSharpier: 731 files checked successfully.
- Markdownlint, Prettier action YAML, PSScriptAnalyzer, PowerShell parsing, and
  `git diff --check`: passed.
- `openspec validate cache-immutable-pack-content --type change --strict`:
  passed before archival. After archival, strict validation passed for all six
  affected base specs: provider-isolated sanity, resource limits, OCI sources,
  immutable cache, Git sources, and cache management.
- A critical read-only integrated review completed, and all reported findings
  were fixed and retested.

## Required security and design constraints

- Resolve Git refs and OCI tags/digests online before cache lookup.
- Never fall back to cached entries when online resolution, authentication, or
  current transport authorization fails.
- Never cache credentials, TLS trust, transport authorization, or policy
  decisions.
- Restore only after metadata/path/hash verification under coordinated leases.
- Preserve unknown and unmanaged cache children.
- Preserve existing manifest, snapshot, lifecycle script-policy, trust, and
  resource-limit validation on cache hits.
- Keep selected root-pack content isolated from Git repository metadata.

## Publication steps

The completed OpenSpec change is archived, and all six affected base specs pass
strict validation. Commit the complete implementation and push the detached
worktree commit explicitly to `HEAD:perf/discover-speed`. Replace the PR title's
unsupported `perf(...)` prefix with an allowed Conventional Commit title, and
replace the stale PR body with the completed behavior, security contract, and
validation summary above.

## Unrelated files — do not stage or modify

- `.gitignore`
- `.vscode/settings.json`
- `lunapack-lock.yml`
- `lunapack.yml`
- `.lunapack-testing/`
- `projects/packs/**/.lunapack-test-profile/`
- `TestResults/`
