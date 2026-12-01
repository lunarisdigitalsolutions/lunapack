# CLI Provider Refactor Handoff

This document preserves the state of the CLI provider-boundary refactor for a
maintainer or coding agent continuing on another machine. The draft pull
request is
[#127](https://github.com/lunarisdigitalsolutions/lunapack/pull/127).
The paired execution plan is in [`plan.md`](plan.md) beside this temporary
handoff. Delete both root files when the refactor is ready for final merge.

## Resume

Fetch and continue on `features/refactor-cli-provider-boundaries`:

```powershell
git fetch origin
git switch features/refactor-cli-provider-boundaries
git pull --ff-only
git status --short
```

Before moving this temporary handoff to the repository root, local and remote
`HEAD` were both `aaf01da80478a1fdfb9fef22d0bd37924824b4a8`. Every
implementation commit was already pushed and the worktree was clean. This
root-level handoff and its paired `plan.md` are committed and pushed
separately.

## Goal

Refactor open configured-source, cache-location, and managed-file strategy
families so each variant owns its behavior and consumers select it through an
explicit Native AOT-safe registry. Preserve all public CLI syntax, persisted
YAML/JSON/lock/sidecar formats, fingerprints, cache roots, lease behavior, and
managed-file results.

The intended observable fix is support for OCI identity formatting in trust
confirmations and trust listings. It is recorded in
`projects/cli/CHANGELOG.md`.

## Completed Work

- Added `ProjectSourceKind`, source capability registries, and ADR-0113.
- Extracted configured source identity, YAML/JSON codecs, validation,
  presentation, fingerprint formatting, and policy behavior.
- Split catalog, doctor, link, publishing, and source-add command dispatch into
  local, Git, and OCI capabilities.
- Renamed `LocalSourceCommandHandler` to `SourceCommandHandler` and extracted
  source add-command providers plus `SourceConfigurationService`.
- Split cache roots, display labels, candidate enumeration, and coordinated
  metadata paths into cache-location definitions.
- Registered the seven managed-file strategies and moved update action, merge,
  adoption, section evidence, and removal behavior behind the registry.
- Reduced `PackAuthoringCommandHandler` to command composition. Managed files,
  lifecycle hooks, references and parameters, pack sources, metadata, tags,
  display, and validation live in focused authoring command types.
- Kept `CliApplication` as the explicit composition boundary. No assembly
  scanning, reflection-based provider discovery, `Activator`, or dynamic generic
  construction was introduced.

The branch uses atomic Conventional Commits from
`5054010 refactor(cli): add source registries` through the handoff update.
Use `git log --oneline main..HEAD` for the complete sequence.

## Important Files

- Source registry entry points:
  `projects/cli/src/Lunapack.Cli/Sources/ProjectSourceRegistry.cs`,
  `ProjectSourceIdentityProviders.cs`,
  `ProjectSourceSerializationProviders.cs`,
  `ProjectSourceValidators.cs`,
  `ProjectSourcePolicyProviders.cs`, and `ProjectSourcePresentation.cs`.
- Catalog providers:
  `projects/cli/src/Lunapack.Cli/Catalog/*PackCatalogSourceProvider.cs`.
- Doctor providers:
  `projects/cli/src/Lunapack.Cli/Doctor/*DoctorRemoteSourceProvider.cs`.
- Cache definitions:
  `projects/cli/src/Lunapack.Cli/Cache/CacheLocationDefinitions.cs` and
  matching enumerators.
- Managed-file strategies:
  `projects/cli/src/Lunapack.Cli/Packs/ManagedFiles/*ManagedFileStrategy.cs`.
- Authoring composition:
  `projects/cli/src/Lunapack.Cli/Packs/Authoring/PackAuthoringCommandHandler.cs`
  and the neighboring `Pack*AuthoringCommands.cs` files.
- Durable decision:
  `docs/internal/architecture/adr/0113-explicit-aot-provider-registration.md`.

## Validation Completed

- `dotnet restore projects/cli/src/Lunapack.slnx --locked-mode`: passed.
- `dotnet build projects/cli/src/Lunapack.slnx --configuration Release --no-restore`:
  passed with zero warnings.
- Full solution test run: unit and integration suites passed; 22
  platform-dependent tests skipped. One lifecycle-process security test failed
  once after its descendant PID remained visible after 15 seconds. The complete
  security suite immediately reran and passed all 75 tests.
- Focused unit suite after each commit: 1,550 tests passed.
- `dotnet csharpier check projects`: passed.
- `npm run lint`: passed.
- `powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Os win -Platform x64`:
  passed and produced the Windows x64 Native AOT executable.

`dotnet format style ... --verify-no-changes` still reports 14 pre-existing
diagnostics in untouched files. Prettier still reports 12 pre-existing files
outside this refactor. Do not broaden this branch to fix unrelated formatting.

## Remaining Work

1. Review the pushed diff for regressions before marking the pull request
   ready. The attempted automated code-review invocation was interrupted.
2. Review folder structure and move provider implementations into meaningful
   feature/provider subfolders where that improves navigation. For example,
   put `GitProjectSourceCodec.cs` under `Sources/Git/` rather than leaving every
   provider flat under `Sources/`. Group clear families such as Git, OCI,
   cache, managed-file strategies, and authoring commands, but do not create a
   folder for every single type.
3. Replace the `TODO` in the pull request description with the correct
   `#123`-style issue reference.
4. Update the pull request description after final review if validation evidence,
   files, or scope changes.
5. Mark the draft ready only after the review and any resulting fixes.
6. Delete `HANDOFF.md` and `plan.md` before final merge, unless the reviewer
   explicitly wants them retained.
7. Keep every follow-up as an atomic Conventional Commit and push immediately.

## Verification Before Handoff Completion

Use these commands after any follow-up change:

```powershell
dotnet restore projects/cli/src/Lunapack.slnx --locked-mode
dotnet build projects/cli/src/Lunapack.slnx --configuration Release --no-restore
dotnet test --solution projects/cli/src/Lunapack.slnx --configuration Release --no-build --no-restore
dotnet csharpier check projects
npm run lint
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Os win -Platform x64
git status --short
git push
```

If the validation failure is limited to
`Scenario_RootExitsBeforeTimeout_TerminatesRemainingDescendant`, rerun the
security project once and record both results. The process no longer existed
when inspected after the combined-run failure.
