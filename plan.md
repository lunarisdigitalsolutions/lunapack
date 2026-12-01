# AOT-Safe CLI Provider Boundaries

## Execution Status

- [x] Phase 1: Add explicit source registries and ADR-0113.
- [x] Phase 2: Migrate configured source identity, codecs, validation,
      presentation, policy, and trust behavior.
- [x] Phase 3: Migrate catalog, doctor, link, publishing, and source commands.
- [x] Phase 4: Migrate cache location roots, labels, inventory, and lease-path
      behavior.
- [x] Phase 5: Migrate managed-file strategies and split pack authoring by
      responsibility.
- [x] Fix OCI source formatting in trust confirmation and listing output.
- [x] Add the externally observable fix to `projects/cli/CHANGELOG.md`.
- [x] Update internal runtime and C# guidance.
- [x] Push all implementation commits atomically to the draft pull request.
- [x] Run locked restore, Release build, unit/integration tests, security
      rerun, CSharpier, Markdown lint, focused Markdown formatting, and Native
      AOT publish.
- [x] Create [`HANDOFF.md`](HANDOFF.md) and record the current branch state.
- [ ] Review folder structure and move provider implementations into coherent
      subfolders.
- [ ] Complete final diff review and address any regressions.
- [ ] Replace the pull request issue-reference `TODO`.
- [ ] Mark the draft pull request ready.
- [ ] Delete `HANDOFF.md` and `plan.md` before final merge, unless retained
      explicitly by review.

### Folder Structure Review

Review every newly added file under `Sources`, `Cache`, `ManagedFiles`,
`Authoring`, `Catalog`, and `Doctor`. Group meaningful provider families into
subfolders that improve navigation and follow the existing feature ownership.
For example, move Git-specific source capabilities such as
`GitProjectSourceCodec.cs` under `Sources/Git/`; use similarly focused `Local/`
or `Oci/` subfolders where the group is coherent. Do not overdo the layout:
avoid one-folder-per-type, generic `Providers/`, `Interfaces/`, `Models/`, or
`Helpers/` folders, and keep shared registries/facades at the narrowest stable
owner. Keep namespaces aligned with file locations and update imports and
source-generation registrations as needed.

## Problem

The CLI currently has an open family of configured source kinds (`local`, `git`,
and `oci`), but source-kind behavior is dispatched in many consumers. Adding a
source kind requires coordinated edits to catalog resolution, serialization,
normalization, validation, formatting, policy, trust, diagnostics, commands,
and source availability checks. Several classes also own logic for all
variants, which violates single responsibility and makes behavior drift easy.

The cache subsystem has the same shape with seven cache location kinds, and
managed-file strategies repeat `type`/`method` dispatch across authoring,
validation, planning, and removal.

The goal is not to remove every switch. Small switches over closed enums or
protocol result values remain clearer than abstractions. The refactor should
remove repeated dispatch for open variant families while preserving serialized
contracts and Native AOT compatibility.

## Current Findings

### 1. Configured source contract and identity

- `projects/cli/src/Lunapack.Cli/Project/ProjectConfiguration.cs`
  - `Source`, `LocalSource`, `GitSource`, and `OciSource` have no common
    non-persisted kind contract.
  - Consumers identify a source by repeated runtime type patterns.
  - Improvement: add an internal, non-serialized source kind exposed by every
    derived type. Keep the persisted `type: local|git|oci` contract unchanged.

- `projects/cli/src/Lunapack.Cli/Sources/SourceIdentityNormalizer.cs`
  - This is correctly the canonical source-identity authority required by
    ADR-0056, but it contains Git, OCI, and local normalization plus two
    source-kind switches.
  - Improvement: keep `SourceIdentityNormalizer` as the stable facade and
    authority, but delegate kind-specific normalization and fingerprint creation
    to explicit, registered providers.

- `projects/cli/src/Lunapack.Cli/Sources/ConfiguredSourceIdentity.cs`
  - Contains source-type dispatch and special cases for local identities used
    by ignore and trust behavior.
  - Improvement: delegate configured identity and trust/ignore canonicalization
    to the source definition registry. Preserve `ConfiguredSourceIdentity`
    equality and all persisted lock/sidecar values.

- `projects/cli/src/Lunapack.Cli/Sources/SourceFingerprint.cs`
  - Fingerprint rendering dispatches on a persisted string type.
  - Improvement: fingerprint formatting becomes part of the registered
    identity capability; the data record remains serialization-compatible.

### 2. Serialization, validation, and persisted-state normalization

- `projects/cli/src/Lunapack.Cli/Project/ProjectConfigurationSourceYamlTypeConverter.cs`
  - Reads a superset of all provider properties, applies provider-specific
    compatibility checks, writes through a type switch, and creates through a
    discriminator switch in one class.
  - Improvement: make it a coordinator over narrow YAML source codecs. Each
    local/Git/OCI codec owns its allowed fields, read validation, object
    construction, and write shape.

- `projects/cli/src/Lunapack.Cli/Application/Serialization/ProjectConfigurationSourceJsonConverter.cs`
  - Repeats the same provider dispatch for diagnostics JSON.
  - Improvement: delegate to the matching registered JSON codec while retaining
    exact field names, optional-field behavior, and source-generation metadata.

- `projects/cli/src/Lunapack.Cli/Project/ProjectStateStore.cs`
  - Normalizes configured sources and policy selectors through provider-specific
    branches in the large state store.
  - Improvement: delegate configured-source and selector normalization to the
    matching source definition. The store remains responsible only for state
    workflow and persistence.

- `projects/cli/src/Lunapack.Cli/Packs/Manifest/ManifestModelValidator.cs`
  - Validates source declarations, policy selectors, source identities, Git
    provenance, and OCI provenance through several source-specific switches.
    It is also a single coordinator for unrelated validation families.
  - Improvement: extract focused source and strategy validators. Keep
    `ManifestModelValidator` as the aggregate entry point and preserve exact
    validation behavior/messages.

### 3. Source presentation, policy, trust, and diagnostics

- `projects/cli/src/Lunapack.Cli/Sources/SourceOutputFormatter.cs`
  - Repeats local/Git/OCI dispatch for one-line output, table details, source
    type, and identity display.
  - Improvement: use a narrow source presentation capability with one
    implementation per source kind. One table/service owns table structure and
    ignore status.

- `projects/cli/src/Lunapack.Cli/Trust/TrustService.cs`
  - `FormatIdentity` supports only local and Git. An OCI identity reaches this
    path because OCI configured sources are valid trust inputs.
  - `projects/cli/src/Lunapack.Cli/Trust/TrustOutputFormatter.cs` has the same
    incomplete switch.
  - Improvement: share the registered source identity formatter so all source
    kinds receive one safe representation. Add regression coverage for OCI
    trust confirmation and listing.

- `projects/cli/src/Lunapack.Cli/Policy/ProjectPolicySource.cs`,
  `ProjectPolicyEvaluator.cs`, and `ProjectPolicySubject.cs`
  - Source selector normalization and canonical subject parsing are duplicated
    across Git, local, and OCI branches.
  - Improvement: let source definitions own canonical location parsing and
    policy-selector normalization while the policy evaluator retains rule
    matching and severity behavior.

### 4. Operational source dispatch

- `projects/cli/src/Lunapack.Cli/Catalog/PackCatalog.cs`
  - Repeats local/Git/OCI switches for online browsing, cached browsing, locked
    resolution, candidate resolution, and provider-specific locked behavior.
  - The catalog both constructs concrete providers and owns cross-provider
    aggregation, source precedence, budgets, and incomplete-result policy.
  - Improvement: keep aggregation in `PackCatalog`; introduce a narrow
    `IPackCatalogSourceProvider` contract with local/Git/OCI implementations and
    explicit kind lookup. Provider-specific locked/cached behavior moves into
    the provider.

- `projects/cli/src/Lunapack.Cli/Doctor/DoctorService.cs`,
  `IDoctorRemoteSourceProbe.cs`, and `DoctorRemoteSourceProbe.cs`
  - The doctor service switches between remote kinds while one probe class owns
    both Git process diagnostics and OCI registry/credential diagnostics.
  - Improvement: `IDoctorSourceProbe` has kind metadata and one probe operation;
    Git and OCI receive separate implementations. `DoctorService` selects the
    registered probe and retains timing, cancellation, and result mapping.

- `projects/cli/src/Lunapack.Cli/Sources/Commands/LocalSourceCommandHandler.cs`
  - The 900+ line handler combines command construction, list/remove/rename/
    ignore operations, and complete local/Git/GitHub/OCI add workflows.
  - Improvement: rename the coordinator to `SourceCommandHandler`; split
    local, Git/GitHub, and OCI add command providers. Shared duplicate
    detection, state save, next-step output, rename, remove, list, and ignore
    behavior remains in a focused source configuration service/coordinator.

- `projects/cli/src/Lunapack.Cli/Links/ILinkSourceProvider.cs` and
  `projects/cli/src/Lunapack.Cli/Packs/Publishing/IPackPublisher.cs`
  - These already demonstrate the desired provider shape, but use linear
    `CanProvide`/`CanPublish` scans and base-type parameters.
  - Improvement: preserve their narrow contracts, but route through explicit
    kind registries. They are prior art, not duplicate all-in-one providers.

### 5. Cache location dispatch

- `projects/cli/src/Lunapack.Cli/Cache/CacheLocationCatalog.cs`
  - Resolves all cache roots and temporary kinds in one catalog. Adding a cache
    kind requires edits to the temporary switch and catalog list.

- `projects/cli/src/Lunapack.Cli/Cache/CacheInventoryService.cs`
  - Selects different enumeration algorithms by cache kind and special-cases
    Git metadata lease paths.

- `projects/cli/src/Lunapack.Cli/Cache/CacheCommandOutput.cs`
  - Repeats another complete cache-kind-to-label mapping.

- Improvement: introduce a narrow `ICacheLocationDefinition` for kind metadata,
  root resolution, entry enumeration, and coordinated-path mapping. Register
  each concrete location definition explicitly. Keep `CacheInventoryService`
  responsible for validation, measurement, age, active leases, and aggregate
  results. Keep the existing root, lease, and deletion security contracts.

### 6. Managed-file strategy dispatch

- `projects/cli/src/Lunapack.Cli/Packs/Planning/PackUpdatePlanner.cs`
  - One planner owns copy mode dispatch, all copy policies, three merge
    algorithms, and action selection.

- `projects/cli/src/Lunapack.Cli/Packs/PackLifecycleService.cs`
  - Duplicates strategy semantics when deciding uninstall/removal behavior and
    whether section evidence must be retained.

- `projects/cli/src/Lunapack.Cli/Packs/Manifest/ManifestModelValidator.cs`
  - Hard-codes the accepted type/method matrix independently.

- `projects/cli/src/Lunapack.Cli/Packs/Authoring/PackAuthoringCommandHandler.cs`
  - Parses strategy strings without consulting the runtime strategy authority
    and also contains 60+ methods spanning metadata, files, hooks, parameters,
    references, pack sources, validation, and rendering.

- Improvement: create an explicit managed-file strategy registry with concrete
  copy/backup/skip and line/section/JSON merge strategies. Each strategy owns
  validation, adoption/planning, merge/removal evidence, and update-action
  creation. Split pack authoring into focused command contributors that share a
  single manifest load/validate/save service.

### 7. Switches intentionally left local

Do not abstract closed, stable mappings unless a real extension requirement
appears:

- output/status mappings in `CliConsole.cs`, `DoctorCommandHandler.cs`,
  `TrustService` scope handling, lifecycle history, SBOM serialization, shell
  completion, and cache cleanup result handling;
- protocol failure classification in `OciDistributionRegistryClient.cs`;
- lifecycle hook/property-name mappings whose persisted set is schema-owned;
- scalar JSON/YAML union conversion.

These switches have one local owner and do not fan out provider knowledge. A
small switch is clearer than an abstraction in those cases.

## Target Architecture

1. Add an internal `ProjectSourceKind` discriminator to the in-memory
   `ProjectConfiguration.Source` hierarchy. It is not serialized and does not
   alter YAML, JSON, lock, schema, or CLI syntax.
2. Add a small reusable registry that maps a source/cache/strategy key to a
   narrow capability. It validates duplicate/missing registrations at startup
   in tests and uses `FrozenDictionary` or ordinary dictionary lookup.
3. Register concrete implementations explicitly in `CliApplication`. Do not use
   assembly scanning, runtime type discovery, `Activator`, reflection-based DI,
   or dynamic generic activation.
4. Keep separate capability registries. Do not create one universal
   `ISourceProvider` containing catalog, serialization, trust, diagnostics,
   publishing, and command behavior.
5. Preserve `SourceIdentityNormalizer` as the single identity/fingerprint
   authority. Its consumer-facing facade remains, while source-specific rules
   move behind registered identity definitions.
6. Keep `LunapackYamlContext` and JSON source-generation contexts explicit.
   Every new source type requires an explicit generated-model registration,
   codec registration, and source capability registration.
7. Preserve `CliApplication` as the composition boundary. `Program` remains a
   thin host. Existing manually composed dependencies remain visible and
   testable.
8. Keep behavior-neutral refactors separate from observable fixes and document
   any externally observable change separately.

## Implementation Phases

### Phase 1: Characterization and explicit registries

- Add focused tests for:
  - local/Git/OCI YAML and JSON source round trips and unknown-kind failure;
  - source normalization/fingerprint equivalence and unsupported kinds;
  - registry completeness, duplicate registration rejection, and deterministic
    lookup;
  - OCI trust warning/listing (failing regression before the fix);
  - every existing cache location and inventory entry shape;
  - all seven managed-file strategies and current removal behavior.
- Add `ProjectSourceKind` and generic explicit registry infrastructure.
- Add the concrete configuration/identity capabilities without changing
  consumer behavior.
- Add `ADR-0113` from the ADR template. Record the durable decision for explicit,
  capability-specific, AOT-safe provider registration. Add it to
  `docs/internal/architecture/adr/index.md`. No existing ADR is superseded:
  ADR-0014, ADR-0039, and ADR-0056 remain valid.
- Update `docs/internal/architecture/runtime.md` and
  `docs/internal/development/coding-guidelines/csharp.md` with the registry and
  closed-switch rules.
- Commit as one foundation/ADR refactor after all focused tests pass.

### Phase 2: Configured source contract

- Migrate identity, fingerprint, YAML/JSON, state normalization, manifest
  validation, presentation, policy subjects/selectors, and trust/ignore identity
  creation to source definition/identity/presentation registries.
- Keep exact serialized source shapes, canonical fingerprint formats, and
  user-facing validation messages.
- Fix OCI identity formatting in trust warnings and trust listings through the
  shared formatter.
- Add focused entries to `projects/cli/CHANGELOG.md` only for the externally
  observable OCI trust-output fix. Do not record internal refactoring.
- Commit identity/serialization and trust output separately so the behavior fix
  remains reviewable.

### Phase 3: Operational providers

- Introduce and register `IPackCatalogSourceProvider` implementations for local,
  Git, and OCI catalog behavior.
- Migrate cached, online, direct, and locked catalog dispatch from
  `PackCatalog`.
- Split Git and OCI doctor probes behind `IDoctorSourceProbe`.
- Convert link and publishing provider selection from linear runtime scans to
  the explicit source-kind registries while preserving their narrow contracts.
- Split source add commands into local, Git/GitHub, and OCI command providers.
  Keep list/remove/rename/ignore state operations in the shared source
  coordinator.
- Prefer one commit per source capability: catalog, doctor, then source
  commands.

### Phase 4: Cache location definitions

- Extract cache location definitions for Git link content, project Git metadata,
  legacy Git metadata, and temporary discovery/operation/link/OCI workspaces.
- Move display names, root resolution, entry enumeration, and coordinated-path
  behavior behind the registry.
- Keep path guards, lease protocol, cleanup confirmation, age filtering, and
  destructive safety unchanged.
- Update internal runtime documentation to describe location definitions as the
  catalog-owned extension point; preserve ADR-0111's physical paths.
- Commit as one cache refactor after all cache/security tests pass.

### Phase 5: Managed-file strategies and pack authoring

- Extract each managed-file strategy behind `IManagedFileStrategy`.
- Centralize accepted strategy pairs, update planning, merge behavior, adoption,
  persisted section evidence, and uninstall/removal decisions.
- Split `PackAuthoringCommandHandler` into command contributors for metadata,
  managed files, hooks, parameters, references, tags/removals, and pack sources.
  A shared service owns manifest mutation transaction and reporting.
- Keep this phase separate from source/cache refactors because it changes a
  second domain and has more regression surface.
- Commit strategy extraction and authoring command decomposition independently.

### Phase 6: AOT and full compatibility verification

Run after each commit when relevant, and all final checks before completion:

```powershell
dotnet restore projects/cli/src/Lunapack.slnx --locked-mode
dotnet build projects/cli/src/Lunapack.slnx --configuration Release --no-restore
dotnet test --solution projects/cli/src/Lunapack.slnx --configuration Release --no-build --no-restore
dotnet csharpier check projects
dotnet format style projects/cli/src/Lunapack.slnx --severity info --verify-no-changes --no-restore
npm run lint
npx prettier --check "**/*.{json,css,scss,html,yml,yaml,md}"
./build.ps1 -Os win -Platform x64 -Publish
```

Also inspect the Native AOT publish output for reflection/dynamic-code warnings.
No dependency addition is planned, so package lock files should remain
unchanged unless the toolchain itself requires an unrelated repair.

## Files Expected To Change

### Production files

- `projects/cli/src/Lunapack.Cli/Project/ProjectConfiguration.cs`
- `projects/cli/src/Lunapack.Cli/Project/ProjectStateStore.cs`
- `projects/cli/src/Lunapack.Cli/Project/ProjectConfigurationSourceYamlTypeConverter.cs`
- `projects/cli/src/Lunapack.Cli/Application/Serialization/ProjectConfigurationSourceJsonConverter.cs`
- `projects/cli/src/Lunapack.Cli/Application/Serialization/LunapackYamlContext.cs`
- `projects/cli/src/Lunapack.Cli/Packs/Manifest/ManifestModelValidator.cs`
- `projects/cli/src/Lunapack.Cli/Sources/SourceIdentityNormalizer.cs`
- `projects/cli/src/Lunapack.Cli/Sources/ConfiguredSourceIdentity.cs`
- `projects/cli/src/Lunapack.Cli/Sources/SourceFingerprint.cs`
- `projects/cli/src/Lunapack.Cli/Sources/SourceOutputFormatter.cs`
- `projects/cli/src/Lunapack.Cli/Sources/Commands/LocalSourceCommandHandler.cs`
- `projects/cli/src/Lunapack.Cli/Catalog/PackCatalog.cs`
- `projects/cli/src/Lunapack.Cli/Doctor/DoctorService.cs`
- `projects/cli/src/Lunapack.Cli/Doctor/IDoctorRemoteSourceProbe.cs`
- `projects/cli/src/Lunapack.Cli/Doctor/DoctorRemoteSourceProbe.cs`
- `projects/cli/src/Lunapack.Cli/Links/ILinkSourceProvider.cs`
- `projects/cli/src/Lunapack.Cli/Links/LinkResolver.cs`
- `projects/cli/src/Lunapack.Cli/Packs/Publishing/IPackPublisher.cs`
- `projects/cli/src/Lunapack.Cli/Packs/Publishing/PackPublishingService.cs`
- `projects/cli/src/Lunapack.Cli/Policy/ProjectPolicySource.cs`
- `projects/cli/src/Lunapack.Cli/Policy/ProjectPolicyEvaluator.cs`
- `projects/cli/src/Lunapack.Cli/Policy/ProjectPolicySubject.cs`
- `projects/cli/src/Lunapack.Cli/Trust/TrustPolicy.cs`
- `projects/cli/src/Lunapack.Cli/Trust/TrustService.cs`
- `projects/cli/src/Lunapack.Cli/Trust/TrustOutputFormatter.cs`
- `projects/cli/src/Lunapack.Cli/Cache/CacheLocationKind.cs`
- `projects/cli/src/Lunapack.Cli/Cache/CacheLocation.cs`
- `projects/cli/src/Lunapack.Cli/Cache/CacheLocationCatalog.cs`
- `projects/cli/src/Lunapack.Cli/Cache/CacheInventoryService.cs`
- `projects/cli/src/Lunapack.Cli/Cache/CacheCommandOutput.cs`
- `projects/cli/src/Lunapack.Cli/Packs/Planning/PackUpdatePlanner.cs`
- `projects/cli/src/Lunapack.Cli/Packs/Planning/PackUpdateTransaction.cs`
- `projects/cli/src/Lunapack.Cli/Packs/PackLifecycleService.cs`
- `projects/cli/src/Lunapack.Cli/Packs/Authoring/PackAuthoringCommandHandler.cs`
- `projects/cli/src/Lunapack.Cli/CliApplication.cs`

New feature-local provider/registry/strategy files will live beside their
owning feature, following ADR-0062. Do not create catch-all `Interfaces`,
`Models`, `Providers`, or `Helpers` folders.

### Focused test files

- `Lunapack.Cli.UnitTests/Application/Serialization/ProjectConfigurationSourceJsonConverterTests.cs`
- `Lunapack.Cli.UnitTests/Application/Serialization/ManifestSchemaTests.cs`
- `Lunapack.Cli.UnitTests/Project/ProjectStateStoreTests.cs`
- `Lunapack.Cli.UnitTests/Sources/ExternalSourceIdentityTests.cs`
- `Lunapack.Cli.UnitTests/Sources/SourceOutputFormatterTests.cs`
- `Lunapack.Cli.UnitTests/Sources/LocalSourceIgnoreCommandTests.cs`
- `Lunapack.Cli.UnitTests/Catalog/PackCatalogTests.cs`
- `Lunapack.Cli.UnitTests/Doctor/DoctorServiceTests.cs`
- `Lunapack.Cli.UnitTests/Doctor/DoctorRemoteSourceProbeTests.cs`
- `Lunapack.Cli.UnitTests/Trust/TrustServiceTests.cs`
- `Lunapack.Cli.UnitTests/Policy/ProjectPolicyEvaluatorTests.cs`
- `Lunapack.Cli.UnitTests/Cache/CacheLocationCatalogTests.cs`
- `Lunapack.Cli.UnitTests/Cache/CacheInventoryServiceTests.cs`
- `Lunapack.Cli.UnitTests/Cache/CacheCleanupServiceTests.cs`
- `Lunapack.Cli.UnitTests/Packs/Planning/PackUpdatePlannerTests.cs` if introduced by
  the existing planner test split, otherwise the current planning/lifecycle
  tests that exercise the affected strategies
- `Lunapack.Cli.UnitTests/Packs/PackLifecycleTests.cs`
- `Lunapack.Cli.UnitTests/Packs/Authoring/PackAuthoringCommandTests.cs`
- source command, registry, and new provider-specific test files under matching
  feature folders

### Documentation and release metadata

- New `docs/internal/architecture/adr/0113-explicit-aot-provider-registration.md`
- `docs/internal/architecture/adr/index.md`
- `docs/internal/architecture/runtime.md`
- `docs/internal/development/coding-guidelines/csharp.md`
- `projects/cli/CHANGELOG.md` only for the OCI trust output bug fix
- No `docs/developer` change is planned because command syntax, persisted source
  formats, and supported source behavior remain unchanged.

## Acceptance Criteria

- Adding a fourth configured source kind requires:
  - one model/source-generated registration,
  - one set of narrow source capability implementations,
  - explicit composition-root registrations,
  - focused tests,
  - no edits to unrelated catalog, trust, policy, formatting, validation, or
    state orchestration classes.
- Adding a cache location or managed-file strategy follows the same rule within
  its own registry.
- No production assembly scanning, reflection discovery, `Activator`, or
  dynamically constructed generic service activation is introduced.
- YAML/JSON, lock files, sidecars, source fingerprints, command syntax, exit
  codes, and current source precedence remain compatible.
- OCI sources can be trusted and listed without an unsupported-type exception.
- Cache roots, lease behavior, and cleanup security remain unchanged.
- All managed-file strategies retain byte-for-byte and state behavior covered
  by focused characterization tests.
- Release build, all CLI test suites, formatting, documentation checks, and a
  Native AOT publish pass.

## Notes

- This is an architectural refactor, not a public plugin system. Registration
  remains internal and compile-time explicit.
- The registry decision is durable and therefore requires ADR-0113.
- ADR-0014's source-dispatched catalog, ADR-0039's Native AOT requirement, and
  ADR-0056's canonical source-identity authority remain in force.
- Keep commits atomic and conventional:
  - foundation/ADR,
  - source definition,
  - operational provider families,
  - cache definitions,
  - strategy extraction,
  - command decomposition,
  - each with focused tests.
