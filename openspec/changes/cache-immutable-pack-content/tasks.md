# Tasks

## 1. Shared immutable cache foundation

- [ ] 1.1 Define versioned pack-content cache metadata and integrity-manifest
      models with provider, normalized identity, immutable revision/digest,
      selected pack root, file paths, sizes, and hashes; add strict parsing and
      resource-limit tests.
- [ ] 1.2 Add user-global Git and OCI pack-content roots under the existing
      platform cache namespace; integrate atomic promotion, operation leases,
      unsafe-path/link rejection, and private staging restoration.
- [ ] 1.3 Extend `luna cache info`, `cache clean`, and `cache prune` to inventory
      and reclaim recognized pack-content entries without requiring project or
      network state; add active-entry, corrupt-entry, and cross-root safety
      tests.
- [ ] 1.4 Document cache locations, identities, freshness, trust limits, and
      cleanup behavior in developer cache/diagnostic documentation and
      internal architecture guidance.

## 2. Git content-cache integration

- [ ] 2.1 Resolve the Git ref before pack-content lookup and key hits by
      normalized source identity, selected pack root, and full commit.
- [ ] 2.2 Populate an immutable cache entry after successful sparse
      materialization and validate a cache hit through staged restoration before
      lifecycle use.
- [ ] 2.3 Test unchanged-commit hits, changed commits, equivalent transport
      sharing, source/pack isolation, corrupt entries, cancellation, script
      policy preservation, and no stale fallback after resolution failure.
- [ ] 2.4 Update the Git source developer documentation and ADR explaining that
      remote ref resolution remains required and transport security decisions
      are never cached.

## 3. OCI content-cache integration

- [ ] 3.1 Resolve the OCI tag to a manifest digest before pack-content lookup and
      key hits by normalized repository, digest, selected pack root, and cache
      format version.
- [ ] 3.2 Publish verified extracted OCI content only after descriptor, archive,
      identity, and pack validation succeed; restore hits through isolated
      staging without repulling content layers.
- [ ] 3.3 Test moved tags, digest changes, alias sharing, corrupt entries,
      substituted blobs, cancellation, unsafe archives, and unchanged online
      freshness behavior.
- [ ] 3.4 Replace temporary-only OCI cache guidance in developer and internal
      documentation with the persistent digest-cache contract.

## 4. Local OCI registry sanity fixture

- [ ] 4.1 Add a composite-action helper that starts an OCI Distribution-compatible
      registry with a generated HTTPS certificate and process-scoped trust on
      each supported native runner; never disable OCI TLS verification.
- [ ] 4.2 Add readiness, publication verification, teardown, and fixture-data
      cleanup so the helper succeeds on normal completion and fails safely on
      cancellation or errors.
- [ ] 4.3 Verify the fixture without external OCI tooling by publishing with
      Luna and checking the expected repository, tag, and manifest digest.
- [ ] 4.4 Document runner prerequisites and OS-specific trust setup, and add a
      focused CI or integration check for registry startup and teardown.

## 5. Provider-isolated sanity phases and timing gates

- [ ] 5.1 Refactor `scripts/Test-CliSanity.ps1` into separate Git and OCI
      workspaces with no cross-provider source fallback.
- [ ] 5.2 Make the Git phase remove/isolate its sources before the OCI phase adds
      its source and publishes the sanity pack to the local registry.
- [ ] 5.3 Run `discover`, `search`, `validate`, `inspect`, `install`, `audit`,
      `outdated`, `update`, and `uninstall` in each phase; record initial and
      subsequent catalog states and distinguish materialization hits from
      misses.
- [ ] 5.4 Add timing fields for provider, command, tier/phase, cache state,
      elapsed seconds, budget, and status; render separate Git and OCI summary
      tables and totals.
- [ ] 5.5 Add independent action inputs for Git cached/network and OCI
      cached/network budgets. Begin with conservative values, calibrate on the
      native RID matrix, and lower them only after provider-separated evidence.
- [ ] 5.6 Fail timing assertions after writing the full report; assert failure
      messages include provider, command, cache state, observed seconds, and
      budget; test disabled (`0`) budgets.

## 6. Documentation and rollout

- [ ] 6.1 Update `docs/developer/cli/commands.md`, cache documentation, and OCI
      publishing/source documentation with persistent-cache and freshness
      behavior.
- [ ] 6.2 Update `docs/internal/development/release-cli.md` and ADR-0114 (or a
      superseding ADR) with the two-provider sanity sequence, local HTTPS
      registry, report schema, and calibrated budgets.
- [ ] 6.3 Add `projects/cli/CHANGELOG.md` entries for immutable Git/OCI content
      cache hits and provider-isolated OCI sanity coverage when implemented.
- [ ] 6.4 Run focused unit/integration tests, full
      `dotnet test --solution projects/cli/src/Lunapack.slnx -c Release`,
      CSharpier/markdown checks, and the CLI sanity script locally where the
      registry fixture is available.
- [ ] 6.5 Validate the OpenSpec change and confirm all affected base specs
      validate with the proposed deltas.
